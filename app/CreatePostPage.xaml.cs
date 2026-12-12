using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;

namespace YtClient;

/// <summary>Create a community post on the signed-in account's own channel.
/// Text posts go through the Rust core; image/video/poll uploads are shown in the
/// UI but reported as unsupported rather than pretending they posted.</summary>
public sealed partial class CreatePostPage : Page
{
    string _ownChannelId = "";
    string _pickedPath = "";

    public CreatePostPage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        Loc.Apply(this);
        if (!Account.IsSignedIn)
        {
            Msg.Text = Loc.T("Sign in to create a post");
            ChannelHint.Visibility = Visibility.Visible;
            return;
        }
        _ownChannelId = await YtCore.AccountChannelAsync().ConfigureAwait(true);
        ChannelHint.Visibility = _ownChannelId.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Page_Loaded(object s, RoutedEventArgs e) => Loc.Apply(this);

    string Mode => (ModeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Text";

    void ModeBox_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        bool poll = Mode == "Poll";
        bool media = Mode is "Image" or "Video";
        PollOptions.Visibility = poll ? Visibility.Visible : Visibility.Collapsed;
        AddMediaBtn.Visibility = media ? Visibility.Visible : Visibility.Collapsed;
        AddMediaBtn.Content = Loc.T(Mode == "Video" ? "Add a video" : "Add an image");
        UpdatePostEnabled();
    }

    void PostText_TextChanged(object s, TextChangedEventArgs e) => UpdatePostEnabled();

    void UpdatePostEnabled() =>
        PostBtn.IsEnabled = Mode == "Poll"
            ? Option1.Text.Trim().Length > 0 && Option2.Text.Trim().Length > 0
            : PostText.Text.Trim().Length > 0 || _pickedPath.Length > 0;

    async void AddMedia_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var picker = new FilePickerSafe();
            var file = await picker.PickSingleAsync();
            if (file == null) return;
            _pickedPath = file.Path;
            MediaPreview.Source = new BitmapImage(new Uri(file.Path));
            MediaPreviewGrid.Visibility = Visibility.Visible;
            UpdatePostEnabled();
        }
        catch (Exception ex) { Msg.Text = ex.Message; }
    }

    async void Post_Click(object s, RoutedEventArgs e)
    {
        if (!Account.IsSignedIn)
        {
            await Login.PromptSignInAsync(XamlRoot, "You need to sign in with your Google account to create posts");
            return;
        }
        if (_ownChannelId.Length == 0)
        {
            _ownChannelId = await YtCore.AccountChannelAsync().ConfigureAwait(true);
            ChannelHint.Visibility = _ownChannelId.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_ownChannelId.Length == 0) return;
        }
        if (Mode != "Text")
        {
            Msg.Text = Loc.T("Uploading images, videos or polls to posts is not supported in this build yet.");
            return;
        }
        var text = PostText.Text.Trim();
        if (text.Length == 0) return;
        PostBtn.IsEnabled = false;
        try
        {
            await YtCore.CreatePostTextAsync(text).ConfigureAwait(true);
            PostText.Text = "";
            Msg.Text = Loc.T("Post created");
        }
        catch (Exception ex) { Msg.Text = Loc.T("Could not create the post: ") + ex.Message; }
        finally { PostBtn.IsEnabled = PostText.Text.Trim().Length > 0; }
    }
}

// FileOpenPicker needs a window handle in unpackaged apps.
sealed class FilePickerSafe
{
    public async Task<Windows.Storage.StorageFile?> PickSingleAsync()
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Hwnd);
        return await picker.PickSingleFileAsync();
    }
}
