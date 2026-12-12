using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;

namespace FluentTubeInstaller;

public sealed partial class MainWindow : Window
{
    bool _busy;
    bool _done;

    public MainWindow()
    {
        InitializeComponent();
        Title = App.UninstallMode ? "Uninstall FluentTube" : "FluentTube Setup";
        // Blend the caption buttons into the WinUI content (no white band at the
        // top), and lock the window size: no maximize, no manual resizing — like a
        // Microsoft Store / MSIX install dialog.
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
        }
        AppWindow.Resize(new SizeInt32(660, 450));
        AppWindow.Move(new PointInt32(
            (AppWindow.Position.X + 100), (AppWindow.Position.Y + 60)));
        try { AppWindow.SetIcon(ExtractEmbedded("FluentTubeInstaller.Assets.FluentTube.ico", "FluentTube-Setup.ico")); } catch { }
        try
        {
            LogoImg.Source = new BitmapImage(new Uri(
                ExtractEmbedded("FluentTubeInstaller.Assets.Logo.png", "FluentTube-Setup-Logo.png")));
        }
        catch { }

        VersionText.Text = $"Version: {InstallerCore.Version}";
        if (App.UninstallMode)
        {
            TitleText.Text = "Uninstall FluentTube?";
            BulletsPanel.Visibility = Visibility.Collapsed;
            UninstallInfo.Visibility = Visibility.Visible;
            UninstallInfo.Text = $"This removes FluentTube from {InstallerCore.InstallDir}, including its shortcuts. " +
                            "Your settings and sign-in stay in %LOCALAPPDATA%\\FluentTube.";
            LaunchBox.Visibility = Visibility.Collapsed;
            PrimaryBtn.Content = "Uninstall";
            CancelBtn.Content = "Keep";
            if (App.Quiet) _ = DispatcherQueue.TryEnqueue(async () => await RunUninstallAsync());
        }
        else
        {
            TitleText.Text = "Install FluentTube?";
            if (App.SilentInstall) _ = DispatcherQueue.TryEnqueue(async () => await RunInstallAsync(silent: true));
        }
    }

    /// <summary>Writes an embedded resource out to a temp file (the distributed
    /// Setup.exe is a single file, so no loose Assets folder sits next to it).</summary>
    static string ExtractEmbedded(string resourceName, string fileName)
    {
        var path = Path.Combine(Path.GetTempPath(), fileName);
        using var src = typeof(MainWindow).Assembly.GetManifestResourceStream(resourceName);
        if (src == null) return path;
        using var dst = File.Create(path);
        src.CopyTo(dst);
        return path;
    }

    void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        PrimaryBtn.IsEnabled = !busy;
        CancelBtn.IsEnabled = !busy;
        if (status != null) StatusText.Text = status;
    }

    async Task RunInstallAsync(bool silent = false)
    {
        if (_busy || _done) return;
        SetBusy(true, "Installing...");
        try
        {
            // The core's step logs ("Copying file ...") stay out of the UI: the
            // dialog just says "Installing..." like a Store/MSIX install.
            await InstallerCore.InstallAsync(
                false,
                !silent && LaunchBox.IsChecked == true,
                _ => { });
            _done = true;
            if (silent)
            {
                Environment.Exit(0);
                return;
            }
            TitleText.Text = "FluentTube installed";
            StatusText.Text = "FluentTube has been installed.";
            PrimaryBtn.Content = "Finish";
            CancelBtn.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Installation failed: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    async Task RunUninstallAsync()
    {
        if (_busy || _done) return;
        SetBusy(true, "Uninstalling...");
        await Task.Run(InstallerCore.Uninstall);
        _done = true;
        if (App.Quiet)
        {
            Environment.Exit(0);
            return;
        }
        TitleText.Text = "FluentTube uninstalled";
        StatusText.Text = "FluentTube has been uninstalled.";
        PrimaryBtn.Content = "Close";
        CancelBtn.Visibility = Visibility.Collapsed;
        SetBusy(false);
    }

    async void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (_done) { Close(); return; }
        if (App.UninstallMode) await RunUninstallAsync();
        else await RunInstallAsync();
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
