using System.Text.Json;

namespace YtClient;

public sealed class AppSettings
{
    public bool FirstRunDone { get; set; }
    public bool SignedIn { get; set; }
    public string AccountName { get; set; } = "";
    public string AccountHandle { get; set; } = "";
    public string AccountAvatarUrl { get; set; } = "";
    public List<string> SubscribedChannels { get; set; } = new();
    public string Language { get; set; } = "en";
    public string Country { get; set; } = ""; // "" = None (let YouTube decide)
    public int Volume { get; set; } = 80;
    public int MaxHeight { get; set; } = 1080;
    public int SeekStep { get; set; } = 10; // seconds for the left/right arrow keys (5-15)
    public string Theme { get; set; } = "Default"; // Default | Light | Dark
    public bool Hwdec { get; set; } = true;
    public bool SbEnabled { get; set; } = true;
    public List<string> SbCategories { get; set; } =
        new() { "sponsor", "selfpromo", "interaction", "intro", "outro", "preview" };
    public string OwnChannelId { get; set; } = ""; // filled in after sign-in (Create post / own Posts tab)
    public List<string> LastTopics { get; set; } = new(); // topics of the last watched video, seeds the signed-out Home
    public string NotifBadge { get; set; } = "number"; // number | dot | off
    public bool NotifToast { get; set; } = true;
    public int NotifPollMinutes { get; set; } = 5;
    public int NotifUnread { get; set; }
    public string NotifLastSeen { get; set; } = ""; // signature of the newest notification already accounted for

    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FluentTube");
    static string FilePath => Path.Combine(Dir, "settings.json");
    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* keep defaults */ }
    }

    /// <summary>Back to the first-run state. The caller signs out first.</summary>
    public static void ResetToDefaults()
    {
        Current = new AppSettings();
        Save();
    }

    public static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current)); } catch { }
    }
}
