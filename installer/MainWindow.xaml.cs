using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
        AppWindow.Resize(new SizeInt32(540, 360));
        AppWindow.Move(new PointInt32(
            (AppWindow.Position.X + 100), (AppWindow.Position.Y + 60)));
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "FluentTube.ico")); } catch { }

        VersionText.Text = $"Version {InstallerCore.Version}";
        if (App.UninstallMode)
        {
            TitleText.Text = "Uninstall FluentTube";
            DestText.Text = $"This removes FluentTube from {InstallerCore.InstallDir}, including its shortcuts. " +
                            "Your settings and sign-in stay in %LOCALAPPDATA%\\FluentTube.";
            OptionsPanel.Visibility = Visibility.Collapsed;
            PrimaryBtn.Content = "Uninstall";
            CancelBtn.Content = "Keep";
            if (App.Quiet) _ = DispatcherQueue.TryEnqueue(async () => await RunUninstallAsync());
        }
        else
        {
            TitleText.Text = "Install FluentTube";
            DestText.Text = $"FluentTube will be installed into {InstallerCore.InstallDir}. " +
                            "No administrator rights are needed.";
            if (App.SilentInstall) _ = DispatcherQueue.TryEnqueue(async () => await RunInstallAsync(silent: true));
        }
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
            await InstallerCore.InstallAsync(
                DesktopBox.IsChecked == true,
                !silent && LaunchBox.IsChecked == true,
                log => StatusText.Text = log);
            _done = true;
            if (silent)
            {
                Environment.Exit(0);
                return;
            }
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
