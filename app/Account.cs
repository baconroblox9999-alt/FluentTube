using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Pickers;
using Windows.System;

namespace YtClient;

/// <summary>Signed-in state. The session itself lives in cookies.txt (Netscape format) next to settings.json.</summary>
public static class Account
{
    public static string CookiesPath => Path.Combine(AppSettings.Dir, "cookies.txt");
    public static bool IsSignedIn => AppSettings.Current.SignedIn && File.Exists(CookiesPath);

    /// <summary>Value for yt-dlp --cookies, or an empty string when signed out.</summary>
    public static string CookiesArg => IsSignedIn ? CookiesPath : "";

    public static event Action? Changed;

    public static void SetSignedIn(string name, string handle, string avatarUrl)
    {
        var s = AppSettings.Current;
        s.SignedIn = true;
        s.AccountName = name;
        s.AccountHandle = handle;
        s.AccountAvatarUrl = avatarUrl;
        AppSettings.Save();
        Changed?.Invoke();
    }

    public static void SignOut()
    {
        try { if (File.Exists(CookiesPath)) File.Delete(CookiesPath); } catch { }
        try
        {
            var webViewData = Path.Combine(AppSettings.Dir, "WebView2");
            if (Directory.Exists(webViewData)) Directory.Delete(webViewData, true);
        }
        catch { /* the browser may still hold files; they are harmless without cookies.txt */ }
        var s = AppSettings.Current;
        s.SignedIn = false;
        s.AccountName = s.AccountHandle = s.AccountAvatarUrl = "";
        s.SubscribedChannels.Clear();
        AppSettings.Save();
        Changed?.Invoke();
    }
}

/// <summary>Which channels this app subscribed to (YouTube is only asked to change, not to report, the state).</summary>
public static class LocalSubscriptions
{
    public static bool IsSubscribed(string channelId) => AppSettings.Current.SubscribedChannels.Contains(channelId);

    public static void Set(string channelId, bool subscribed)
    {
        var list = AppSettings.Current.SubscribedChannels;
        list.Remove(channelId);
        if (subscribed) list.Add(channelId);
        AppSettings.Save();
    }
}

/// <summary>Subscribe / like / dislike through the Rust core.</summary>
public static class SocialActions
{
    public static async Task<bool> TryAsync(string action, string id, Action<string> reportError)
    {
        try
        {
            await YtCore.AccountActionAsync(action, id);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"{action} {id}: {ex.Message}");
            reportError(Loc.T("Action failed: ") + ex.Message);
            return false;
        }
    }
}

/// <summary>Reads and writes Netscape cookies.txt files (the format yt-dlp expects).</summary>
public static class CookieFile
{
    const string Header = "# Netscape HTTP Cookie File";
    static readonly string[] LoginNames = { "SAPISID", "__Secure-3PAPISID", "__Secure-1PAPISID", "SID", "__Secure-3PSID" };

    /// <summary>Make sure the file starts with the header line yt-dlp requires.</summary>
    public static string Normalize(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
        if (lines.Count == 0 || !lines[0].StartsWith("# Netscape")) lines.Insert(0, Header);
        return string.Join("\n", lines) + "\n";
    }

    public static bool HasLoginCookies(string text)
    {
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.StartsWith("#HttpOnly_") ? raw["#HttpOnly_".Length..] : raw;
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var f = line.Split('\t');
            if (f.Length >= 7 && (f[0].Contains("youtube.com") || f[0].Contains("google.com")) && LoginNames.Contains(f[5]))
                return true;
        }
        return false;
    }

    public static string FromWebView(IEnumerable<CoreWebView2Cookie> cookies)
    {
        var sb = new StringBuilder(Header).Append('\n');
        foreach (var c in cookies.GroupBy(c => (c.Domain, c.Path, c.Name)).Select(g => g.First()))
        {
            var domain = c.IsHttpOnly ? "#HttpOnly_" + c.Domain : c.Domain;
            var includeSubdomains = c.Domain.StartsWith('.') ? "TRUE" : "FALSE";
            long expires = c.IsSession ? 0 : ToUnixSeconds(c.Expires);
            sb.Append(domain).Append('\t').Append(includeSubdomains).Append('\t').Append(c.Path).Append('\t')
              .Append(c.IsSecure ? "TRUE" : "FALSE").Append('\t').Append(expires).Append('\t')
              .Append(c.Name).Append('\t').Append(c.Value).Append('\n');
        }
        return sb.ToString();
    }

    // The WebView2 projection exposes Expires as DateTime or DateTimeOffset depending on the package version.
    static long ToUnixSeconds(object expires) => expires switch
    {
        DateTimeOffset o => o.ToUnixTimeSeconds(),
        DateTime d => new DateTimeOffset(d.ToUniversalTime()).ToUnixTimeSeconds(),
        _ => 0,
    };
}

