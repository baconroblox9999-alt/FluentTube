using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

/// <summary>Videos of one playlist, listed with yt-dlp (private playlists work when signed in).</summary>
public sealed partial class PlaylistPage : Page
{
    public PlaylistPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        var playlist = (FeedItem)e.Parameter;
        TitleText.Text = playlist.Title;
        Feed.ItemClicked += Nav.Open;
        var url = $"https://www.youtube.com/playlist?list={playlist.Id}";
        await Feed.LoadAsync(() => YtCore.YtdlpFeedAsync(url, "videos", Account.CookiesArg));
    }
}
