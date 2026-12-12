using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;

namespace YtClient;

public sealed partial class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }
    /// <summary>The native mpv window sits above XAML, so dialogs hide it while open.</summary>
    public static Action<bool>? PlayerVisible;

    Type? _lastType;
    object? _lastParam;

    /// <summary>True while the full-screen first-run setup is showing. No feed, search or
    /// playback may start behind it; Home loads only after the setup finishes.</summary>
    public bool OnboardingActive { get; private set; }

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        Title = "FluentTube";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);
        AppWindow.Resize(new SizeInt32(1280, 800));

        // Separate popup windows, so menus are drawn above the native video window.
        foreach (var f in new FlyoutBase[] { CreateFlyout, BellFlyout, ProfileFlyout })
            f.ShouldConstrainToRootBounds = false;

        BuildLocaleMenus();
        Account.Changed += () => DispatcherQueue.TryEnqueue(() => { UpdateAccountUi(); RefreshPage(); });
        ContentFrame.Navigated += (_, e) =>
        {
            _lastType = e.SourcePageType;
            _lastParam = e.Parameter;
            BackBtn.Visibility = ContentFrame.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
            DispatcherQueue.TryEnqueue(UpdatePassthrough);
        };
        ApplyTheme();
        Closed += (_, _) => PlayerVisible = null;
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "FluentTube.ico")); } catch { }
        if (Content is FrameworkElement root) root.Loaded += (_, _) => ApplyChromeLanguage();

        Onboarding.Finished += async () =>
        {
            SetOnboarding(false);
            Log.Write("Onboarding finished; applying setup language/location, then loading Home");
            try { await ReloadLanguageAsync(); } // the setup language now applies to the whole app
            catch (Exception ex) { Log.Write("Onboarding finish: " + ex.Message); }
            Rail.SelectedIndex = 0; // first content load happens only now, with the chosen settings
        };
        // Setup screens show only until the user finishes them once (Start sets
        // FirstRunDone; Settings > Reset clears it and re-enters setup). Later
        // launches go straight to Home. (Until 0.2.4.1 setup showed on EVERY
        // launch — including right after installing — because this gate was missing.)
        if (!AppSettings.Current.FirstRunDone)
            EnterOnboarding();
        else
            Rail.SelectedIndex = 0; // load Home (same kick the onboarding-finish handler does)
    }

    public void Navigate(Type page, object? param = null) => ContentFrame.Navigate(page, param);

    // ---- first run, full screen ----------------------------------------------------------

    /// <summary>Show the first-run setup screens again (Settings > Reset).</summary>
    public void RestartSetup()
    {
        Loc.Load(AppSettings.Current.Language);
        ApplyTheme();
        ApplyChromeLanguage();
        Onboarding.Restart();
        _ = YtCore.SetLocaleAsync(AppSettings.Current.Language, AppSettings.Current.Country); // clear language and location
        EnterOnboarding();
    }

    /// <summary>
    /// Enter the full-screen setup with a completely blank slate behind it: the search box
    /// and its suggestions are cleared, the back stack and last-page memory are dropped, and
    /// the current page is left (stopping any playback and closing its feeds) without loading
    /// a new one. Nothing searches or plays while the setup is up; Home loads when it finishes.
    /// </summary>
    void EnterOnboarding()
    {
        SearchBox.Text = "";
        SearchBox.ItemsSource = null;
        ContentFrame.Navigate(typeof(PlaceholderPage), "");
        ContentFrame.BackStack.Clear();
        _lastType = null;
        _lastParam = null;
        BackBtn.Visibility = Visibility.Collapsed;
        Rail.SelectedIndex = -1;
        SetOnboarding(true);
        Log.Write("Onboarding entered: search cleared, content load deferred until setup finishes");
    }

    void SetOnboarding(bool on)
    {
        OnboardingActive = on;
        Onboarding.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        TitleSearch.Visibility = TitleActions.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (!on) DispatcherQueue.TryEnqueue(UpdatePassthrough);
    }

    /// <summary>Hide or show title bar and rail (used by <see cref="Fullscreen"/>).</summary>
    public void SetChromeVisible(bool visible)
    {
        TitleRow.Height = new GridLength(visible ? 48 : 0);
        TitleBarGrid.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RailCol.Width = new GridLength(visible ? 88 : 0);
        Rail.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ContentCard.CornerRadius = visible ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
        ContentCard.BorderThickness = visible ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        if (visible) DispatcherQueue.TryEnqueue(UpdatePassthrough);
    }

    // ---- theme, language, location ---------------------------------------------------------

    public void ApplyTheme()
    {
        if (Content is FrameworkElement fe)
            fe.RequestedTheme = AppSettings.Current.Theme switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        UpdateMenuTexts();
    }

    void BuildLocaleMenus()
    {
        foreach (var l in Lang.All)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = l.Name, GroupName = "lang", Tag = l.Code,
                IsChecked = l.Code == AppSettings.Current.Language,
            };
            item.Click += Language_Click;
            LanguageItem.Items.Add(item);
        }
        foreach (var c in Lang.Countries)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = c.Name, GroupName = "country", Tag = c.Code,
                IsChecked = c.Code == AppSettings.Current.Country,
            };
            item.Click += Country_Click;
            LocationItem.Items.Add(item);
        }
    }

    /// <summary>Menu entries whose text is built from the current settings.</summary>
    void UpdateMenuTexts()
    {
        var s = AppSettings.Current;
        var theme = s.Theme switch { "Light" => "Light", "Dark" => "Dark", _ => "Device theme" };
        AppearanceItem.Text = Loc.F("Appearance: {0}", Loc.T(theme));
        var langName = Lang.All.FirstOrDefault(l => l.Code == s.Language)?.Name ?? "English";
        LanguageItem.Text = Loc.F("Display language: {0}", langName);
        var country = Lang.Countries.FirstOrDefault(c => c.Code == s.Country) ?? Lang.Countries[0];
        LocationItem.Text = Loc.F("Location: {0}", country.Code.Length == 0 ? Loc.T("None") : country.Name);
        UpdateAccountUi();
    }

    /// <summary>Translate the title bar, rail and menus. Pages translate themselves when they load.</summary>
    void ApplyChromeLanguage()
    {
        Loc.Apply(Content, ContentFrame, Onboarding);
        foreach (var f in new FlyoutBase[] { CreateFlyout, BellFlyout, ProfileFlyout }) Loc.ApplyFlyout(f);
        UpdateMenuTexts();
    }

    public async Task ReloadLanguageAsync()
    {
        Loc.Load(AppSettings.Current.Language);
        ApplyChromeLanguage();
        // A page that is playing a video is not rebuilt, so translate it in place.
        if (_lastType == typeof(WatchPage) && ContentFrame.Content is DependencyObject watchPage) Loc.Apply(watchPage);
        await ApplyLocaleAsync();
    }

    /// <summary>Send language and location to the Rust core, then reload the current page.</summary>
    public async Task ApplyLocaleAsync()
    {
        try { await YtCore.SetLocaleAsync(AppSettings.Current.Language, AppSettings.Current.Country); }
        catch (Exception ex) { Log.Write("SetLocale: " + ex.Message); }
        UpdateMenuTexts();
        RefreshPage();
    }

    // A video that is playing is left alone; everything else is rebuilt with the new language/location.
    void RefreshPage()
    {
        if (OnboardingActive || _lastType == null || _lastType == typeof(WatchPage)) return;
        ContentFrame.Navigate(_lastType, _lastParam);
        if (ContentFrame.BackStack.Count > 0) ContentFrame.BackStack.RemoveAt(ContentFrame.BackStack.Count - 1);
        // The page was rebuilt in place, so there is nothing to go back to: keep the back button in sync.
        BackBtn.Visibility = ContentFrame.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
        DispatcherQueue.TryEnqueue(UpdatePassthrough);
    }

    void Language_Click(object s, RoutedEventArgs e)
    {
        AppSettings.Current.Language = (string)((RadioMenuFlyoutItem)s).Tag;
        AppSettings.Save();
        _ = ReloadLanguageAsync();
    }

    void Country_Click(object s, RoutedEventArgs e)
    {
        AppSettings.Current.Country = (string)((RadioMenuFlyoutItem)s).Tag;
        AppSettings.Save();
        _ = ApplyLocaleAsync();
    }

    // ---- title bar plumbing ---------------------------------------------------------------

    // Interactive controls inside a custom title bar must be excluded from the drag region.
    void TitleBar_SizeChanged(object s, SizeChangedEventArgs e) => UpdatePassthrough();

    void UpdatePassthrough()
    {
        if (Content.XamlRoot is not { } xr) return;
        var scale = xr.RasterizationScale;
        var rects = new List<RectInt32>();
        foreach (var el in new FrameworkElement[] { BackBtn, SearchBox, CreateBtn, BellBtn, ProfileBtn })
        {
            if (el.Visibility == Visibility.Collapsed || el.ActualWidth == 0) continue;
            var b = el.TransformToVisual(Content).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            rects.Add(new RectInt32((int)(b.X * scale), (int)(b.Y * scale), (int)(b.Width * scale), (int)(b.Height * scale)));
        }
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
    }

    void Back_Click(object s, RoutedEventArgs e) { if (ContentFrame.CanGoBack) ContentFrame.GoBack(); }

    void Rail_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (Rail.SelectedItem is not ListViewItem { Tag: string tag }) return;
        if (tag == "home") Navigate(typeof(HomePage));
        else if (tag == "You") Navigate(typeof(YouPage));
        else Navigate(typeof(PlaceholderPage), tag);
        ContentFrame.BackStack.Clear();
        BackBtn.Visibility = Visibility.Collapsed;
    }

    async void SearchBox_TextChanged(AutoSuggestBox box, AutoSuggestBoxTextChangedEventArgs a)
    {
        if (a.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var t = box.Text.Trim();
        if (t.Length < 2) { box.ItemsSource = null; return; }
        try
        {
            var list = await YtCore.SuggestAsync(t);
            if (box.Text.Trim() == t) box.ItemsSource = list;
        }
        catch { /* suggestions are optional */ }
    }

    void SearchBox_QuerySubmitted(AutoSuggestBox box, AutoSuggestBoxQuerySubmittedEventArgs a)
    {
        var q = (a.ChosenSuggestion as string) ?? a.QueryText;
        if (string.IsNullOrWhiteSpace(q)) return;
        Rail.SelectedIndex = -1;
        Navigate(typeof(HomePage), q.Trim());
    }

    // ---- menu actions ------------------------------------------------------------------------

    void Theme_Click(object s, RoutedEventArgs e)
    {
        AppSettings.Current.Theme = (string)((MenuFlyoutItem)s).Tag;
        AppSettings.Save();
        ApplyTheme();
    }

    async Task ShowDialogAsync(string title, string body)
    {
        PlayerVisible?.Invoke(false);
        try
        {
            await new ContentDialog
            {
                Title = Loc.T(title),
                Content = Loc.T(body),
                CloseButtonText = Loc.T("Close"),
                XamlRoot = Content.XamlRoot,
            }.ShowAsync();
        }
        finally { PlayerVisible?.Invoke(true); }
    }

    async void Shortcuts_Click(object s, RoutedEventArgs e) => await ShowDialogAsync("Keyboard shortcuts", "Space  \u2014  play / pause\n\u2190 / \u2192  \u2014  seek by the step set in Settings\n\u2191 / \u2193  \u2014  volume\nF  \u2014  full screen\n\n(Click outside the video first so the app receives the keys.)");

    async void SignIn_Click(object s, RoutedEventArgs e) => await Login.StartAsync(Content.XamlRoot);

    void SignOut_Click(object s, RoutedEventArgs e) => Account.SignOut();

    /// <summary>Avatar, name and the sign in / sign out entries follow the account state.</summary>
    void UpdateAccountUi()
    {
        var s = AppSettings.Current;
        bool signedIn = Account.IsSignedIn;
        AccountItem.Text = !signedIn ? Loc.T("Guest")
            : s.AccountHandle.Length > 0 ? $"{s.AccountName} ({s.AccountHandle})" : s.AccountName;
        SignInItem.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        SignOutItem.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        ProfilePic.DisplayName = signedIn ? s.AccountName : "";
        ProfilePic.ProfilePicture = signedIn && Uri.TryCreate(s.AccountAvatarUrl, UriKind.Absolute, out var avatar)
            ? new BitmapImage(avatar) : null;
        RefreshBellBadge();
        RestartNotifPolling();
    }

    void Settings_Click(object s, RoutedEventArgs e)
    {
        Rail.SelectedIndex = -1;
        Navigate(typeof(SettingsPage));
    }

    async void Help_Click(object s, RoutedEventArgs e) => await Launcher.LaunchUriAsync(new Uri("https://support.google.com/youtube"));

    // TODO: replace with your repo's issues page.
    async void Feedback_Click(object s, RoutedEventArgs e) => await Launcher.LaunchUriAsync(new Uri("https://github.com/"));

    void CreatePost_Click(object s, RoutedEventArgs e) => Navigate(typeof(CreatePostPage));

    void ViewAllNotifications_Click(object s, RoutedEventArgs e) => Navigate(typeof(NotificationsPage));

    // ---- Notifications: bell badge, polling, Windows toasts -----------------------------------

    Microsoft.UI.Dispatching.DispatcherQueueTimer? _notifTimer;
    bool _polling;
    static volatile bool _toastRegistered;

    /// <summary>Refresh the bell badge from settings (style: number / dot / off).</summary>
    public void RefreshBellBadge()
    {
        var s = AppSettings.Current;
        bool signedIn = Account.IsSignedIn;
        if (!signedIn)
        {
            BellBadge.Visibility = Visibility.Collapsed;
            BellSummary.Text = Loc.T("Sign in to see your notifications");
            return;
        }
        if (s.NotifBadge == "off" || s.NotifUnread <= 0)
        {
            BellBadge.Visibility = Visibility.Collapsed;
            return;
        }
        // Value 0 renders as a dot in WinUI's InfoBadge.
        BellBadge.Value = s.NotifBadge == "number" ? Math.Min(s.NotifUnread, 99) : 0;
        BellBadge.Visibility = Visibility.Visible;
    }

    public void RestartNotifPolling()
    {
        _notifTimer?.Stop();
        _notifTimer = null;
        if (!Account.IsSignedIn) return;
        _notifTimer = DispatcherQueue.CreateTimer();
        _notifTimer.Interval = TimeSpan.FromMinutes(Math.Max(1, AppSettings.Current.NotifPollMinutes));
        _notifTimer.IsRepeating = true;
        _notifTimer.Tick += (_, _) => _ = PollNotificationsAsync();
        _notifTimer.Start();
        _ = PollNotificationsAsync();
    }

    async Task PollNotificationsAsync()
    {
        if (_polling || !Account.IsSignedIn) return;
        _polling = true;
        try
        {
            var items = await YtCore.NotificationsAsync().ConfigureAwait(true);
            if (items.Count == 0) return;
            var s = AppSettings.Current;
            var newest = items[0].Id;
            if (s.NotifLastSeen.Length == 0)
            {
                // First poll after sign-in: everything currently there counts as unread.
                s.NotifLastSeen = newest;
                if (s.NotifUnread == 0) s.NotifUnread = Math.Min(items.Count, 99);
            }
            else if (newest != s.NotifLastSeen)
            {
                int idx = items.FindIndex(i => i.Id == s.NotifLastSeen);
                int added = idx > 0 ? idx : 1;
                s.NotifUnread = Math.Min(99, s.NotifUnread + added);
                s.NotifLastSeen = newest;
                BellSummary.Text = items[0].Text;
                if (s.NotifToast) ShowToast("FluentTube", items[0].Text);
                Log.Write($"Notifications: {added} new");
            }
            AppSettings.Save();
            RefreshBellBadge();
            // Catch up on the own-channel id for Create post while we are signed in.
            _ = YtCore.AccountChannelAsync();
        }
        catch (Exception ex) { Log.Write("Notifications poll: " + ex.Message); }
        finally { _polling = false; }
    }

    void ShowToast(string title, string body)
    {
        try
        {
            if (!_toastRegistered)
            {
                _toastRegistered = true;
                Microsoft.Windows.AppNotifications.AppNotificationManager.Default.Register();
            }
            var notif = new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification();
            Microsoft.Windows.AppNotifications.AppNotificationManager.Default.Show(notif);
        }
        catch (Exception ex) { Log.Write("Toast: " + ex.Message); }
    }
}
