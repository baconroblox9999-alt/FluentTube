using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

public sealed partial class ChannelPage : Page
{
    string _id = "";
    bool _playlistsLoaded, _aboutLoaded;

    public ChannelPage()
    {
        InitializeComponent();
        VideosFeed.ShowMeta = false; // thumbnail and title only on a channel's own page
        Loaded += (_, _) => Loc.Apply(this);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _id = (string)e.Parameter;
        UpdateSubscribeButton();
        VideosFeed.ItemClicked += Nav.Open;
        PlaylistsFeed.ItemClicked += Nav.Open;
        try
        {
            var ch = await YtCore.ChannelAsync(_id);
            NameText.Text = ch.Name;
            MetaText.Text = ch.Meta;
            DescText.Text = ch.Description;
            if (Uri.TryCreate(ch.AvatarUrl, UriKind.Absolute, out var u)) AvatarImg.Source = new BitmapImage(u);
            VideosFeed.SetInitial(ch.Feed);
        }
        catch (Exception ex) { Msg.Text = ex.Message; }
    }

    void UpdateSubscribeButton() =>
        SubscribeBtn.Content = Loc.T(LocalSubscriptions.IsSubscribed(_id) ? "Subscribed" : "Subscribe");

    async void Subscribe_Click(object sender, RoutedEventArgs e)
    {
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to subscribe to channels");
            return;
        }
        bool subscribed = LocalSubscriptions.IsSubscribed(_id);
        if (await SocialActions.TryAsync(subscribed ? "unsubscribe" : "subscribe", _id, m => Msg.Text = m))
        {
            LocalSubscriptions.Set(_id, !subscribed);
            UpdateSubscribeButton();
        }
    }

    async void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (VideosFeed == null) return; // fired during InitializeComponent
        int i = sender.Items.IndexOf(sender.SelectedItem);
        VideosFeed.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaylistsFeed.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        AboutPane.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
        PostsPane.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed;

        if (i == 1 && !_playlistsLoaded)
        {
            _playlistsLoaded = true;
            await PlaylistsFeed.LoadAsync(() => YtCore.ChannelPlaylistsAsync(_id));
        }
        else if (i == 2 && !_aboutLoaded)
        {
            _aboutLoaded = true;
            try { AboutText.Text = await YtCore.ChannelAboutAsync(_id); }
            catch (Exception ex) { AboutText.Text = ex.Message; }
        }
    }
}
