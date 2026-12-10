using System.Globalization;
using System.Text.Json;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace YtClient;

/// <summary>Translations. The English text itself is the key; Assets\lang\&lt;code&gt;.json maps English -> translation.
/// A missing file or key simply falls back to English, so adding a language is just adding a JSON file.</summary>
public static class Loc
{
    static Dictionary<string, string> _map = new();

    public static string Code { get; private set; } = "en";
    public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

    // For every translated element we remember "English source \u0001 text we wrote" ON the element itself
    // (an attached property). Keeping it on the element matters: a table keyed by the managed wrapper loses its
    // entries when the wrapper is garbage collected, and the element then keeps the previous language.
    const char Separator = '\u0001';
    static readonly DependencyProperty TextState =
        DependencyProperty.RegisterAttached("TextState", typeof(string), typeof(Loc), new PropertyMetadata(null));
    static readonly DependencyProperty DescriptionState =
        DependencyProperty.RegisterAttached("DescriptionState", typeof(string), typeof(Loc), new PropertyMetadata(null));
    static readonly DependencyProperty ToolTipState =
        DependencyProperty.RegisterAttached("ToolTipState", typeof(string), typeof(Loc), new PropertyMetadata(null));

    public static void Load(string code)
    {
        Code = code;
        _map = new();
        try { Culture = CultureInfo.GetCultureInfo(code == "zh" ? "zh-CN" : code); }
        catch (Exception) { Culture = CultureInfo.InvariantCulture; }
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "lang", code + ".json");
            string? json = File.Exists(path) ? File.ReadAllText(path) : null;
            if (json == null)
            {
                // Single-file portable build: the lang files are embedded in the assembly
                // instead of sitting next to the exe, so read them from the manifest.
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var name = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith($"lang.{code}.json", StringComparison.OrdinalIgnoreCase));
                if (name != null) using (var sr = new StreamReader(asm.GetManifestResourceStream(name)!)) json = sr.ReadToEnd();
            }
            if (json != null)
                _map = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        }
        catch (Exception ex) { Log.Write("Loc.Load " + code + ": " + ex.Message); }
    }

    public static string T(string en) => _map.TryGetValue(en, out var t) && t.Length > 0 ? t : en;
    public static string F(string en, params object[] args) => string.Format(T(en), args);

    // ---- translate existing UI ------------------------------------------------------------

    /// <summary>Translate every known text property under <paramref name="root"/> (skipping the given subtrees).</summary>
    public static void Apply(DependencyObject root, params DependencyObject[] skip)
    {
        if (skip.Contains(root)) return;
        Translate(root);
        foreach (var child in Children(root))
            Apply(child, skip);
    }

    public static void ApplyFlyout(FlyoutBase f)
    {
        switch (f)
        {
            case MenuFlyout mf: foreach (var i in mf.Items) Translate(i); break;
            case Flyout { Content: DependencyObject d }: Apply(d); break;
        }
    }

    public static void TranslateComboItems(ComboBox cb)
    {
        foreach (var i in cb.Items.OfType<DependencyObject>()) Translate(i);
    }

    static IEnumerable<DependencyObject> Children(DependencyObject o)
    {
        // Logical children (available before the page is loaded) ...
        if (o is Panel p) foreach (var c in p.Children) yield return c;
        if (o is Border { Child: { } bc }) yield return bc;
        if (o is ContentControl { Content: DependencyObject cd }) yield return cd;
        if (o is ScrollViewer { Content: DependencyObject sd }) yield return sd;
        // ... plus the visual tree (templated parts).
        int n = 0;
        try { n = VisualTreeHelper.GetChildrenCount(o); } catch { }
        for (int i = 0; i < n; i++) yield return VisualTreeHelper.GetChild(o, i);
    }

    /// <summary>Show <c>T(source)</c>. If the element still shows what we wrote last time, the stored English source is
    /// used (so switching languages always starts from English). Anything else was set by code since then and
    /// becomes the new source.</summary>
    static void Set(DependencyObject owner, DependencyProperty slot, string? current, Action<string> assign)
    {
        if (string.IsNullOrEmpty(current)) return;
        var source = current;
        if (owner.GetValue(slot) is string saved)
        {
            var parts = saved.Split(Separator);
            if (parts.Length == 2 && parts[1] == current) source = parts[0];
        }
        var translated = T(source);
        owner.SetValue(slot, source + Separator + translated);
        if (translated != current) assign(translated);
    }

    static void SetObj(DependencyObject owner, DependencyProperty slot, object? current, Action<string> assign)
    {
        if (current is string s) Set(owner, slot, s, assign);
    }

    static void Translate(DependencyObject o)
    {
        switch (o)
        {
            case TextBlock tb: Set(tb, TextState, tb.Text, v => tb.Text = v); break;
            case AutoSuggestBox a: Set(a, TextState, a.PlaceholderText, v => a.PlaceholderText = v); break;
            case ComboBox cb: foreach (var i in cb.Items.OfType<DependencyObject>()) Translate(i); break;
            case SelectorBar sb: foreach (var i in sb.Items.OfType<DependencyObject>()) Translate(i); break;
            case SelectorBarItem sbi: Set(sbi, TextState, sbi.Text, v => sbi.Text = v); break;
            case Expander ex: SetObj(ex, TextState, ex.Header, v => ex.Header = v); break;
            case SettingsExpander se:
                SetObj(se, TextState, se.Header, v => se.Header = v);
                SetObj(se, DescriptionState, se.Description, v => se.Description = v);
                foreach (var item in se.Items.OfType<DependencyObject>()) Translate(item);
                break;
            case SettingsCard sc:
                SetObj(sc, TextState, sc.Header, v => sc.Header = v);
                SetObj(sc, DescriptionState, sc.Description, v => sc.Description = v);
                break;
            case MenuFlyoutSubItem sub:
                Set(sub, TextState, sub.Text, v => sub.Text = v);
                foreach (var i in sub.Items) Translate(i);
                break;
            case MenuFlyoutItem mi: Set(mi, TextState, mi.Text, v => mi.Text = v); break;
            case ContentControl cc when cc.Content is string s:
                Set(cc, TextState, s, v => cc.Content = v);
                break;
        }
        if (ToolTipService.GetToolTip(o) is string tip)
            Set(o, ToolTipState, tip, v => ToolTipService.SetToolTip(o, v));
    }
}
