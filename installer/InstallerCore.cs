using Microsoft.Win32;
using System.Diagnostics;
using System.Reflection;

namespace FluentTubeInstaller;

/// <summary>
/// Per-user install/uninstall logic shared by the wizard UI and the silent modes.
/// Everything goes under %LOCALAPPDATA%\Programs\FluentTube (no admin rights needed);
/// a copy of this setup exe inside the install folder acts as the uninstaller. It must
/// keep the FluentTube-Setup.exe name: WinUI resolves the .pri resource file by exe
/// file name, so renaming the copy (e.g. to Uninstall.exe) crashes XAML startup.
/// </summary>
public static class InstallerCore
{
    public const string AppName = "FluentTube";
    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
    public static string InstalledExe => Path.Combine(InstallDir, "FluentTube.exe");
    public static string UninstallerExe => Path.Combine(InstallDir, "FluentTube-Setup.exe");
    static string StartMenuShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FluentTube.lnk");
    static string DesktopShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FluentTube.lnk");
    static string UninstallKey => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FluentTube";

    // Full informational version ("0.2.4.2"), not AssemblyVersion.ToString(3)
    // which would truncate four-part versions to "0.2.4".
    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";

    // Windows Defender real-time scanning can hold a newly written .exe in AppData
    // briefly, making the next create/copy/move/delete fail with access denied.
    // Retry file operations with backoff instead of aborting install/uninstall.
    static async Task WithRetryAsync(string what, Func<Task> op, Action<string>? log = null, int attempts = 12)
    {
        for (var i = 0; ; i++)
        {
            try { await op(); return; }
            catch (Exception ex) when (i < attempts - 1 && ex is IOException or UnauthorizedAccessException)
            {
                log?.Invoke($"Retrying {what}...");
                await Task.Delay(Math.Min(400 << i, 4000));
            }
        }
    }

    static void WithRetry(string what, Action op, int attempts = 12)
    {
        for (var i = 0; ; i++)
        {
            try { op(); return; }
            catch (Exception ex) when (i < attempts - 1 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(Math.Min(400 << i, 4000));
            }
        }
    }

    static void RetryIgnore(Action op)
    {
        try { WithRetry("file operation", op, attempts: 6); } catch { /* non-fatal */ }
    }

    static void KillRunningApp()
    {
        foreach (var p in Process.GetProcessesByName(AppName))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { /* already gone */ }
            p.Dispose();
        }
    }

    static void CreateShortcut(string path, string target)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell is unavailable");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic sc = shell.CreateShortcut(path);
            sc.TargetPath = target;
            sc.WorkingDirectory = InstallDir;
            sc.Description = AppName;
            sc.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
    }

    static void RegisterUninstall(long estimatedKb)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "FluentTube");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("DisplayIcon", InstalledExe);
        // Match the value set Windows Settings lists per-user apps by (compare the
        // VS Code / BCUninstaller entries): the full standard ARP value set.
        // UninstallString opens the uninstall WINDOW (what Settings and BCU launch
        // when the user clicks Uninstall); only QuietUninstallString — used by
        // tools doing a silent removal — runs headless. (0.2.3/0.2.4 pointed
        // UninstallString at --quiet too, so clicking Uninstall in Settings
        // appeared to do nothing: no window ever showed.)
        key.SetValue("UninstallString", $"\"{UninstallerExe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{UninstallerExe}\" --uninstall --quiet");
        key.SetValue("EstimatedSize", (int)Math.Min(estimatedKb, int.MaxValue));
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("URLInfoAbout", "https://github.com/baconroblox9999-alt/FluentTube");
        key.SetValue("HelpLink", "https://github.com/baconroblox9999-alt/FluentTube");
        var parts = Version.Split('.');
        int major = parts.Length > 0 && int.TryParse(parts[0], out var mj) ? mj : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out var mn) ? mn : 0;
        key.SetValue("VersionMajor", major);
        key.SetValue("VersionMinor", minor);
        key.SetValue("MajorVersion", major);
        key.SetValue("MinorVersion", minor);
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    public static async Task InstallAsync(bool desktopShortcut, bool launchWhenDone, Action<string>? log = null)
    {
        KillRunningApp();
        WithRetry("create install folder", () => Directory.CreateDirectory(InstallDir));

        // Payload: the embedded portable FluentTube.exe (exact file name matters for .pri resolution).
        var asm = typeof(InstallerCore).Assembly;
        var payloadName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("FluentTube.exe", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                "The app payload (FluentTube.exe) is missing from this setup build. " +
                "Publish the main app to publish-single first, then rebuild the installer.");
        log?.Invoke("Copying files...");
        // Write to a temp name first, then move into place: if Defender locks the
        // destination mid-write the move can be retried without re-extracting.
        var tmpExe = InstalledExe + ".tmp";
        await WithRetryAsync("payload copy", async () =>
        {
            await using var src = asm.GetManifestResourceStream(payloadName)!;
            await using var dst = new FileStream(tmpExe, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
            await src.CopyToAsync(dst);
        }, log);
        await WithRetryAsync("payload move", () =>
        {
            File.Move(tmpExe, InstalledExe, overwrite: true);
            return Task.CompletedTask;
        }, log);

        // Self-copy as the uninstaller.
        var self = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(self) && !self.Equals(UninstallerExe, StringComparison.OrdinalIgnoreCase))
            WithRetry("uninstaller copy", () => File.Copy(self, UninstallerExe, overwrite: true));

        log?.Invoke("Creating shortcuts...");
        try { CreateShortcut(StartMenuShortcut, InstalledExe); } catch { /* non-fatal */ }
        if (desktopShortcut)
        {
            try { CreateShortcut(DesktopShortcut, InstalledExe); } catch { /* non-fatal */ }
        }

        log?.Invoke("Registering uninstaller...");
        var sizeKb = new FileInfo(InstalledExe).Length / 1024;
        RegisterUninstall(sizeKb);

        if (launchWhenDone)
        {
            log?.Invoke("Starting FluentTube...");
            Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });
        }
    }

    public static void Uninstall()
    {
        KillRunningApp();

        foreach (var link in new[] { StartMenuShortcut, DesktopShortcut })
        {
            var l = link;
            RetryIgnore(() => { if (File.Exists(l)) File.Delete(l); });
        }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { /* non-fatal */ }

        // Delete everything except the running Uninstall.exe itself, which a delayed
        // cleanup command removes after this process exits.
        try
        {
            foreach (var file in Directory.EnumerateFiles(InstallDir))
            {
                if (file.Equals(UninstallerExe, StringComparison.OrdinalIgnoreCase)) continue;
                var f = file;
                RetryIgnore(() => File.Delete(f));
            }
            foreach (var dir in Directory.EnumerateDirectories(InstallDir))
            {
                var d = dir;
                RetryIgnore(() => Directory.Delete(d, recursive: true));
            }
        }
        catch { /* install dir may already be gone */ }

        try
        {
            // Two delayed attempts: this process may take a few seconds to fully exit
            // (XAML shutdown), and Windows refuses to delete a running exe image.
            Process.Start(new ProcessStartInfo("cmd.exe",
                $"/c ping 127.0.0.1 -n 8 > nul & rmdir /s /q \"{InstallDir}\" & ping 127.0.0.1 -n 4 > nul & rmdir /s /q \"{InstallDir}\"")
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch { /* non-fatal */ }
    }
}
