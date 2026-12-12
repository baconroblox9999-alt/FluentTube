using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace YtClient;

/// <summary>Home feed, and also the search results page when navigated to with a query string.</summary>
public sealed partial class HomePage : Page
{
    // Everyday topics, written in each language. Searching a topic word in a country's own language returns what
    // people there watch; a keyword like "most viewed videos" only returns videos ABOUT that phrase.
    static readonly Dictionary<string, string[]> Topics = new()
    {
        ["en"] = new[] { "music", "news", "gaming", "comedy", "cooking", "sports" },
        ["vi"] = new[] { "nh\u1ea1c", "tin t\u1ee9c", "game", "h\u00e0i", "n\u1ea5u \u0103n", "b\u00f3ng \u0111\u00e1" },
        ["es"] = new[] { "m\u00fasica", "noticias", "videojuegos", "comedia", "cocina", "f\u00fatbol" },
        ["fr"] = new[] { "musique", "actualit\u00e9s", "jeux vid\u00e9o", "humour", "cuisine", "football" },
        ["de"] = new[] { "Musik", "Nachrichten", "Gaming", "Comedy", "Kochen", "Fu\u00dfball" },
        ["pt"] = new[] { "m\u00fasica", "not\u00edcias", "games", "humor", "culin\u00e1ria", "futebol" },
        ["ru"] = new[] { "\u043c\u0443\u0437\u044b\u043a\u0430", "\u043d\u043e\u0432\u043e\u0441\u0442\u0438", "\u0438\u0433\u0440\u044b", "\u044e\u043c\u043e\u0440", "\u0440\u0435\u0446\u0435\u043f\u0442\u044b", "\u0444\u0443\u0442\u0431\u043e\u043b" },
        ["ja"] = new[] { "\u97f3\u697d", "\u30cb\u30e5\u30fc\u30b9", "\u30b2\u30fc\u30e0\u5b9f\u6cc1", "\u304a\u7b11\u3044", "\u6599\u7406", "\u30b9\u30dd\u30fc\u30c4" },
        ["ko"] = new[] { "\uc74c\uc545", "\ub274\uc2a4", "\uac8c\uc784", "\ucf54\ubbf8\ub514", "\uc694\ub9ac", "\uc2a4\ud3ec\uce20" },
        ["zh"] = new[] { "\u97f3\u4e50", "\u65b0\u95fb", "\u6e38\u620f", "\u641e\u7b11", "\u7f8e\u98df", "\u4f53\u80b2" },
        ["id"] = new[] { "musik", "berita", "gaming", "komedi", "masak", "bola" },
        ["th"] = new[] { "\u0e40\u0e1e\u0e25\u0e07", "\u0e02\u0e48\u0e32\u0e27", "\u0e40\u0e01\u0e21", "\u0e15\u0e25\u0e01", "\u0e17\u0e33\u0e2d\u0e32\u0e2b\u0e32\u0e23", "\u0e01\u0e35\u0e2c\u0e32" },
    };

    // Language of the topic words for each Location. Without a Location the app language is used.
    static readonly Dictionary<string, string> CountryLanguage = new()
    {
        ["VN"] = "vi", ["US"] = "en", ["GB"] = "en", ["AU"] = "en", ["CA"] = "en", ["SG"] = "en", ["PH"] = "en", ["IN"] = "en",
        ["JP"] = "ja", ["KR"] = "ko", ["DE"] = "de", ["FR"] = "fr", ["ES"] = "es", ["MX"] = "es", ["PT"] = "pt", ["BR"] = "pt",
        ["ID"] = "id", ["TH"] = "th", ["RU"] = "ru", ["TW"] = "zh", ["HK"] = "zh",
    };

    sealed class TopicFeed
    {
        public ulong Handle;
        public bool Done;
    }

    readonly List<TopicFeed> _topicFeeds = new();
    readonly HashSet<string> _seen = new();

