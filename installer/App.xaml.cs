using Microsoft.UI.Xaml;

namespace FluentTubeInstaller;

public partial class App : Application
{
    public static bool UninstallMode { get; private set; }
    public static bool SilentInstall { get; private set; }
    public static bool Quiet { get; private set; }

    public App()
    {
        InitializeComponent();
        var args = Environment.GetCommandLineArgs();
        UninstallMode = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        SilentInstall = args.Any(a => a.Equals("--silent-install", StringComparison.OrdinalIgnoreCase));
        Quiet = args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase));
        if (SilentInstall) UninstallMode = false;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new MainWindow();
        // Silent modes run headless: never show the window (also prevents it being
        // closed mid-install). The queued work still runs on the UI dispatcher.
        if (!SilentInstall && !(UninstallMode && Quiet)) window.Activate();
    }
}
