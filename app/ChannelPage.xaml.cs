using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

public sealed partial class ChannelPage : Page
{
    string _id = "";
    bool _playlistsLoaded, _aboutLoaded, _postsLoaded, _postsLoading;
    string? _postsCont;

    public ChannelPage()
    {
        InitializeComponent();
        VideosFeed.ShowMeta = false; // thumbnail and title only on a channel's own page
        Loaded += (_, _) => Loc.Apply(this);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _id = (string)e.Parameter;
        _postsLoaded = false;
        _postsCont = null;
        PostsList.Children.Clear();
        PostsMoreBtn.Visibility = Visibility.Collapsed;
        CreatePostBtn.Visibility = Visibility.Collapsed;
        BannerGrid.Visibility = Visibility.Collapsed;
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
            if (Uri.TryCreate(ch.BannerUrl, UriKind.Absolute, out var bu))
            {
                BannerImg.Source = new BitmapImage(bu);
                BannerGrid.Visibility = Visibility.Visible;
            }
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
        else if (i == 3 && !_postsLoaded)
        {
            _postsLoaded = true;
            _ = LoadPostsAsync();
        }
    }

    // ---- Community posts tab -------------------------------------------------------------------

    sealed class PostCardState
    {
        public required PostItem Item;
        public required Button LikeBtn;
        public required StackPanel CommentBox;
    }

