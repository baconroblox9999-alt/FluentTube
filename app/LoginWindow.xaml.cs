using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics;

namespace YtClient;

/// <summary>Hosts the Google sign-in page. When YouTube loads with login cookies, they are saved as cookies.txt.</summary>
public sealed partial class LoginWindow : Window
{
    const string SignInUrl = "https://accounts.google.com/ServiceLogin?service=youtube&uilel=3&passive=true&continue="
        + "https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26app%3Ddesktop%26next%3Dhttps%253A%252F%252Fwww.youtube.com%252F";

    readonly TaskCompletionSource<bool> _done = new();
    bool _finishing;

    public LoginWindow()
    {
        InitializeComponent();
        Title = Loc.T("Sign in with your Google Account");
        AppWindow.Resize(new SizeInt32(520, 760));
        Closed += (_, _) => _done.TrySetResult(Account.IsSignedIn);
    }

    public async Task<bool> RunAsync()
    {
        Activate();
        try
        {
            // Keep the browser profile inside our own data folder (works for portable installs too).
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(AppSettings.Dir, "WebView2"));
            await Browser.EnsureCoreWebView2Async();
            Browser.CoreWebView2.NavigationCompleted += async (_, _) => await TryFinishAsync();
            Browser.Source = new Uri(SignInUrl);
        }
        catch (Exception ex)
        {
            Log.Write("Login window: " + ex);
            StatusText.Text = ex.Message;
        }
        return await _done.Task;
    }

    // cookies.txt can briefly be locked (a yt-dlp child reading it, an AV scan): the old
    // code failed the whole sign-in on the first IOException (seen in crash.log). Retry a
    // few times before giving up; finishing resets _finishing so a later navigation retries.
    static async Task WriteCookiesAsync(string path, string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { await File.WriteAllTextAsync(path, text); return; }
            catch (IOException) when (attempt < 5) { await Task.Delay(400); }
        }
    }

    async Task TryFinishAsync()
    {
        if (_finishing) return;
        try
        {
            var core = Browser.CoreWebView2;
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) || !uri.Host.EndsWith("youtube.com")) return;

            var all = new List<CoreWebView2Cookie>();
            foreach (var url in new[] { "https://www.youtube.com", "https://accounts.google.com", "https://www.google.com" })
                all.AddRange(await core.CookieManager.GetCookiesAsync(url));

            var text = CookieFile.FromWebView(all);
            if (!CookieFile.HasLoginCookies(text)) return; // YouTube is open but nobody is signed in yet

            _finishing = true;
            Directory.CreateDirectory(AppSettings.Dir);
            await WriteCookiesAsync(Account.CookiesPath, text);
            var (name, handle, avatar) = await ReadAccountAsync(core);
            Account.SetSignedIn(name, handle, avatar);
            Close();
        }
        catch (Exception ex)
        {
            _finishing = false;
            Log.Write("Login finish: " + ex);
            StatusText.Text = ex.Message;
        }
    }

    // Asks YouTube itself who is signed in, from inside the page so the session cookies are used.
    static async Task<(string Name, string Handle, string Avatar)> ReadAccountAsync(CoreWebView2 core)
    {
        try
        {
            const string script = "fetch('/getAccountSwitcherEndpoint',{credentials:'include'}).then(r=>r.text())";
            var args = JsonSerializer.Serialize(new { expression = script, awaitPromise = true, returnByValue = true });
            var reply = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            using var envelope = JsonDocument.Parse(reply);
            var body = envelope.RootElement.GetProperty("result").GetProperty("value").GetString() ?? "";
            using var data = JsonDocument.Parse(body[body.IndexOf('{')..]);

            var candidates = new List<JsonElement>();
            CollectAccountItems(data.RootElement, candidates);
            var chosen = candidates.FirstOrDefault(c => c.TryGetProperty("isSelected", out var sel) && sel.ValueKind == JsonValueKind.True);
            if (chosen.ValueKind != JsonValueKind.Object && candidates.Count > 0) chosen = candidates[0];
            if (chosen.ValueKind == JsonValueKind.Object)
                return (TextOf(chosen, "accountName"), TextOf(chosen, "channelHandle"), LastThumbnail(chosen, "accountPhoto"));
        }
        catch (Exception ex) { Log.Write("Read account: " + ex.Message); }
        return (Loc.T("Signed in"), "", "");
    }

    static void CollectAccountItems(JsonElement e, List<JsonElement> found)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            if (e.TryGetProperty("accountName", out _)) found.Add(e);
            foreach (var p in e.EnumerateObject()) CollectAccountItems(p.Value, found);
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var i in e.EnumerateArray()) CollectAccountItems(i, found);
        }
    }

    static string TextOf(JsonElement item, string prop)
    {
        if (!item.TryGetProperty(prop, out var p)) return "";
        if (p.ValueKind == JsonValueKind.String) return p.GetString() ?? "";
        if (p.TryGetProperty("simpleText", out var st)) return st.GetString() ?? "";
        if (p.TryGetProperty("runs", out var runs) && runs.GetArrayLength() > 0 && runs[0].TryGetProperty("text", out var t))
            return t.GetString() ?? "";
        return "";
    }

    static string LastThumbnail(JsonElement item, string prop)
    {
        if (!item.TryGetProperty(prop, out var p) || !p.TryGetProperty("thumbnails", out var list)
            || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0) return "";
        var last = list[list.GetArrayLength() - 1];
        return last.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
    }
}
