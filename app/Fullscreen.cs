using Microsoft.UI.Windowing;

namespace YtClient;

/// <summary>Full screen mode for video playback. The watch page reacts to <see cref="Changed"/> by hiding
/// its side panels; the main window hides its title bar and rail.</summary>
public static class Fullscreen
{
    public static bool IsOn { get; private set; }
    public static event Action<bool>? Changed;

    public static void Toggle() => Set(!IsOn);

    public static void Set(bool on)
    {
        if (IsOn == on) return;
        var w = App.MainWin;
        w.AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        w.SetChromeVisible(!on);
        IsOn = on;
        Changed?.Invoke(on);
    }
}
