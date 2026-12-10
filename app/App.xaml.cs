using Microsoft.UI.Xaml;

namespace YtClient;

public partial class App : Application
{
    public static MainWindow MainWin { get; private set; } = null!;
    public static IntPtr Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(MainWin);

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Write("UnhandledException: " + e.Exception);
            e.Handled = true; // keep the app alive, details are in crash.log
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // RustyPipe looks for rustypipe-botguard in PATH or the working directory.
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        AppSettings.Load();
        Loc.Load(AppSettings.Current.Language);
        Log.Write("App launching");
        // Show the window FIRST, then init the Rust core in the background.
        //
        // The old code blocked the UI thread here with GetAwaiter().GetResult() on
        // InitAsync/SetLocaleAsync. SetLocaleAsync is an async method, so its continuation
        // was posted back to this (blocked) UI thread: a classic sync-over-async deadlock.
        // The process stayed alive with no window, low CPU and no log line -- Windows looked
        // frozen. YtCore gates its calls on the init task instead (see YtCore.Ready), so the
        // first feed still waits for the chosen language/location and the storage dir, but
        // the window appears immediately and init failures/timeouts only degrade the feeds.
        MainWin = new MainWindow();
        MainWin.Activate();
        _ = YtCore.InitCoreAsync();
    }
}
