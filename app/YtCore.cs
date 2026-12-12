using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace YtClient;

/// <summary>One card in a grid: a video, a channel or a playlist.</summary>
public sealed class FeedItem
{
    public string Kind { get; set; } = "video"; // video | channel | playlist
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Meta { get; set; } = "";
    public string ThumbUrl { get; set; } = "";

    /// <summary>Set by grids that should not repeat channel, views and date (a channel's own page).</summary>
    public bool HideMeta { get; set; }
    public Visibility SubtitleVis => HideMeta || Subtitle.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Visibility MetaVis => HideMeta || Meta.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    BitmapImage? _img;
    public BitmapImage? Image =>
        _img ??= Uri.TryCreate(ThumbUrl, UriKind.Absolute, out var u) ? new BitmapImage(u) : null;
    public Visibility VideoVis => Kind == "channel" ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ChannelVis => Kind == "channel" ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class CommentItem
{
    public string Author { get; set; } = "";
    public string Text { get; set; } = "";
    public string Meta { get; set; } = "";
    public string AvatarUrl { get; set; } = "";
    BitmapImage? _img;
    public BitmapImage? Avatar =>
        _img ??= Uri.TryCreate(AvatarUrl, UriKind.Absolute, out var u) ? new BitmapImage(u) : null;
}

public sealed record FeedResult(ulong Handle, List<FeedItem> Items, bool Done);
public sealed record ChannelData(string Id, string Name, string Meta, string AvatarUrl, string Description, FeedResult Feed, string BannerUrl = "");
public sealed record VideoInfo(string Title, string Description, string ChannelName, string ChannelId, string Stats,
    FeedResult Related, ulong CommentsHandle, List<CommentItem> FirstComments, ulong Likes, List<string> Tags);
public sealed record PostItem(string PostId, string Author, string AvatarUrl, string Time, string Text,
    string ImageUrl, string VideoId, ulong LikeCount, bool Liked, string CommentParams, ulong CommentCount,
    List<(string Text, ulong Pct)> Poll, string PollTotal);
public sealed record NotifItem(string Id, string Text, string Time, string Channel, string AvatarUrl,
    string ThumbUrl, string VideoId, string ChannelId);
public sealed record PlayerInfo(string? VideoUrl, string? AudioUrl, string? MuxedUrl,
    string Title, string Description, string Channel, int Height);
public sealed record Segment(double Start, double End, string Category);

/// <summary>P/Invoke wrapper around ytcore.dll (Rust). Every call returns {ok,data|error} JSON.</summary>
public static class YtCore
{
    const string Dll = "ytcore.dll";
    [DllImport(Dll)] static extern void yt_free(IntPtr p);
    [DllImport(Dll)] static extern IntPtr yt_init([MarshalAs(UnmanagedType.LPUTF8Str)] string dir);
    [DllImport(Dll)] static extern IntPtr yt_search_suggestion([MarshalAs(UnmanagedType.LPUTF8Str)] string q);
    [DllImport(Dll)] static extern IntPtr yt_player([MarshalAs(UnmanagedType.LPUTF8Str)] string id, uint maxHeight);
    [DllImport(Dll)] static extern IntPtr yt_sponsorblock([MarshalAs(UnmanagedType.LPUTF8Str)] string id,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? categoriesJson);
    [DllImport(Dll)] static extern IntPtr yt_set_locale([MarshalAs(UnmanagedType.LPUTF8Str)] string lang,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string country);
    [DllImport(Dll)] static extern IntPtr yt_feed_ytdlp([MarshalAs(UnmanagedType.LPUTF8Str)] string url,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string kind, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_account_action([MarshalAs(UnmanagedType.LPUTF8Str)] string action,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string target, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_ryd_votes([MarshalAs(UnmanagedType.LPUTF8Str)] string videoId);
    [DllImport(Dll)] static extern IntPtr yt_video_info_ytdlp([MarshalAs(UnmanagedType.LPUTF8Str)] string id,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_channel_followers([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Dll)] static extern IntPtr yt_feed_search([MarshalAs(UnmanagedType.LPUTF8Str)] string q, int videosOnly);
    [DllImport(Dll)] static extern IntPtr yt_feed_more(ulong handle);
    [DllImport(Dll)] static extern IntPtr yt_feed_close(ulong handle);
    [DllImport(Dll)] static extern IntPtr yt_video_info([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Dll)] static extern IntPtr yt_channel([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Dll)] static extern IntPtr yt_channel_playlists([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Dll)] static extern IntPtr yt_channel_about([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Dll)] static extern IntPtr yt_channel_posts([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_channel_posts_more([MarshalAs(UnmanagedType.LPUTF8Str)] string cont, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_notifications([MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_account_channel([MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_create_post_text([MarshalAs(UnmanagedType.LPUTF8Str)] string text, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);
    [DllImport(Dll)] static extern IntPtr yt_post_comment([MarshalAs(UnmanagedType.LPUTF8Str)] string postId, [MarshalAs(UnmanagedType.LPUTF8Str)] string parms, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookies);

    // Every gated call waits for this before touching the DLL, so the first feed still uses
    // the configured storage dir / language / country even though the window is shown first.
    // It is completed (in a finally) by InitCoreAsync -- also on failure or timeout -- so
    // callers can never wait forever.
    static readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    static async Task<JsonElement> CallRaw(Func<IntPtr> f)
    {
        // ConfigureAwait(false) everywhere in this wrapper: a P/Invoke into a Rust DLL has no
        // affinity to the WinUI thread, and capturing its SynchronizationContext is what
        // deadlocked startup when OnLaunched blocked on GetAwaiter().GetResult().
        return await Task.Run(() =>
        {
            var p = f();
            if (p == IntPtr.Zero) throw new InvalidOperationException("ytcore returned a null result");
            try
            {
                using var doc = JsonDocument.Parse(Marshal.PtrToStringUTF8(p) ?? "{}");
                var r = doc.RootElement;
                if (!r.GetProperty("ok").GetBoolean())
                    throw new InvalidOperationException(r.GetProperty("error").GetString());
                return r.GetProperty("data").Clone();
            }
            finally { yt_free(p); }
        }).ConfigureAwait(false);
    }

    static async Task<JsonElement> Call(Func<IntPtr> f)
    {
        // Last-resort bound: if init somehow never opened the gate, proceed anyway after 30s
        // instead of hanging a feed forever.
        await Task.WhenAny(Ready.Task, Task.Delay(TimeSpan.FromSeconds(30))).ConfigureAwait(false);
        return await CallRaw(f).ConfigureAwait(false);
    }

    /// <summary>yt_init plus the configured locale, with a timeout. Never throws.</summary>
    public static async Task InitCoreAsync()
    {
        try
        {
            var work = InitAndLocaleAsync();
            if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(20))).ConfigureAwait(false) == work)
            {
                await work.ConfigureAwait(false); // surface a fault here, it is caught below
                Log.Write("ytcore init ok");
            }
            else Log.Write("ytcore init timed out after 20s; opening the gate anyway");
        }
        catch (Exception ex) { Log.Write("ytcore init: " + ex.Message); }
        finally { Ready.TrySetResult(); }
    }

    static async Task InitAndLocaleAsync()
    {
        await CallRaw(() => yt_init(AppSettings.Dir)).ConfigureAwait(false);
        await SetLocaleAsync(AppSettings.Current.Language, AppSettings.Current.Country).ConfigureAwait(false);
    }

    public static Task InitAsync() => CallRaw(() => yt_init(AppSettings.Dir));

    /// <summary>YouTube content language and country. Empty country = None (let YouTube decide).</summary>
    public static async Task SetLocaleAsync(string lang, string country)
    {
        var d = await CallRaw(() => yt_set_locale(lang == "zh" ? "zh-CN" : lang, country)).ConfigureAwait(false);
        if (!Bool(d, "lang") || (country.Length > 0 && !Bool(d, "country")))
            Log.Write($"Locale not fully understood by the core (lang '{lang}' ok={Bool(d, "lang")}, country '{country}' ok={Bool(d, "country")})");
    }

    // ---- account: yt-dlp feeds, subscribe / like, Return YouTube Dislike ---------------------
    public static async Task<FeedResult> YtdlpFeedAsync(string url, string kind, string cookiesPath) =>
        ParseFeed(await Call(() => yt_feed_ytdlp(url, kind, cookiesPath)).ConfigureAwait(false));

    /// <summary>subscribe | unsubscribe | like | dislike | removelike. Throws with YouTube's message on failure.</summary>
    public static Task AccountActionAsync(string action, string targetId) =>
        Call(() => yt_account_action(action, targetId, Account.CookiesArg));

    public static async Task<(ulong Likes, ulong Dislikes)> RydAsync(string videoId)
    {
        var d = await Call(() => yt_ryd_votes(videoId)).ConfigureAwait(false);
        return (U64(d, "likes"), U64(d, "dislikes"));
    }

    // ---- feeds --------------------------------------------------------------------------
    public static async Task<FeedResult> SearchFeedAsync(string q, bool videosOnly) =>
        ParseFeed(await Call(() => yt_feed_search(q, videosOnly ? 1 : 0)).ConfigureAwait(false));

    public static async Task<FeedResult> FeedMoreAsync(ulong handle)
    {
        var d = await Call(() => yt_feed_more(handle)).ConfigureAwait(false);
        return new FeedResult(handle, ParseItems(Get(d, "items")), Bool(d, "done"));
    }

    public static void FeedClose(ulong handle) { if (handle != 0) _ = Task.Run(() => yt_free(yt_feed_close(handle))); }

    static FeedResult ParseFeed(JsonElement d) =>
        new(U64(d, "handle"), ParseItems(Get(d, "items")), Bool(d, "done"));

    // ---- search suggestions ------------------------------------------------------------
    public static async Task<List<string>> SuggestAsync(string q)
    {
        var d = await Call(() => yt_search_suggestion(q)).ConfigureAwait(false);
        return d.ValueKind == JsonValueKind.Array
            ? d.EnumerateArray().Select(e => e.GetString() ?? "").Where(s => s.Length > 0).ToList()
            : new();
    }

    // ---- video page ----------------------------------------------------------------------
    public static async Task<VideoInfo> VideoInfoAsync(string id)
    {
        JsonElement d;
        try { d = await Call(() => yt_video_info(id)).ConfigureAwait(false); }
        catch (Exception ex)
        {
            Log.Write("Video details failed, using yt-dlp: " + ex.Message);
            d = await Call(() => yt_video_info_ytdlp(id, Account.CookiesArg)).ConfigureAwait(false);
        }
        var ch = Get(d, "channel");
        var stats = new List<string>();
        if (U64(d, "view_count") is > 0 and var v) stats.Add(Views(v));
        if (U64(d, "like_count") is > 0 and var l) stats.Add(Loc.F("{0} likes", Short(l)));
        if (Str(d, "publish_date_txt") is { Length: > 0 } date) stats.Add(date);
        var related = new FeedResult(U64(d, "recommended_handle"), ParseItems(Get(d, "recommended_items")), Bool(d, "recommended_done"));
        return new VideoInfo(Str(d, "name"), Str(d, "description"), Str(ch, "name"), Str(ch, "id"),
            string.Join(" \u00B7 ", stats), related, U64(d, "comments_handle"), ParseComments(Get(d, "comments_items")), U64(d, "like_count"), ParseTags(Get(d, "tags")));
    }

    public static async Task<(List<CommentItem> Items, bool Done)> CommentsMoreAsync(ulong handle)
    {
        var d = await Call(() => yt_feed_more(handle)).ConfigureAwait(false);
        return (ParseComments(Get(d, "items")), Bool(d, "done"));
    }

    // ---- channel page ----------------------------------------------------------------------
    public static async Task<ChannelData> ChannelAsync(string id)
    {
        var d = await Call(() => yt_channel(id)).ConfigureAwait(false);
        var m = Get(d, "meta");
        var meta = new List<string>();
        ulong subscribers = U64(m, "subscriber_count");
        if (subscribers == 0)
        {
            try { subscribers = U64(await Call(() => yt_channel_followers(id)).ConfigureAwait(false), "followers"); }
            catch (Exception ex) { Log.Write("Channel followers: " + ex.Message); }
        }
        if (subscribers > 0) meta.Add(Loc.F("{0} subscribers", Short(subscribers)));
        if (U64(m, "video_count") is > 0 and var v) meta.Add(Loc.F("{0} videos", Short(v)));
        return new ChannelData(id, Str(m, "name"), string.Join(" \u00B7 ", meta), Thumb(m, "avatar"),
            Str(m, "description"), ParseFeed(Get(d, "feed")), Thumb(m, "banner"));
    }

    public static async Task<FeedResult> ChannelPlaylistsAsync(string id) =>
        ParseFeed(await Call(() => yt_channel_playlists(id)).ConfigureAwait(false));

    public static async Task<string> ChannelAboutAsync(string id)
    {
        var d = await Call(() => yt_channel_about(id)).ConfigureAwait(false);
        var text = Str(d, "description");
        if (U64(d, "view_count") is > 0 and var v) text += (text.Length > 0 ? "\n\n" : "") + Views(v);
        return text;
    }

    // ---- community posts, notifications, own channel ---------------------------------------

    public static async Task<(List<PostItem> Items, string? Continuation)> ChannelPostsAsync(string id)
    {
        var d = await Call(() => yt_channel_posts(id, Account.CookiesArg)).ConfigureAwait(false);
        return ParsePosts(d);
    }

    public static async Task<(List<PostItem> Items, string? Continuation)> ChannelPostsMoreAsync(string cont)
    {
        var d = await Call(() => yt_channel_posts_more(cont, Account.CookiesArg)).ConfigureAwait(false);
        return ParsePosts(d);
    }

    static (List<PostItem>, string?) ParsePosts(JsonElement d)
    {
        var list = new List<PostItem>();
        var arr = Get(d, "items");
        if (arr.ValueKind == JsonValueKind.Array)
            foreach (var p in arr.EnumerateArray())
            {
                var poll = new List<(string, ulong)>();
                var pc = Get(p, "poll_choices");
                if (pc.ValueKind == JsonValueKind.Array)
                    foreach (var c in pc.EnumerateArray()) poll.Add((Str(c, "text"), U64(c, "pct")));
                list.Add(new PostItem(Str(p, "post_id"), Str(p, "author"), Str(p, "avatar"), Str(p, "time"),
                    Str(p, "text"), Str(p, "image"), Str(p, "video_id"), U64(p, "like_count"), Bool(p, "liked"),
                    Str(p, "comment_params"), U64(p, "comment_count"), poll, Str(p, "poll_total")));
            }
        var cont = Get(d, "continuation") is { ValueKind: JsonValueKind.String } cs ? cs.GetString() : null;
        return (list, cont);
    }

    public static async Task<List<NotifItem>> NotificationsAsync()
    {
        var d = await Call(() => yt_notifications(Account.CookiesArg)).ConfigureAwait(false);
        var list = new List<NotifItem>();
        var arr = Get(d, "items");
        if (arr.ValueKind == JsonValueKind.Array)
            foreach (var n in arr.EnumerateArray())
                list.Add(new NotifItem(Str(n, "id"), Str(n, "text"), Str(n, "time"), Str(n, "channel"),
                    Str(n, "avatar"), Str(n, "thumb"), Str(n, "video_id"), Str(n, "channel_id")));
        return list;
    }

    /// <summary>The signed-in account's channel id (cached in settings). Empty when none or on failure.</summary>
    public static async Task<string> AccountChannelAsync()
    {
        if (AppSettings.Current.OwnChannelId.Length > 0) return AppSettings.Current.OwnChannelId;
        if (!Account.IsSignedIn) return "";
        try
        {
            var d = await Call(() => yt_account_channel(Account.CookiesArg)).ConfigureAwait(false);
            var id = Str(d, "channel_id");
            if (id.Length > 0) { AppSettings.Current.OwnChannelId = id; AppSettings.Save(); }
            return id;
        }
        catch (Exception ex) { Log.Write("Account channel: " + ex.Message); return ""; }
    }

    public static async Task CreatePostTextAsync(string text) =>
        await Call(() => yt_create_post_text(text, Account.CookiesArg)).ConfigureAwait(false);

    public static async Task PostCommentAsync(string postId, string parms, string text) =>
        await Call(() => yt_post_comment(postId, parms, text, Account.CookiesArg)).ConfigureAwait(false);

    // ---- player stream URLs (Rust path, kept for later) --------------------------------------
    public static async Task<PlayerInfo> PlayerAsync(string id, uint maxHeight)
    {
        var d = await Call(() => yt_player(id, maxHeight)).ConfigureAwait(false);
        string? Url(string k) => d.TryGetProperty(k, out var s) && s.ValueKind == JsonValueKind.Object
            && s.TryGetProperty("url", out var u) ? u.GetString() : null;
        int h = d.TryGetProperty("video", out var v) && v.ValueKind == JsonValueKind.Object
            && v.TryGetProperty("height", out var hh) && hh.TryGetInt32(out var hi) ? hi : 0;
        var det = Get(d, "details");
        return new PlayerInfo(Url("video"), Url("audio"), Url("muxed"), Str(det, "name"), Str(det, "description"),
            Str(det, "channel_name"), h);
    }

    public static async Task<List<Segment>> SegmentsAsync(string id, IEnumerable<string> categories)
    {
        var d = await Call(() => yt_sponsorblock(id, JsonSerializer.Serialize(categories))).ConfigureAwait(false);
        var list = new List<Segment>();
        if (d.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in d.EnumerateArray())
        {
            if (e.TryGetProperty("actionType", out var at) && at.GetString() is { } a && a != "skip") continue;
            if (!e.TryGetProperty("segment", out var seg) || seg.GetArrayLength() < 2) continue;
            list.Add(new Segment(seg[0].GetDouble(), seg[1].GetDouble(),
                e.TryGetProperty("category", out var c) ? c.GetString() ?? "segment" : "segment"));
        }
        return list;
    }

    // ---- JSON helpers (defensive: field names come from rustypipe's serde output) ----------
    static JsonElement Get(JsonElement e, string k) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;

    static string Str(JsonElement e, string k) => Get(e, k) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";

    static ulong U64(JsonElement e, string k) => Get(e, k) is { ValueKind: JsonValueKind.Number } v && v.TryGetUInt64(out var n) ? n : 0;

    static bool Bool(JsonElement e, string k) => Get(e, k).ValueKind == JsonValueKind.True;

    static string Thumb(JsonElement e, string key)
    {
        var t = Get(e, key);
        if (t.ValueKind != JsonValueKind.Array) return "";
        string best = ""; long bestW = -1;
        foreach (var x in t.EnumerateArray())
        {
            long w = Get(x, "width").ValueKind == JsonValueKind.Number ? Get(x, "width").GetInt64() : 0;
            var url = Str(x, "url");
            if (url.Length > 0 && (best.Length == 0 || (w <= 640 && w > bestW))) { best = url; bestW = w; }
        }
        return best.StartsWith("//") ? "https:" + best : best;
    }

    static List<FeedItem> ParseItems(JsonElement arr)
    {
        var list = new List<FeedItem>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in arr.EnumerateArray())
        {
            string kind = "video";
            var v = el;
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("Video", out var a)) v = a;
                else if (el.TryGetProperty("Channel", out var b)) { kind = "channel"; v = b; }
                else if (el.TryGetProperty("Playlist", out var c)) { kind = "playlist"; v = c; }
            }
            var id = Str(v, "id");
            if (id.Length == 0) continue;
            var item = new FeedItem { Kind = kind, Id = id, Title = Str(v, "name") };
            var chName = Str(Get(v, "channel"), "name");
            switch (kind)
            {
                case "channel":
                    item.ThumbUrl = Thumb(v, "avatar");
                    item.Subtitle = U64(v, "subscriber_count") is > 0 and var s ? Loc.F("{0} subscribers", Short(s)) : "";
                    item.Meta = U64(v, "video_count") is > 0 and var n ? Loc.F("{0} videos", Short(n)) : "";
                    break;
                case "playlist":
                    item.ThumbUrl = Thumb(v, "thumbnail");
                    item.Subtitle = chName.Length > 0 ? chName : Loc.T("Playlist");
                    item.Meta = U64(v, "video_count") is > 0 and var pc ? Loc.F("{0} videos", pc) : "";
                    break;
                default:
                    item.ThumbUrl = Thumb(v, "thumbnail");
                    item.Subtitle = chName;
                    var meta = new List<string>();
                    if (U64(v, "view_count") is > 0 and var vc) meta.Add(Views(vc));
                    if (Str(v, "publish_date_txt") is { Length: > 0 } pd) meta.Add(pd);
                    item.Meta = string.Join(" \u00B7 ", meta);
                    break;
            }
            list.Add(item);
        }
        return list;
    }

    static List<string> ParseTags(JsonElement arr)
    {
        var list = new List<string>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var t in arr.EnumerateArray())
            if (t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } s) list.Add(s);
        return list;
    }

    public static string ShortCount(ulong n) => Short(n);

    static List<CommentItem> ParseComments(JsonElement arr)
    {
        var list = new List<CommentItem>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var c in arr.EnumerateArray())
        {
            var meta = new List<string>();
            if (U64(c, "likes") is > 0 and var l) meta.Add($"\U0001F44D {Short(l)}");
            if (Str(c, "date") is { Length: > 0 } d) meta.Add(d);
            if (U64(c, "replies") is > 0 and var r) meta.Add(Loc.F("{0} replies", r));
            list.Add(new CommentItem
            {
                Author = Str(c, "author"), Text = Str(c, "text"),
                Meta = string.Join(" \u00B7 ", meta), AvatarUrl = Thumb(c, "avatar"),
            });
        }
        return list;
    }

    /// <summary>Compact count the way YouTube writes it: three significant digits, truncated (1,234 becomes 1.23K).
    /// The unit and decimal separator follow the app language.</summary>
    public static string Short(ulong n)
    {
        if (n < 1_000) return n.ToString(CultureInfo.InvariantCulture);
        double value;
        string unit;
        if (n >= 1_000_000_000UL) { value = n / 1e9; unit = "{0}B"; }
        else if (n >= 1_000_000UL) { value = n / 1e6; unit = "{0}M"; }
        else { value = n / 1e3; unit = "{0}K"; }
        value = value >= 100 ? Math.Floor(value) : value >= 10 ? Math.Floor(value * 10) / 10 : Math.Floor(value * 100) / 100;
        return Loc.F(unit, value.ToString("0.##", Loc.Culture));
    }

    static string Views(ulong n) => Loc.F("{0} views", Short(n));
}

/// <summary>Navigation shortcuts shared by all pages.</summary>
public static class Nav
{
    public static void Open(FeedItem item)
    {
        var w = MainWindow.Instance;
        if (w == null) return;
        if (item.Kind == "channel") w.Navigate(typeof(ChannelPage), item.Id);
        else if (item.Kind == "video") w.Navigate(typeof(WatchPage), item);
        else if (item.Kind == "playlist") w.Navigate(typeof(PlaylistPage), item);
    }

    public static void OpenChannel(string id)
    {
        if (id.Length > 0) MainWindow.Instance?.Navigate(typeof(ChannelPage), id);
    }
}
