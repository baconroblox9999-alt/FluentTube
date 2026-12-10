using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace YtClient;

/// <summary>First-run setup, modelled on the Windows 11 "Get Started" app.</summary>
public sealed partial class OnboardingView : UserControl
{
    public event Action? Finished;

    int _page;
    bool _init = true;

    public OnboardingView()
    {
        InitializeComponent();
        var s = AppSettings.Current;
        foreach (var item in ThemeBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.Theme) ThemeBox.SelectedItem = item;
        CountryBox.ItemsSource = Lang.Countries;
        CountryBox.SelectedItem = Lang.Countries.FirstOrDefault(c => c.Code == s.Country) ?? Lang.Countries[0];
        LangBox.ItemsSource = Lang.All;
        LangBox.SelectedItem = Lang.All.FirstOrDefault(l => l.Code == s.Language) ?? Lang.All[0];
        _init = false;
        UpdateGoogleButton();
        ShowPage(0);
    }

    /// <summary>Back to the first screen with the current (default) settings selected.</summary>
    public void Restart()
    {
        _init = true;
        var s = AppSettings.Current;
        foreach (var item in ThemeBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.Theme) ThemeBox.SelectedItem = item;
        CountryBox.SelectedItem = Lang.Countries.FirstOrDefault(c => c.Code == s.Country) ?? Lang.Countries[0];
        LangBox.SelectedItem = Lang.All.FirstOrDefault(l => l.Code == s.Language) ?? Lang.All[0];
        _init = false;
        UpdateGoogleButton();
        ShowPage(0);
    }

    void UpdateGoogleButton()
    {
        GoogleBtn.Content = Account.IsSignedIn ? AppSettings.Current.AccountName : "Sign in with your Google Account";
        GoogleBtn.IsEnabled = !Account.IsSignedIn;
    }

    void ShowPage(int i)
    {
        _page = i;
        Page1.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        Page2.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        Page3.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
        BackBtn.IsEnabled = i > 0;
        NextBtn.IsEnabled = i < 2;
        if (i == 2) RefreshFinish();
    }

    // The last screen speaks the language picked on the previous one.
    void RefreshFinish()
    {
        var f = Lang.FinishFor(AppSettings.Current.Language);
        var url = Lang.KoFiUrl;
        FinishTitle.Text = f.Title;
        FinishBody.Text = f.Body.Replace("{link}", url.Length > 0 ? url : f.Soon);
        StartBtn.Content = f.Start;
        KoFiBtn.Content = f.Donate;
        KoFiBtn.Visibility = url.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void GetStarted_Click(object s, RoutedEventArgs e) => ShowPage(1);
    void Home_Click(object s, RoutedEventArgs e) => ShowPage(0);
    void Back_Click(object s, RoutedEventArgs e) => ShowPage(Math.Max(0, _page - 1));
    void Next_Click(object s, RoutedEventArgs e) => ShowPage(Math.Min(2, _page + 1));

    void Theme_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_init || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        AppSettings.Current.Theme = t;
        AppSettings.Save();
        MainWindow.Instance?.ApplyTheme();
    }

    void Country_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_init || CountryBox.SelectedItem is not CountryInfo c) return;
        AppSettings.Current.Country = c.Code;
        AppSettings.Save();
    }

    void Lang_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_init || LangBox.SelectedItem is not LangInfo l) return;
        AppSettings.Current.Language = l.Code;
        AppSettings.Save();
    }

    async void SignIn_Click(object s, RoutedEventArgs e)
    {
        if (await Login.StartAsync(XamlRoot)) UpdateGoogleButton();
    }

    async void KoFi_Click(object s, RoutedEventArgs e)
    {
        if (Uri.TryCreate(Lang.KoFiUrl, UriKind.Absolute, out var u)) await Launcher.LaunchUriAsync(u);
    }

    void Start_Click(object s, RoutedEventArgs e)
    {
        AppSettings.Current.FirstRunDone = true;
        AppSettings.Save();
        Finished?.Invoke();
    }
}