    async Task LoadPostsAsync()
    {
        if (_postsLoading) return;
        _postsLoading = true;
        try
        {
            // Own channel? Then offer Create post at the top of its Posts tab.
            if (Account.IsSignedIn)
            {
                var own = await YtCore.AccountChannelAsync().ConfigureAwait(true);
                CreatePostBtn.Visibility = own.Length > 0 && own == _id ? Visibility.Visible : Visibility.Collapsed;
            }
            var (items, cont) = await YtCore.ChannelPostsAsync(_id).ConfigureAwait(true);
            _postsCont = cont;
            PostsList.Children.Clear();
            if (items.Count == 0)
                PostsList.Children.Add(new TextBlock { Text = Loc.T("No posts yet."), Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
            foreach (var p in items) PostsList.Children.Add(BuildPostCard(p));
            PostsMoreBtn.Visibility = _postsCont != null ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { Msg.Text = ex.Message; }
        finally { _postsLoading = false; }
    }

    async void PostsMore_Click(object sender, RoutedEventArgs e)
    {
        if (_postsLoading || _postsCont == null) return;
        _postsLoading = true;
        PostsMoreBtn.IsEnabled = false;
        try
        {
            var (items, cont) = await YtCore.ChannelPostsMoreAsync(_postsCont).ConfigureAwait(true);
            _postsCont = cont;
            foreach (var p in items) PostsList.Children.Add(BuildPostCard(p));
            PostsMoreBtn.Visibility = _postsCont != null ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { Msg.Text = ex.Message; }
        finally { _postsLoading = false; PostsMoreBtn.IsEnabled = true; }
    }

    void CreatePost_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance?.Navigate(typeof(CreatePostPage), _id);

    static Image? MakeImg(string url, double height)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        var img = new Image { Source = new BitmapImage(u), Stretch = Stretch.UniformToFill, Height = height };
        return img;
    }

    FrameworkElement BuildPostCard(PostItem p)
    {
        var root = new StackPanel { Spacing = 8, Padding = new Thickness(16), CornerRadius = new CornerRadius(8) };
        root.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        // Author row
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (Uri.TryCreate(p.AvatarUrl, UriKind.Absolute, out var au))
            head.Children.Add(new PersonPicture { ProfilePicture = new BitmapImage(au), Width = 36, Height = 36 });
        var who = new StackPanel { Spacing = 0 };
        who.Children.Add(new TextBlock { Text = p.Author.Length > 0 ? p.Author : Loc.T("Channel"), FontWeight = FontWeights.SemiBold });
        if (p.Time.Length > 0)
            who.Children.Add(new TextBlock { Text = p.Time, FontSize = 12, Opacity = 0.7 });
        head.Children.Add(who);
        root.Children.Add(head);

        if (p.Text.Length > 0)
            root.Children.Add(new TextBlock { Text = p.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });

        if (p.ImageUrl.Length > 0 && MakeImg(p.ImageUrl, 320) is { } img)
        {
            var g = new Grid { CornerRadius = new CornerRadius(8), Height = 320 };
            g.Children.Add(img);
            root.Children.Add(g);
        }

        if (p.VideoId.Length > 0)
        {
            var vb = new Button { HorizontalAlignment = HorizontalAlignment.Left, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "\uE768", FontSize = 14 }, new TextBlock { Text = Loc.T("Watch video") } } } };
            vb.Click += (_, _) => MainWindow.Instance?.Navigate(typeof(WatchPage),
                new FeedItem { Kind = "video", Id = p.VideoId, Title = p.Text });
            root.Children.Add(vb);
        }

        if (p.Poll.Count > 0)
        {
            var poll = new StackPanel { Spacing = 6 };
            foreach (var (text, pct) in p.Poll)
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(new TextBlock { Text = pct > 0 ? $"{text} · {pct}%" : text, TextWrapping = TextWrapping.Wrap });
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, Height = 6 };
                row.Children.Add(bar);
                poll.Children.Add(row);
            }
            if (p.PollTotal.Length > 0)
                poll.Children.Add(new TextBlock { Text = p.PollTotal, FontSize = 12, Opacity = 0.7 });
            root.Children.Add(poll);
        }

        // Actions: like / comment
        var commentBox = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed };
        var box = new TextBox { PlaceholderText = Loc.T("Write a comment…"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var send = new Button { Content = Loc.T("Send"), HorizontalAlignment = HorizontalAlignment.Right };
        commentBox.Children.Add(box);
        commentBox.Children.Add(send);

        var likeBtn = new Button { MinWidth = 90 };
        var commentBtn = new Button { MinWidth = 90, Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new FontIcon { Glyph = "\uE8BD", FontSize = 14 }, new TextBlock { Text = p.CommentCount > 0 ? YtCore.ShortCount(p.CommentCount) : Loc.T("Comment") } } } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(likeBtn);
        actions.Children.Add(commentBtn);
        root.Children.Add(actions);
        root.Children.Add(commentBox);

        var state = new PostCardState { Item = p, LikeBtn = likeBtn, CommentBox = commentBox };
        likeBtn.Tag = state;
        commentBtn.Tag = state;
        send.Tag = state;
        UpdateLikeButton(state);
        likeBtn.Click += PostLike_Click;
        commentBtn.Click += PostCommentToggle_Click;
        send.Click += PostCommentSend_Click;
        box.Tag = state;
        send.Name = "SendBtn";
        // find the box when sending: keep reference via send's Tag companion
        commentBox.Children[0].SetValue(FrameworkElement.TagProperty, state);
        return root;
    }

    void UpdateLikeButton(PostCardState s)
    {
        var p = s.Item;
        s.LikeBtn.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new FontIcon { Glyph = p.Liked ? "\uEB51" : "\uE8E1", FontSize = 14 },
                new TextBlock { Text = p.LikeCount > 0 ? YtCore.ShortCount(p.LikeCount) : Loc.T("Like") }
            }
        };
    }

    async void PostLike_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PostCardState s) return;
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to like posts");
            return;
        }
        var p = s.Item;
        b.IsEnabled = false;
        bool ok = await SocialActions.TryAsync(p.Liked ? "post_removelike" : "post_like", p.PostId, m => Msg.Text = m);
        b.IsEnabled = true;
        if (!ok) return;
        s.Item = p with { Liked = !p.Liked, LikeCount = p.Liked ? (p.LikeCount > 0 ? p.LikeCount - 1 : 0) : p.LikeCount + 1 };
        UpdateLikeButton(s);
    }

    void PostCommentToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button || ((Button)sender).Tag is not PostCardState s) return;
        s.CommentBox.Visibility = s.CommentBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    async void PostCommentSend_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not PostCardState s) return;
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to comment on posts");
            return;
        }
        var box = s.CommentBox.Children.OfType<TextBox>().FirstOrDefault();
        var text = box?.Text.Trim() ?? "";
        if (text.Length == 0) return;
        b.IsEnabled = false;
        try
        {
            await YtCore.PostCommentAsync(s.Item.PostId, s.Item.CommentParams, text).ConfigureAwait(true);
            if (box != null) box.Text = "";
            s.CommentBox.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { Msg.Text = Loc.T("Comment failed: ") + ex.Message; }
        finally { b.IsEnabled = true; }
    }
}