/// <summary>Google sign-in: WebView2 window when the runtime exists, cookies.txt import otherwise.</summary>
public static class Login
{
    public const string WebView2DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    /// <summary>Installed WebView2 Runtime version, or null (for example on a stripped-down Windows).</summary>
    public static string? WebView2Version()
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return string.IsNullOrWhiteSpace(version) ? null : version;
        }
        catch (Exception) { return null; } // runtime missing: never crash, use the fallback dialog
    }

    public static async Task<bool> StartAsync(XamlRoot root)
    {
        if (WebView2Version() == null) return await ShowFallbackAsync(root);
        return await new LoginWindow().RunAsync();
    }

    /// <summary>"You need to sign in ..." dialog with a button that opens the sign-in flow.</summary>
    public static async Task PromptSignInAsync(XamlRoot root, string messageKey)
    {
        MainWindow.PlayerVisible?.Invoke(false);
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.T("Sign in"),
                Content = Loc.T(messageKey),
                PrimaryButtonText = Loc.T("Sign in"),
                CloseButtonText = Loc.T("Close"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = root,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await StartAsync(root);
        }
        finally { MainWindow.PlayerVisible?.Invoke(true); }
    }

    static async Task<bool> ShowFallbackAsync(XamlRoot root)
    {
        bool imported = false;
        MainWindow.PlayerVisible?.Invoke(false);
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.T("WebView2 Runtime is not installed"),
                Content = Loc.T("FluentTube needs the Microsoft WebView2 Runtime to sign in inside the app. You can install it, or import a cookies.txt file exported from your browser."),
                PrimaryButtonText = Loc.T("Import cookies.txt"),
                SecondaryButtonText = Loc.T("Download WebView2 Runtime"),
                CloseButtonText = Loc.T("Close"),
                XamlRoot = root,
            };
            // Keep the dialog open after "Download": the user comes back and imports or restarts.
            dialog.SecondaryButtonClick += async (_, e) =>
            {
                e.Cancel = true;
                await Launcher.LaunchUriAsync(new Uri(WebView2DownloadUrl));
            };
            dialog.PrimaryButtonClick += async (_, e) =>
            {
                var deferral = e.GetDeferral();
                try
                {
                    var (ok, error) = await ImportCookiesAsync();
                    imported = ok;
                    if (!ok) e.Cancel = true; // stay open so the user can try another file
                    if (error != null) dialog.Content = Loc.T(error);
                }
                finally { deferral.Complete(); }
            };
            await dialog.ShowAsync();
        }
        finally { MainWindow.PlayerVisible?.Invoke(true); }
        return imported;
    }

    static async Task<(bool Ok, string? Error)> ImportCookiesAsync()
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Hwnd);
        picker.FileTypeFilter.Add(".txt");
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return (false, null);

        var text = CookieFile.Normalize(await File.ReadAllTextAsync(file.Path));
        if (!CookieFile.HasLoginCookies(text))
            return (false, "That file does not look like a YouTube cookies.txt (no login cookies found).");

        Directory.CreateDirectory(AppSettings.Dir);
        await File.WriteAllTextAsync(Account.CookiesPath, text);
        Account.SetSignedIn(Loc.T("Signed in"), "", ""); // no WebView2, so no name or avatar to read
        return (true, null);
    }
}
