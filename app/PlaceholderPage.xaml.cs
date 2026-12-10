using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage() => InitializeComponent();
    protected override void OnNavigatedTo(NavigationEventArgs e) =>
        Label.Text = Loc.F("{0}: coming in the next phase", Loc.T((string)e.Parameter));
}
