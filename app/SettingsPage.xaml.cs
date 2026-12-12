using System.Reflection;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace YtClient;

public sealed partial class SettingsPage : Page
{
    static readonly (string Key, string Label)[] Cats =
    {
        ("sponsor", "Sponsor"),
        ("selfpromo", "Self-promotion"),
        ("interaction", "Interaction reminder (like / subscribe)"),
        ("intro", "Intermission / intro animation"),
        ("outro", "Endcards / credits"),
        ("preview", "Preview / recap"),
    };

    bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var s = AppSettings.Current;
        foreach (var cb in new[] { QualityBox, SeekBox, ThemeBox, NotifBadgeBox, NotifPollBox }) Loc.TranslateComboItems(cb);
        Loaded += (_, _) => Loc.Apply(this);
        // Always shows the version of the running build (from the assembly version),
        // never a hardcoded number that goes stale.
        AboutExpander.Description = Loc.F("Version {0}",
            System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "");

        foreach (var item in QualityBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.MaxHeight.ToString()) QualityBox.SelectedItem = item;
        foreach (var item in ThemeBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.Theme) ThemeBox.SelectedItem = item;
        foreach (var item in SeekBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.SeekStep.ToString()) SeekBox.SelectedItem = item;
        LangBox.ItemsSource = Lang.All;
        LangBox.SelectedItem = Lang.All.FirstOrDefault(l => l.Code == s.Language) ?? Lang.All[0];
        CountryBox.ItemsSource = Lang.Countries;
        CountryBox.SelectedItem = Lang.Countries.FirstOrDefault(c => c.Code == s.Country) ?? Lang.Countries[0];
        HwSwitch.IsOn = s.Hwdec;
        SbSwitch.IsOn = s.SbEnabled;
        NotifToastSwitch.IsOn = s.NotifToast;
        foreach (var item in NotifBadgeBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.NotifBadge) NotifBadgeBox.SelectedItem = item;
        foreach (var item in NotifPollBox.Items.Cast<ComboBoxItem>())
            if ((string)item.Tag == s.NotifPollMinutes.ToString()) NotifPollBox.SelectedItem = item;

        foreach (var (key, label) in Cats)
        {
            var sw = new ToggleSwitch { IsOn = s.SbCategories.Contains(key), Tag = key };
            sw.Toggled += Cat_Toggled;
            SbExpander.Items.Add(new SettingsCard { Header = Loc.T(label), Content = sw });
        }
        _loading = false;
    }

    void Quality_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || QualityBox.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        AppSettings.Current.MaxHeight = int.Parse(t);
        AppSettings.Save();
    }

    void Seek_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || SeekBox.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        AppSettings.Current.SeekStep = int.Parse(t);
        AppSettings.Save();
    }

    void Lang_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || LangBox.SelectedItem is not LangInfo l) return;
        AppSettings.Current.Language = l.Code;
        AppSettings.Save();
        _ = MainWindow.Instance?.ReloadLanguageAsync();
    }

    void Country_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || CountryBox.SelectedItem is not CountryInfo c) return;
        AppSettings.Current.Country = c.Code;
        AppSettings.Save();
        _ = MainWindow.Instance?.ApplyLocaleAsync();
    }

    // Back to the first-run state (settings and sign-in), then the setup screens run again.
    async void Reset_Click(object s, RoutedEventArgs e)
    {
        MainWindow.PlayerVisible?.Invoke(false);
        try
        {
            var dialog = new ContentDialog
            {
                Title = Loc.T("Reset FluentTube"),
                Content = Loc.T("This resets all settings, signs you out and shows the setup screens again."),
                PrimaryButtonText = Loc.T("Reset"),
                CloseButtonText = Loc.T("Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        }
        finally { MainWindow.PlayerVisible?.Invoke(true); }

        Account.SignOut();
        AppSettings.ResetToDefaults();
        MainWindow.Instance?.RestartSetup();
    }

    void Hw_Toggled(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.Hwdec = HwSwitch.IsOn;
        AppSettings.Save();
    }

    void Theme_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        AppSettings.Current.Theme = t;
        AppSettings.Save();
        MainWindow.Instance?.ApplyTheme();
    }

    void Sb_Toggled(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.SbEnabled = SbSwitch.IsOn;
        AppSettings.Save();
    }

    void Cat_Toggled(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        var sw = (ToggleSwitch)s;
        var key = (string)sw.Tag;
        var list = AppSettings.Current.SbCategories;
        list.Remove(key);
        if (sw.IsOn) list.Add(key);
        AppSettings.Save();
    }

    void NotifToast_Toggled(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.NotifToast = NotifToastSwitch.IsOn;
        AppSettings.Save();
    }

    void NotifBadge_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || NotifBadgeBox.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        AppSettings.Current.NotifBadge = t;
        AppSettings.Save();
        MainWindow.Instance?.RefreshBellBadge();
    }

    void NotifPoll_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || NotifPollBox.SelectedItem is not ComboBoxItem { Tag: string t }) return;
        AppSettings.Current.NotifPollMinutes = int.Parse(t);
        AppSettings.Save();
        MainWindow.Instance?.RestartNotifPolling();
    }
}
