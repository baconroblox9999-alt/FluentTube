using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

/// <summary>Personal pages (history, playlists, watch later, liked videos), loaded with yt-dlp and the saved cookies.</summary>
public sealed partial class YouPage : Page
{
    static readonly (string Url, string Kind)[] Sources =
    {
        ("https://www.youtube.com/feed/history", "videos"),
        ("https://www.youtube.com/feed/playlists", "playlists"),
        ("https://www.youtube.com/playlist?list=WL", "videos"),
        ("https://www.youtube.com/playlist?list=LL", "videos"),
    };

    readonly bool[] _loaded = new bool[4];
    readonly FeedGrid[] _grids = Array.Empty<FeedGrid>();

    public YouPage()
    {
        InitializeComponent();
        _grids = new[] { HistoryFeed, PlaylistsFeed, WatchLaterFeed, LikedFeed };
        Loaded += (_, _) => Loc.Apply(this);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        bool signedIn = Account.IsSignedIn;
        SignedOutPanel.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        var visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        AccountHeader.Visibility = Tabs.Visibility = ContentGrid.Visibility = visibility;
        if (!signedIn) return;

        var s = AppSettings.Current;
        NameText.Text = s.AccountName;
        HandleText.Text = s.AccountHandle;
        if (Uri.TryCreate(s.AccountAvatarUrl, UriKind.Absolute, out var avatar)) AvatarImg.Source = new BitmapImage(avatar);
        foreach (var grid in _grids) grid.ItemClicked += Nav.Open;
        await LoadTabAsync(0);
    }

    async Task LoadTabAsync(int index)
    {
        if (!Account.IsSignedIn || _loaded[index]) return;
        _loaded[index] = true;
        var (url, kind) = Sources[index];
        await _grids[index].LoadAsync(() => YtCore.YtdlpFeedAsync(url, kind, Account.CookiesArg));
    }

    async void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_grids.Length == 0) return; // fired during InitializeComponent
        int index = sender.Items.IndexOf(sender.SelectedItem);
        if (index < 0) return;
        for (int i = 0; i < _grids.Length; i++) _grids[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        await LoadTabAsync(index);
    }

    async void SignIn_Click(object sender, RoutedEventArgs e) => await Login.StartAsync(XamlRoot);

    void SignOut_Click(object sender, RoutedEventArgs e) => Account.SignOut();
}
