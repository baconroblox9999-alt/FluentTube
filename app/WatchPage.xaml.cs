using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;

namespace YtClient;

public sealed partial class WatchPage : Page
{
    public ObservableCollection<FeedItem> Related { get; } = new();
    public ObservableCollection<CommentItem> Comments { get; } = new();

    static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2 };
    static readonly int[] Heights = { 360, 480, 720, 1080, 1440, 2160 };

    MpvPlayer? _mpv;
    DispatcherQueueTimer? _timer;
    List<Segment> _segs = new();
    (int, int, int, int) _last;
    bool _updating, _init = true, _volDirty, _loadingVideo;
    double _lastSkipEnd = -1;
    DateTime _toastUntil, _loadStart;
    ulong _recHandle, _comHandle, _likeCount, _dislikeCount;
    bool _recDone = true, _comDone = true, _recLoading, _comLoading, _liked, _disliked;
    string _channelId = "", _videoId = "", _pageUrl = "";
    int _loadRetries;
    bool _directTried, _retrying, _loadFailed;
    double _lastPos;
    DateTime _lastAdvance = DateTime.UtcNow;

    public WatchPage()
    {
        InitializeComponent();
        SpeedBox.ItemsSource = Speeds.Select(s => $"{s}x").ToList();
        SpeedBox.SelectedIndex = Array.IndexOf(Speeds, 1.0);
        QualityBox.ItemsSource = Heights.Select(h => $"{h}p").ToList();
        QualityBox.SelectedIndex = Math.Max(0, Array.FindIndex(Heights, h => h >= AppSettings.Current.MaxHeight));
        VolBar.Value = AppSettings.Current.Volume; // remembered between videos
        _init = false;

        LayoutUpdated += (_, _) => PositionPlayer();
        Loaded += (_, _) => Focus(FocusState.Programmatic);
        Loaded += (_, _) => Loc.Apply(this);
        // The tapped item is looked up by index (the repeater does not set a DataContext on its elements).
        RecRepeater.ElementPrepared += (_, e) =>
        {
            if (e.Element is not FrameworkElement fe) return;
            fe.Tag = e.Index >= 0 && e.Index < Related.Count ? Related[e.Index] : null;
            fe.Tapped -= Related_Tapped;
            fe.Tapped += Related_Tapped;
        };
    }

    // ---- opening a video -------------------------------------------------------------------

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var item = (FeedItem)e.Parameter;
        Fullscreen.Changed += OnFullscreenChanged;
        MainWindow.PlayerVisible = v => { if (!(_loadingVideo && v)) _mpv?.SetVisible(v); };

        try { _mpv = new MpvPlayer(App.Hwnd); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            LoadingRing.IsActive = false;
            StatusText.Text = ex.GetType().Name + ": " + ex.Message;
            _ = OpenVideoAsync(item, startPlayback: false);
            return;
        }
        _mpv.SetVolume(VolBar.Value);
        _mpv.SetLoop(RepeatBtn.IsChecked == true);
        PositionPlayer();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        _ = OpenVideoAsync(item, startPlayback: true);
    }

    /// <summary>Play a video in the existing player and reload everything that belongs to it.
    /// Used for the first video and for a click on a recommended video.</summary>
    async Task OpenVideoAsync(FeedItem item, bool startPlayback = true)
    {
        _videoId = item.Id;

        // Forget the previous video.
        YtCore.FeedClose(_recHandle);
        YtCore.FeedClose(_comHandle);
        _recHandle = _comHandle = 0;
        _recDone = _comDone = true;
        Related.Clear();
        Comments.Clear();
        _segs = new();
        _lastSkipEnd = -1;
        _channelId = "";
        _liked = _disliked = false;
        _likeCount = _dislikeCount = 0;
        TitleText.Text = item.Title;
        ChannelText.Text = item.Subtitle;
        StatsText.Text = "";
        DescText.Text = "";
        CommentsNote.Text = "";
        CommentsHeader.Text = Loc.T("Comments");
        MoreCommentsBtn.Visibility = Visibility.Collapsed;
        UpdateSubscribeButton();
        UpdateReactionUi();

        if (startPlayback && _mpv != null)
        {
            // The spinner shows at once; mpv and yt-dlp work in the background.
            StatusText.Text = Loc.T("Loading via yt-dlp...");
            _loadingVideo = true;
            _loadStart = DateTime.UtcNow;
            _pageUrl = $"https://www.youtube.com/watch?v={item.Id}";
            _loadRetries = 0;
            _directTried = _loadFailed = false;
            _lastPos = 0;
            _lastAdvance = DateTime.UtcNow;
            LoadingRing.IsActive = true;
            _mpv.SetVisible(false);
            _mpv.PlayPage(_pageUrl);
        }
        else StatusText.Text = "";

        _ = LoadInfoAsync(item);

        if (AppSettings.Current.SbEnabled && AppSettings.Current.SbCategories.Count > 0)
        {
            var id = item.Id;
            try
            {
                var segments = await YtCore.SegmentsAsync(id, AppSettings.Current.SbCategories);
                if (id == _videoId) _segs = segments;
            }
            catch { /* SponsorBlock is best-effort */ }
        }
    }

    async Task LoadInfoAsync(FeedItem item)
    {
        var id = item.Id;
        try
        {
            var info = await YtCore.VideoInfoAsync(id); // RustyPipe first, yt-dlp when that fails
            if (id != _videoId) return; // the user already opened another video

            if (info.Title.Length > 0) TitleText.Text = info.Title;
            if (info.ChannelName.Length > 0) ChannelText.Text = info.ChannelName;
            _channelId = info.ChannelId;
            // Seed the signed-out Home with this video's topics. Signed-in accounts get
            // YouTube's own personalized home, so this only matters for guests.
            // Guest-only: never record topics for a signed-in account (see HomePage).
            var topics = Account.IsSignedIn ? new List<string>()
                : info.Tags.Where(t => t.Length > 1).Take(3).ToList();
            if (topics.Count == 0 && info.ChannelName.Length > 0) topics.Add(info.ChannelName);
            if (topics.Count > 0) { AppSettings.Current.LastTopics = topics; AppSettings.Save(); }
            UpdateSubscribeButton();
            _likeCount = info.Likes;
            UpdateReactionUi();
            StatsText.Text = info.Stats;
            DescText.Text = info.Description.Length > 0 ? info.Description : Loc.T("No description.");
            _ = LoadDislikesAsync(id);

            _recHandle = info.Related.Handle;
            _recDone = info.Related.Done || _recHandle == 0;
            foreach (var video in info.Related.Items) Related.Add(video);
            if (Related.Count == 0) await LoadSimilarAsync(id, info.Title.Length > 0 ? info.Title : item.Title);

            _comHandle = info.CommentsHandle;
            _comDone = _comHandle == 0;
            foreach (var comment in info.FirstComments) Comments.Add(comment);
            if (Comments.Count == 0) await MoreCommentsAsync(); // comment pages load lazily
            else UpdateMoreCommentsButton();
        }
        catch (Exception ex)
        {
            Log.Write("Video details: " + ex);
            if (id != _videoId) return;
            StatusText.Text = Loc.T("Could not load details: ") + ex.Message; // visible, not hidden in a collapsed panel
            DescText.Text = Loc.T("No description.");
            if (Related.Count == 0) await LoadSimilarAsync(id, item.Title);
        }
    }

    // YouTube gave no recommendations for this video: list videos similar to its title instead.
    async Task LoadSimilarAsync(string id, string title)
    {
        if (title.Length == 0) return;
        try
        {
            var similar = await YtCore.SearchFeedAsync(title, true);
            if (id != _videoId)
            {
                YtCore.FeedClose(similar.Handle);
                return;
            }
            _recHandle = similar.Handle;
            _recDone = similar.Done || similar.Handle == 0;
            foreach (var video in similar.Items.Where(v => v.Id != id)) Related.Add(video);
        }
        catch (Exception ex) { Log.Write("Similar videos: " + ex.Message); }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        Fullscreen.Changed -= OnFullscreenChanged;
        Fullscreen.Set(false);
        if (_volDirty) { _volDirty = false; AppSettings.Save(); }
        MainWindow.PlayerVisible = null;
        _timer?.Stop();
        _timer = null;
        _mpv?.Dispose();
        _mpv = null;
        YtCore.FeedClose(_recHandle);
        YtCore.FeedClose(_comHandle);
    }

    // ---- recommended videos and comments ---------------------------------------------------

    void Related_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FeedItem item }) return;
        InfoScroll.ChangeView(0, 0, null);
        _ = OpenVideoAsync(item);
    }

    async void RecScroll_ViewChanged(object? s, ScrollViewerViewChangedEventArgs e)
    {
        if (_recLoading || _recDone || _recHandle == 0) return;
        if (RecScroll.ScrollableHeight - RecScroll.VerticalOffset > 500) return;
        var handle = _recHandle;
        var id = _videoId;
        _recLoading = true;
        try
        {
            var page = await YtCore.FeedMoreAsync(handle);
            if (id != _videoId) return;
            foreach (var video in page.Items.Where(v => v.Id != id)) Related.Add(video);
            _recDone = page.Done;
        }
        catch (Exception ex)
        {
            Log.Write("Recommended page: " + ex.Message);
            _recDone = true;
        }
        finally { _recLoading = false; }
    }

    async Task MoreCommentsAsync()
    {
        var handle = _comHandle;
        if (_comLoading || _comDone || handle == 0)
        {
            UpdateMoreCommentsButton();
            return;
        }
        _comLoading = true;
        try
        {
            var (items, done) = await YtCore.CommentsMoreAsync(handle);
            if (handle != _comHandle) return;
            foreach (var comment in items) Comments.Add(comment);
            _comDone = done;
        }
        catch (Exception ex)
        {
            Log.Write("Comments: " + ex.Message);
            _comDone = true;
            CommentsNote.Text = Loc.T("Could not load comments: ") + ex.Message;
        }
        finally
        {
            _comLoading = false;
            UpdateMoreCommentsButton();
        }
    }

    void UpdateMoreCommentsButton()
    {
        MoreCommentsBtn.Visibility = _comDone ? Visibility.Collapsed : Visibility.Visible;
        CommentsHeader.Text = Comments.Count == 0 && _comDone && CommentsNote.Text.Length == 0
            ? Loc.T("Comments are turned off or unavailable")
            : Loc.T("Comments");
    }

    async void MoreComments_Click(object s, RoutedEventArgs e) => await MoreCommentsAsync();

    void Channel_Click(object s, RoutedEventArgs e) => Nav.OpenChannel(_channelId);

    // ---- subscribe, like, dislike ------------------------------------------------------------

    void ShowStatus(string message) => StatusText.Text = message;

    void UpdateSubscribeButton()
    {
        SubscribeBtn.IsEnabled = _channelId.Length > 0;
        SubscribeBtn.Content = Loc.T(LocalSubscriptions.IsSubscribed(_channelId) ? "Subscribed" : "Subscribe");
    }

    void UpdateReactionUi()
    {
        LikeIcon.Glyph = _liked ? "\uEB51" : "\uE8E1";
        DislikeIcon.Glyph = _disliked ? "\uEB50" : "\uE8E0";
        LikeText.Text = _likeCount > 0 ? YtCore.Short(_likeCount) : "";
        DislikeText.Text = _dislikeCount > 0 ? YtCore.Short(_dislikeCount) : "";
    }

    // YouTube hides dislike counts; Return YouTube Dislike estimates them. Purely optional data.
    async Task LoadDislikesAsync(string id)
    {
        try
        {
            var (likes, dislikes) = await YtCore.RydAsync(id);
            if (id != _videoId) return;
            _dislikeCount = dislikes;
            if (_likeCount == 0) _likeCount = likes;
            UpdateReactionUi();
        }
        catch (Exception ex) { Log.Write("RYD: " + ex.Message); }
    }

    async void Subscribe_Click(object s, RoutedEventArgs e)
    {
        if (_channelId.Length == 0) return;
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to subscribe to channels");
            return;
        }
        bool subscribed = LocalSubscriptions.IsSubscribed(_channelId);
        if (await SocialActions.TryAsync(subscribed ? "unsubscribe" : "subscribe", _channelId, ShowStatus))
        {
            LocalSubscriptions.Set(_channelId, !subscribed);
            UpdateSubscribeButton();
        }
    }

    async void Like_Click(object s, RoutedEventArgs e)
    {
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to like or dislike videos");
            return;
        }
        if (!await SocialActions.TryAsync(_liked ? "removelike" : "like", _videoId, ShowStatus)) return;
        if (_liked) { _liked = false; _likeCount = _likeCount > 0 ? _likeCount - 1 : 0; }
        else
        {
            _liked = true;
            _likeCount++;
            if (_disliked) { _disliked = false; _dislikeCount = _dislikeCount > 0 ? _dislikeCount - 1 : 0; }
        }
        UpdateReactionUi();
    }

    async void Dislike_Click(object s, RoutedEventArgs e)
    {
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to like or dislike videos");
            return;
        }
        if (!await SocialActions.TryAsync(_disliked ? "removelike" : "dislike", _videoId, ShowStatus)) return;
        if (_disliked) { _disliked = false; _dislikeCount = _dislikeCount > 0 ? _dislikeCount - 1 : 0; }
        else
        {
            _disliked = true;
            _dislikeCount++;
            if (_liked) { _liked = false; _likeCount = _likeCount > 0 ? _likeCount - 1 : 0; }
        }
        UpdateReactionUi();
    }

    // ---- player ----------------------------------------------------------------------------

    void PositionPlayer()
    {
        if (_mpv == null || PlayerHost.XamlRoot == null || App.MainWin.Content == null) return;
        var s = PlayerHost.XamlRoot.RasterizationScale;
        var p = PlayerHost.TransformToVisual(App.MainWin.Content).TransformPoint(new Point(0, 0));
        var r = ((int)(p.X * s), (int)(p.Y * s), (int)(PlayerHost.ActualWidth * s), (int)(PlayerHost.ActualHeight * s));
        if (r == _last) return;
        _last = r;
        _mpv.Move(r.Item1, r.Item2, r.Item3, r.Item4);
    }

    void PlayerHost_SizeChanged(object s, SizeChangedEventArgs e) => PositionPlayer();

    void Tick()
    {
        if (_mpv == null) return;
        double pos = _mpv.Position, dur = _mpv.Duration;
        if (dur > 0)
        {
            _updating = true;
            SeekBar.Maximum = dur;
            SeekBar.Value = pos;
            _updating = false;
        }
        TimeText.Text = $"{Fmt(pos)} / {Fmt(dur)}";
        if (_volDirty) { _volDirty = false; AppSettings.Save(); }
        // Refresh while finished shows "play again"; otherwise play or pause.
        PlayIcon.Glyph = _mpv.AtEnd ? "\uE72C" : _mpv.Paused ? "\uE768" : "\uE769";

        if (_loadingVideo)
        {
            double waited = (DateTime.UtcNow - _loadStart).TotalSeconds;
            // The first 0.7 s are ignored: the position of the previous video may still be reported.
            if (pos > 0.1 && waited > 0.7)
            {
                _loadingVideo = false;
                _loadRetries = 0;
                _loadFailed = false;
                LoadingRing.IsActive = false;
                _mpv.SetVisible(true);
                StatusText.Text = "";
            }
            else if (!_retrying && waited > 12 && _mpv.IdleActive)
            {
                // mpv went idle without a stream: the page load failed, retry instead of waiting.
                _ = RetryLoadAsync();
            }
            else if (!_retrying && waited > 45)
            {
                _ = RetryLoadAsync();
            }
        }
        else if (!_loadFailed && dur > 0 && !_mpv.Paused && !_mpv.AtEnd)
        {
            // Stall watchdog: the position stopped advancing while playback should run.
            if (Math.Abs(pos - _lastPos) > 0.05) { _lastPos = pos; _lastAdvance = DateTime.UtcNow; }
            else if ((DateTime.UtcNow - _lastAdvance).TotalSeconds > 10 && !_retrying)
            {
                _lastAdvance = DateTime.UtcNow;
                _ = RetryLoadAsync(atPos: pos);
            }
        }

        if (AppSettings.Current.SbEnabled)
        {
            foreach (var sg in _segs)
            {
                if (pos >= sg.Start && pos < sg.End - 0.4 && sg.End != _lastSkipEnd)
                {
                    _lastSkipEnd = sg.End;
                    _mpv.Seek(sg.End);
                    Toast.Text = Loc.F("SponsorBlock: skipped {0}", sg.Category);
                    _toastUntil = DateTime.UtcNow.AddSeconds(2.5);
                    break;
                }
            }
        }
        if (DateTime.UtcNow > _toastUntil) Toast.Text = "";
    }

    // Playback failed (mpv idle / timed out / stalled mid-video): retry the page load
    // twice, then fall back to direct stream URLs from the Rust core, keeping position.
    async Task RetryLoadAsync(double atPos = 0)
    {
        if (_retrying || _mpv == null) return;
        _retrying = true;
        var id = _videoId;
        void Fail()
        {
            _loadingVideo = false;
            _loadFailed = true;
            LoadingRing.IsActive = false;
            StatusText.Text = Loc.T("Couldn't load this video. Press play to try again, or check mpv.log in %LOCALAPPDATA%\\FluentTube.");
            Log.Write($"Player: giving up on {id} after retries");
        }
        try
        {
            if (atPos <= 0 && _loadRetries < 2 && !_directTried)
            {
                _loadRetries++;
                Log.Write($"Player: retry {_loadRetries} for {id} (page load)");
                StatusText.Text = Loc.T("Retrying...");
                LoadingRing.IsActive = true;
                _loadingVideo = true;
                _loadStart = DateTime.UtcNow;
                _mpv.PlayPage(_pageUrl);
                return;
            }
            if (_directTried && atPos <= 0) { Fail(); return; }
            Log.Write($"Player: direct stream fallback for {id} at {atPos:0}s");
            StatusText.Text = Loc.T("Retrying...");
            LoadingRing.IsActive = true;
            var info = await YtCore.PlayerAsync(id, (uint)AppSettings.Current.MaxHeight);
            if (id != _videoId || _mpv == null) return; // user moved to another video
            _directTried = true;
            _loadingVideo = true;
            _loadStart = DateTime.UtcNow;
            if (info.MuxedUrl != null) _mpv.PlayDirect(info.MuxedUrl, null, atPos);
            else if (info.VideoUrl != null) _mpv.PlayDirect(info.VideoUrl, info.AudioUrl, atPos);
            else Fail();
        }
        catch (Exception ex)
        {
            Log.Write("Player retry: " + ex.Message);
            Fail();
        }
        finally { _retrying = false; }
    }

    static string Fmt(double s)
    {
        var t = TimeSpan.FromSeconds(Math.Max(s, 0));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    void PlayBtn_Click(object s, RoutedEventArgs e)
    {
        if (_loadFailed && _mpv != null)
        {
            // Manual restart of the whole retry ladder after a total failure.
            _loadFailed = false;
            _directTried = false;
            _loadRetries = 0;
            _loadingVideo = true;
            _loadStart = DateTime.UtcNow;
            LoadingRing.IsActive = true;
            StatusText.Text = Loc.T("Loading via yt-dlp...");
            _mpv.PlayPage(_pageUrl);
            return;
        }
        _mpv?.TogglePause();
    }
    void RepeatBtn_Click(object s, RoutedEventArgs e) => _mpv?.SetLoop(RepeatBtn.IsChecked == true);
    void SeekBar_ValueChanged(object s, RangeBaseValueChangedEventArgs e) { if (!_updating) _mpv?.Seek(e.NewValue); }

    void VolBar_ValueChanged(object s, RangeBaseValueChangedEventArgs e)
    {
        _mpv?.SetVolume(e.NewValue);
        if (_init) return;
        AppSettings.Current.Volume = (int)e.NewValue;
        _volDirty = true;
    }

    void SpeedBox_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (_init || SpeedBox.SelectedIndex < 0) return;
        _mpv?.SetSpeed(Speeds[SpeedBox.SelectedIndex]);
    }

    void QualityBox_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (_init || _mpv == null || QualityBox.SelectedIndex < 0) return;
        _mpv.ChangeQuality(Heights[QualityBox.SelectedIndex]);
        StatusText.Text = Loc.T("Loading via yt-dlp...");
    }

    void FsBtn_Click(object s, RoutedEventArgs e) => Fullscreen.Toggle();

    void OnFullscreenChanged(bool on)
    {
        RecCol.Width = new GridLength(on ? 0 : 380);
        RecScroll.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        InfoRow.Height = on ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        PageGrid.ColumnSpacing = on ? 0 : 16;
        PageGrid.Padding = on ? new Thickness(0) : new Thickness(16, 12, 16, 12);
        FsIcon.Glyph = on ? "\uE73F" : "\uE740";
    }

    void Page_KeyDown(object s, KeyRoutedEventArgs e)
    {
        var step = AppSettings.Current.SeekStep;
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Space: _mpv?.TogglePause(); e.Handled = true; break;
            case Windows.System.VirtualKey.F: Fullscreen.Toggle(); e.Handled = true; break;
            case Windows.System.VirtualKey.Escape: if (Fullscreen.IsOn) { Fullscreen.Set(false); e.Handled = true; } break;
            case Windows.System.VirtualKey.Left: _mpv?.SeekRelative(-step); e.Handled = true; break;
            case Windows.System.VirtualKey.Right: _mpv?.SeekRelative(step); e.Handled = true; break;
            case Windows.System.VirtualKey.Up: VolBar.Value = Math.Min(100, VolBar.Value + 5); e.Handled = true; break;
            case Windows.System.VirtualKey.Down: VolBar.Value = Math.Max(0, VolBar.Value - 5); e.Handled = true; break;
        }
    }
}
