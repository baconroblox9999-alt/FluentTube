using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

/// <summary>The account's notifications (InnerTube FEnotifications via the Rust core).
/// Opening this page marks everything seen: the bell badge clears.</summary>
public sealed partial class NotificationsPage : Page
{
    public NotificationsPage() => InitializeComponent();

    void Page_Loaded(object s, RoutedEventArgs e) => Loc.Apply(this);

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        Loc.Apply(this);
        List.Children.Clear();
        if (!Account.IsSignedIn)
        {
            EmptyText.Text = Loc.T("Sign in to see your notifications");
            EmptyText.Visibility = Visibility.Visible;
            SignInBtn.Visibility = Visibility.Visible;
            return;
        }
        SignInBtn.Visibility = Visibility.Collapsed;
        try
        {
            var items = await YtCore.NotificationsAsync().ConfigureAwait(true);
            foreach (var n in items) List.Children.Add(BuildRow(n));
            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (items.Count == 0)
                EmptyText.Text = Loc.T("No notifications yet. New videos from your subscriptions will show up here.");
            var s = AppSettings.Current;
            s.NotifUnread = 0;
            if (items.Count > 0) s.NotifLastSeen = items[0].Id;
            AppSettings.Save();
            MainWindow.Instance?.RefreshBellBadge();
        }
        catch (Exception ex)
        {
            EmptyText.Text = ex.Message;
            EmptyText.Visibility = Visibility.Visible;
        }
    }

    FrameworkElement BuildRow(NotifItem n)
    {
        var root = new Grid { ColumnSpacing = 12, Padding = new Thickness(8) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (Uri.TryCreate(n.AvatarUrl, UriKind.Absolute, out var au))
            root.Children.Add(new PersonPicture { ProfilePicture = new BitmapImage(au), Width = 40, Height = 40 });
        else
            root.Children.Add(new FontIcon { Glyph = "", FontSize = 20, VerticalAlignment = VerticalAlignment.Top });

        var texts = new StackPanel { Spacing = 2 };
        var head = n.Channel.Length > 0 ? n.Channel : "";
        if (n.Time.Length > 0) head = head.Length > 0 ? $"{head} · {n.Time}" : n.Time;
        if (head.Length > 0)
            texts.Children.Add(new TextBlock { Text = head, FontSize = 12, Opacity = 0.7 });
        texts.Children.Add(new TextBlock { Text = n.Text, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(texts, 1);
        root.Children.Add(texts);

        if (Uri.TryCreate(n.ThumbUrl, UriKind.Absolute, out var tu))
        {
            var g = new Grid { Width = 120, Height = 68, CornerRadius = new CornerRadius(6) };
            g.Children.Add(new Image { Source = new BitmapImage(tu), Stretch = Stretch.UniformToFill });
            Grid.SetColumn(g, 2);
            root.Children.Add(g);
        }

        var btn = new Button
        {
            Content = root,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Tag = n,
            Padding = new Thickness(0),
        };
        btn.Click += Row_Click;
        return btn;
    }

    void Row_Click(object s, RoutedEventArgs e)
    {
        if (s is not Button b || b.Tag is not NotifItem n) return;
        if (n.VideoId.Length > 0)
            MainWindow.Instance?.Navigate(typeof(WatchPage),
                new FeedItem { Kind = "video", Id = n.VideoId, Title = n.Text });
        else if (n.ChannelId.Length > 0)
            MainWindow.Instance?.Navigate(typeof(ChannelPage), n.ChannelId);
    }

    void Gear_Click(object s, RoutedEventArgs e) => MainWindow.Instance?.Navigate(typeof(SettingsPage), null);

    async void SignIn_Click(object s, RoutedEventArgs e) => await Login.StartAsync(Content.XamlRoot);
}
