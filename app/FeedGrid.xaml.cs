using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace YtClient;

/// <summary>Grid of videos/channels/playlists with infinite scroll, backed by a Rust feed handle or a custom provider.</summary>
public sealed partial class FeedGrid : UserControl
{
    public ObservableCollection<FeedItem> Items { get; } = new();
    public event Action<FeedItem>? ItemClicked;

    /// <summary>Optional: items for which this returns false are never shown (applies to every page).</summary>
    public Func<FeedItem, bool>? Filter { get; set; }

    /// <summary>false: cards show only thumbnail and title (a channel's own page).</summary>
    public bool ShowMeta { get; set; } = true;

    /// <summary>Optional: loads the next page itself (used by feeds that merge several searches).</summary>
    public Func<Task<FeedResult>>? MoreProvider { get; set; }

    ulong _handle;
    bool _done = true, _loading;

    public FeedGrid()
    {
        InitializeComponent();
        Repeater.ElementPrepared += (_, e) =>
        {
            if (e.Element is not FrameworkElement fe) return;
            fe.Tag = e.Index >= 0 && e.Index < Items.Count ? Items[e.Index] : null;
            fe.Tapped -= Card_Tapped;
            fe.Tapped += Card_Tapped;
        };
        Unloaded += (_, _) => Close();
    }

    void Card_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FeedItem item }) { Log.Write("Tapped a card without an item"); return; }
        Log.Write($"Tapped {item.Kind} {item.Id}");
        ItemClicked?.Invoke(item);
    }

    public async Task LoadAsync(Func<Task<FeedResult>> first)
    {
        Msg.Text = "";
        Log.Write("Feed.LoadAsync: waiting first page");
        try { var r = await first(); Log.Write($"Feed.LoadAsync: first page handle={r.Handle} items={r.Items.Count} done={r.Done}"); Show(r); Log.Write($"Feed.LoadAsync: shown count={Items.Count}"); }
        catch (DllNotFoundException) { Msg.Text = "ytcore.dll not found next to the app. Run: cargo build --release"; }
        catch (Exception ex) { Msg.Text = ex.Message; }
        await FillAsync();
    }

    public async void SetInitial(FeedResult r)
    {
        Show(r);
        await FillAsync();
    }

    void Show(FeedResult r)
    {
        Close();
        Items.Clear();
        _handle = r.Handle;
        _done = r.Done || (r.Handle == 0 && MoreProvider == null);
        Add(r.Items);
        if (Items.Count == 0 && _done && Msg.Text.Length == 0) Msg.Text = Loc.T("Nothing here yet.");
    }

    void Add(IEnumerable<FeedItem> items)
    {
        foreach (var item in items)
        {
            if (Filter != null && !Filter(item)) continue;
            if (!ShowMeta) item.HideMeta = true;
            Items.Add(item);
        }
    }

    // Keep loading pages until the content is taller than the viewport.
    async Task FillAsync()
    {
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(300);
            if (_done || _loading) return;
            Log.Write($"Feed.Fill: iter={i} scrollable={Scroll.ScrollableHeight} offset={Scroll.VerticalOffset} viewport={Scroll.ViewportHeight} repeaterW={Repeater.ActualWidth}");
            if (Scroll.ScrollableHeight - Scroll.VerticalOffset > 600) return;
            await MoreAsync();
        }
    }

    async Task MoreAsync()
    {
        if (_loading || _done || (_handle == 0 && MoreProvider == null)) return;
        _loading = true;
        try
        {
            var r = MoreProvider != null ? await MoreProvider() : await YtCore.FeedMoreAsync(_handle);
            Log.Write($"Feed.MoreAsync: page items={r.Items.Count} done={r.Done}, adding");
            Add(r.Items);
            Log.Write($"Feed.MoreAsync: added, count={Items.Count}");
            _done = r.Done;
        }
        catch (Exception ex)
        {
            Log.Write("Feed page: " + ex.Message);
            _done = true;
        }
        finally { _loading = false; Log.Write($"Feed.MoreAsync done count={Items.Count}"); }
    }

    async void Scroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (Scroll.ScrollableHeight - Scroll.VerticalOffset < 600)
        {
            await MoreAsync();
            await FillAsync();
        }
    }

    void Close()
    {
        if (_handle != 0) YtCore.FeedClose(_handle);
        _handle = 0;
    }
}
