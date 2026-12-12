using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;

namespace YtClient;

/// <summary>libmpv inside a native child window. Every mpv call runs on one worker thread, so the UI thread can never
/// block on mpv (mpv's video thread may need the UI thread to answer window messages, which used to freeze the app
/// while a video was opening). The UI only reads values that the worker cached.</summary>
public sealed class MpvPlayer : IDisposable
{
    const string Mpv = "libmpv-2.dll";
    [DllImport(Mpv)] static extern ulong mpv_client_api_version();
    [DllImport(Mpv)] static extern IntPtr mpv_create();
    [DllImport(Mpv)] static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Mpv)] static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Mpv)] static extern int mpv_set_option_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
    [DllImport(Mpv)] static extern int mpv_set_property_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
    [DllImport(Mpv)] static extern int mpv_command(IntPtr ctx, IntPtr[] args);
    [DllImport(Mpv)] static extern int mpv_get_property(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, ref double data);
    [DllImport(Mpv)] static extern IntPtr mpv_get_property_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Mpv)] static extern void mpv_free(IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(int ex, string cls, string? name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);

    const uint WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000;
    const uint SWP_NOACTIVATE = 0x0010;
    const int MPV_FORMAT_DOUBLE = 5;

    /// <summary>true: mpv's built-in ytdl hook runs yt-dlp (must be in PATH or next to the app).</summary>
    public static bool UseYtDlp = true;

    readonly IntPtr _hwnd;
    readonly DispatcherQueue _ui;
    readonly BlockingCollection<Action> _queue = new();
    IntPtr _ctx;
    volatile bool _running, _stop, _paused, _atEnd, _idle;
    bool _disposed;
    string? _page;
    double _position, _duration;

    public MpvPlayer(IntPtr parentHwnd)
    {
        _ = mpv_client_api_version(); // throws here, on the caller, when libmpv-2.dll is missing or cannot be loaded
        _ui = DispatcherQueue.GetForCurrentThread();
        _hwnd = CreateWindowExW(0, "Static", null, WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS, 0, 0, 16, 9,
            parentHwnd, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        new Thread(Run) { IsBackground = true, Name = "mpv" }.Start();
    }

    // ---- values for the UI (cached by the worker) ------------------------------------------

    public double Position => Volatile.Read(ref _position);
    public double Duration => Volatile.Read(ref _duration);
    public bool Paused => _paused;
    public bool AtEnd => _atEnd;
    public bool IdleActive => _idle;

    // ---- window (UI thread) ----------------------------------------------------------------

    public void Move(int x, int y, int w, int h) => SetWindowPos(_hwnd, IntPtr.Zero, x, y, Math.Max(w, 1), Math.Max(h, 1), SWP_NOACTIVATE);
    public void SetVisible(bool visible) => ShowWindow(_hwnd, visible ? 5 : 0);

    // ---- commands (queued for the worker) --------------------------------------------------

    /// <summary>Hand mpv the normal YouTube page URL; its ytdl hook runs yt-dlp to find the streams.</summary>
    public void PlayPage(string pageUrl) => Enqueue(() =>
    {
        _page = pageUrl;
        Volatile.Write(ref _position, 0);
        Volatile.Write(ref _duration, 0);
        _atEnd = false;
        Cmd("loadfile", pageUrl, "replace");
        SetProp("pause", "no");
    });

    /// <summary>Play direct stream URLs (fallback when the page/yt-dlp hook fails). Audio is optional.</summary>
    public void PlayDirect(string videoUrl, string? audioUrl, double startAt)
    {
        Enqueue(() =>
        {
            Volatile.Write(ref _position, 0);
            Volatile.Write(ref _duration, 0);
            _atEnd = false;
            Cmd("loadfile", videoUrl, "replace", "-1", "start=" + startAt.ToString("F1", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(audioUrl)) Cmd("audio-add", audioUrl, "select");
            SetProp("pause", "no");
        });
    }

    /// <summary>Reload the same video at another resolution cap, keeping the position.</summary>
    public void ChangeQuality(int maxHeight) => Enqueue(() =>
    {
        if (_page == null) return;
        var pos = GetD("time-pos");
        SetProp("ytdl-format", FormatFor(maxHeight));
        Cmd("loadfile", _page, "replace", "-1", "start=" + pos.ToString("F1", CultureInfo.InvariantCulture));
    });

    /// <summary>Pause or resume. When the video has finished, this starts it again from the beginning.</summary>
    public void TogglePause() => Enqueue(() =>
    {
        if (GetS("eof-reached") == "yes")
        {
            Cmd("seek", "0", "absolute");
            SetProp("pause", "no");
        }
        else SetProp("pause", GetS("pause") == "yes" ? "no" : "yes");
    });

    public void SetLoop(bool repeat) => Enqueue(() => SetProp("loop-file", repeat ? "inf" : "no"));
    public void SetSpeed(double speed) => Enqueue(() => SetProp("speed", speed.ToString("0.##", CultureInfo.InvariantCulture)));
    public void SetVolume(double volume) => Enqueue(() => SetProp("volume", ((int)volume).ToString(CultureInfo.InvariantCulture)));
    public void Seek(double seconds) => Enqueue(() => Cmd("seek", seconds.ToString("F3", CultureInfo.InvariantCulture), "absolute"));
    public void SeekRelative(double delta) => Enqueue(() => Cmd("seek", delta.ToString("F1", CultureInfo.InvariantCulture), "relative"));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ShowWindow(_hwnd, 0);
        if (_running) _queue.Add(() => _stop = true); // the worker destroys mpv, then the window
        else DestroyWindow(_hwnd);
    }

    // ---- worker thread ---------------------------------------------------------------------

    void Run()
    {
        try { Init(); }
        catch (Exception ex)
        {
            Log.Write("mpv init: " + ex);
            return;
        }
        _running = true;
        while (!_stop)
        {
            if (_queue.TryTake(out var work, 200))
            {
                try { work(); }
                catch (Exception ex) { Log.Write("mpv command: " + ex.Message); }
            }
            Poll();
        }
        if (_ctx != IntPtr.Zero)
        {
            mpv_terminate_destroy(_ctx);
            _ctx = IntPtr.Zero;
        }
        _ui.TryEnqueue(() => DestroyWindow(_hwnd));
    }

    void Init()
    {
        _ctx = mpv_create();
        Opt("wid", ((long)_hwnd).ToString(CultureInfo.InvariantCulture));
        Opt("ytdl", UseYtDlp ? "yes" : "no");
        // Portable build: a yt-dlp.exe next to the app wins over the one in PATH.
        var localYtDlp = Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
        if (File.Exists(localYtDlp))
            Opt("script-opts", $"ytdl_hook-ytdl_path=%{Encoding.UTF8.GetByteCount(localYtDlp)}%{localYtDlp}");
        if (Account.IsSignedIn) // signed in: yt-dlp may use the saved session
            Opt("ytdl-raw-options", $"cookies=%{Encoding.UTF8.GetByteCount(Account.CookiesPath)}%{Account.CookiesPath}");
        Opt("ytdl-format", FormatFor(AppSettings.Current.MaxHeight));
        Opt("log-file", Path.Combine(AppSettings.Dir, "mpv.log"));
        Opt("msg-level", "all=v");
        Opt("hwdec", AppSettings.Current.Hwdec ? "auto-safe" : "no");
        Opt("keep-open", "yes");
        Opt("osc", "no");
        Opt("input-default-bindings", "no");
        Opt("input-vo-keyboard", "no");
        mpv_initialize(_ctx);
    }

    void Poll()
    {
        if (_ctx == IntPtr.Zero) return;
        Volatile.Write(ref _position, GetD("time-pos"));
        Volatile.Write(ref _duration, GetD("duration"));
        _paused = GetS("pause") == "yes";
        _atEnd = GetS("eof-reached") == "yes";
        _idle = GetS("idle-active") == "yes";
    }

    void Enqueue(Action work)
    {
        if (_disposed) return;
        try { _queue.Add(work); }
        catch (InvalidOperationException) { /* shutting down */ }
    }

    // ---- mpv helpers (worker thread only) --------------------------------------------------

    static string FormatFor(int h) => $"bestvideo[height<={h}]+bestaudio/best[height<={h}]/best";

    void Opt(string name, string value) => mpv_set_option_string(_ctx, name, value);
    void SetProp(string name, string value) => mpv_set_property_string(_ctx, name, value);

    void Cmd(params string[] args)
    {
        var p = new IntPtr[args.Length + 1];
        for (int i = 0; i < args.Length; i++) p[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
        try { mpv_command(_ctx, p); }
        finally { foreach (var x in p) if (x != IntPtr.Zero) Marshal.FreeCoTaskMem(x); }
    }

    double GetD(string name)
    {
        double value = 0;
        return mpv_get_property(_ctx, name, MPV_FORMAT_DOUBLE, ref value) >= 0 ? value : 0;
    }

    string? GetS(string name)
    {
        var p = mpv_get_property_string(_ctx, name);
        if (p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(p); }
        finally { mpv_free(p); }
    }
}