    public HomePage() => InitializeComponent();

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        if (MainWindow.Instance?.OnboardingActive == true) return; // setup is up: load nothing behind it
        Feed.ItemClicked += Nav.Open;
        if (e.Parameter is string q && q.Length > 0)
            await Feed.LoadAsync(() => YtCore.SearchFeedAsync(q, false)); // videos, channels, playlists
        else
            await Feed.LoadAsync(LoadHomeAsync);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        foreach (var topic in _topicFeeds) YtCore.FeedClose(topic.Handle);
    }

    // Signed in: YouTube's own home feed for this account (yt-dlp ":ytrec" with the saved cookies).
    // Anything that goes wrong falls back to the signed-out feed, so the page is never empty because of it.
    async Task<FeedResult> LoadHomeAsync()
    {
        if (Account.IsSignedIn)
        {
            try
            {
                var personal = await YtCore.YtdlpFeedAsync(":ytrec", "videos", Account.CookiesArg);
                if (personal.Items.Count > 0)
                {
                    Feed.Filter = null; // the account's own recommendations are shown as they are
                    Feed.MoreProvider = null;
                    return personal;
                }
                Log.Write("Home: ':ytrec' returned no videos, using the topic feed");
            }
            catch (Exception ex) { Log.Write("Home recommendations: " + ex.Message); }
        }
        return await LoadRegionFeedAsync();
    }

    // Signed out: only videos found with the Location's own language, topic by topic, mixed round-robin.
    // Titles in Indic scripts are hidden unless the Location is India.
    async Task<FeedResult> LoadRegionFeedAsync()
    {
        var country = AppSettings.Current.Country;
        var language = CountryLanguage.TryGetValue(country, out var countryLanguage) ? countryLanguage : Loc.Code;
        Feed.Filter = country == "IN" ? null : item => !HasIndicScript(item.Title) && !HasIndicScript(item.Subtitle);
        Feed.MoreProvider = LoadMoreRegionAsync;

        var words = Topics.TryGetValue(language, out var list) ? list : Topics["en"];
        // Signed-out: lead with the topics of the last watched video (recorded on the
        // watch page; signed-in accounts get YouTube's own personalized home above),
        // then fill up with the region's everyday topics.
        // Guest-only seed. Signed-in accounts must never get the last-watch topics:
        // when :ytrec fails this fallback runs for them too, and prepending the topics
        // made the account home show only the watched topic.
        var last = Account.IsSignedIn ? new List<string>()
            : AppSettings.Current.LastTopics.Where(t => t.Length > 1).Take(3).ToList();
        if (last.Count > 0)
        {
            words = last.Concat(words).Distinct().Take(6).ToArray();
            Log.Write($"Home: leading with last-watch topics [{string.Join(", ", last)}]");
        }
        Log.Write($"Home: searching {words.Length} topics (lang={language})");
        var results = await Task.WhenAll(words.Select(TrySearchAsync));
        Log.Write($"Home: topic searches done ok={results.Count(r => r != null)}");
        var pages = new List<List<FeedItem>>();
        foreach (var result in results)
        {
            if (result == null) continue;
            _topicFeeds.Add(new TopicFeed { Handle = result.Handle, Done = result.Done });
            pages.Add(result.Items);
        }
        return new FeedResult(0, MixRoundRobin(pages), _topicFeeds.All(t => t.Done));
    }

    async Task<FeedResult> LoadMoreRegionAsync()
    {
        var open = _topicFeeds.Where(t => !t.Done).ToList();
        var pages = await Task.WhenAll(open.Select(async topic =>
        {
            try
            {
                var next = await YtCore.FeedMoreAsync(topic.Handle);
                topic.Done = next.Done;
                return next.Items;
            }
            catch (Exception ex)
            {
                Log.Write("Home topic page: " + ex.Message);
                topic.Done = true;
                return new List<FeedItem>();
            }
        }));
        return new FeedResult(0, MixRoundRobin(pages.ToList()), _topicFeeds.All(t => t.Done));
    }

    static async Task<FeedResult?> TrySearchAsync(string topic)
    {
        try { return await YtCore.SearchFeedAsync(topic, true); }
        catch (Exception ex)
        {
            Log.Write("Home topic '" + topic + "': " + ex.Message);
            return null;
        }
    }

    // First video of every topic, then the second of every topic, and so on. Duplicates are dropped.
    List<FeedItem> MixRoundRobin(List<List<FeedItem>> pages)
    {
        var mixed = new List<FeedItem>();
        for (int i = 0; pages.Any(p => i < p.Count); i++)
            foreach (var page in pages)
                if (i < page.Count && _seen.Add(page[i].Id)) mixed.Add(page[i]);
        return mixed;
    }

    // Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Tamil, Telugu, Kannada, Malayalam and Sinhala.
    static bool HasIndicScript(string text)
    {
        foreach (var c in text)
            if (c >= '\u0900' && c <= '\u0DFF') return true;
        return false;
    }
}
