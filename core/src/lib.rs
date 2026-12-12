//! ytcore: Rust core of the YouTube client.
//!
//! Every function returns JSON text: {"ok":true,"data":...} or {"ok":false,"error":"..."}.
//! The C# side calls the `yt_*` functions through P/Invoke and must release every returned
//! string with `yt_free`.
//!
//! License note: rustypipe is GPL-3.0, so this crate and the app are GPL-3.0-or-later.

use std::{
    collections::HashMap,
    ffi::{c_char, CStr, CString},
    future::Future,
    panic::{catch_unwind, AssertUnwindSafe},
    path::PathBuf,
    sync::{
        atomic::{AtomicU64, Ordering},
        Arc, Mutex, OnceLock, RwLock,
    },
};

use rustypipe::{
    client::{RustyPipe, RustyPipeQuery},
    model::{paginator::Paginator, Comment, PlaylistItem, VideoItem, YouTubeItem},
    param::{Country, Language},
};
use serde::Serialize;
use serde_json::{json, Value};
use tokio::runtime::Runtime;

static RT: OnceLock<Runtime> = OnceLock::new();
static RP: OnceLock<RwLock<Arc<RustyPipe>>> = OnceLock::new();

fn rt() -> &'static Runtime {
    RT.get_or_init(|| {
        tokio::runtime::Builder::new_multi_thread()
            .worker_threads(2)
            .enable_all()
            .build()
            .expect("tokio runtime")
    })
}

fn rp_slot() -> &'static RwLock<Arc<RustyPipe>> {
    RP.get_or_init(|| RwLock::new(Arc::new(RustyPipe::new())))
}

/// The current client. A RwLock<Arc<..>> (not OnceLock) so yt_init can still apply its
/// storage_dir if a query created the default client first: the app now shows its window
/// before init finishes, so that race is normal. Queries already in flight keep the old
/// client; every new query picks up the one yt_init installed.
fn rp() -> Arc<RustyPipe> {
    rp_slot().read().unwrap_or_else(|e| e.into_inner()).clone()
}

// Content language and country (None = let YouTube decide). Set from the app's settings.
static LOCALE: Mutex<(Option<Language>, Option<Country>)> = Mutex::new((None, None));

/// A fresh query object that carries the chosen language and country.
fn yq() -> RustyPipeQuery {
    let (lang, country) = {
        let g = LOCALE.lock().unwrap();
        (g.0.clone(), g.1.clone())
    };
    let mut q = rp().query();
    if let Some(l) = lang {
        q = q.lang(l);
    }
    if let Some(c) = country {
        q = q.country(c);
    }
    q
}

/// Parse a RustyPipe Language/Country code through the crate's own FromStr impls instead of
/// serde: Language serializes lowercase ("vi", "zh-CN", "en-GB", "sr-Latn") and Country
/// uppercase ("VN"), and Language::from_str also strips subtags ("vi-VN" -> Vi, "en-US" -> En).
/// Try the input as-is first (so exact serde names win), then lower/upper case variants.
fn parse_code<T: std::str::FromStr>(code: &str) -> Option<T> {
    [
        code.to_string(),
        code.replace('_', "-"),
        code.to_lowercase(),
        code.to_uppercase(),
    ]
    .into_iter()
    .find_map(|c| c.parse::<T>().ok())
}

fn parse_language(code: &str) -> Option<Language> {
    // Aliases the app / BCP-47 produce but RustyPipe has no variant for.
    let alias = match code.to_lowercase().as_str() {
        "zh" => Some("zh-CN"),
        "he" => Some("iw"), // RustyPipe calls Hebrew Iw
        _ => None,
    };
    alias.and_then(parse_code).or_else(|| parse_code(code))
}

fn parse_country(code: &str) -> Option<Country> {
    parse_code(code)
}

/// Empty string = unset. Returns which of the two codes were understood.
pub fn set_locale(lang: &str, country: &str) -> Result<Value, String> {
    let l = if lang.is_empty() { None } else { parse_language(lang) };
    let c = if country.is_empty() { None } else { parse_country(country) };
    let res = json!({ "lang": l.is_some(), "country": c.is_some() });
    *LOCALE.lock().map_err(|_| "locale lock poisoned".to_string())? = (l, c);
    Ok(res)
}

/// Run a future to completion and turn the (serializable) result into a JSON value.
fn block<T, E, F>(fut: F) -> Result<Value, String>
where
    T: Serialize,
    E: std::fmt::Display,
    F: Future<Output = Result<T, E>>,
{
    let v = rt().block_on(fut).map_err(|e| e.to_string())?;
    serde_json::to_value(&v).map_err(|e| e.to_string())
}

// ---------------------------------------------------------------------------------------
// Plain Rust API (also used by examples/smoke.rs)
// ---------------------------------------------------------------------------------------

pub fn search(query: &str) -> Result<Value, String> {
    let q = query.to_owned();
    block(async move { yq().search::<YouTubeItem, _>(q).await.map(|r| r.items) })
}

pub fn search_suggestion(query: &str) -> Result<Value, String> {
    let q = query.to_owned();
    block(async move { yq().search_suggestion(q).await })
}

pub fn trending() -> Result<Value, String> {
    block(async { yq().trending().await })
}

pub fn video_details(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    block(async move { yq().video_details(id).await })
}

pub fn channel_videos(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    block(async move { yq().channel_videos(id).await })
}

pub fn channel_rss(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    block(async move { yq().channel_rss(id).await })
}

pub fn playlist(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    block(async move { yq().playlist(id).await })
}

/// Turn a URL / video id / channel handle into a YouTube target.
pub fn resolve(input: &str) -> Result<Value, String> {
    let s = input.to_owned();
    block(async move { yq().resolve_string(s, false).await })
}


// ---------------------------------------------------------------------------------------
// Feeds: paginated lists kept on the Rust side and addressed by a numeric handle.
// The UI asks for the next page with `yt_feed_more(handle)` (infinite scroll).
// ---------------------------------------------------------------------------------------

enum Feed {
    Yt(Paginator<YouTubeItem>),
    Video(Paginator<VideoItem>),
    Playlist(Paginator<PlaylistItem>),
    Comment(Paginator<Comment>),
    Ytdlp(YtdlpSource),
}

static FEEDS: OnceLock<Mutex<HashMap<u64, Feed>>> = OnceLock::new();
static NEXT_HANDLE: AtomicU64 = AtomicU64::new(1);

fn feeds() -> &'static Mutex<HashMap<u64, Feed>> {
    FEEDS.get_or_init(|| Mutex::new(HashMap::new()))
}

fn register(f: Feed) -> u64 {
    let id = NEXT_HANDLE.fetch_add(1, Ordering::Relaxed);
    feeds().lock().unwrap().insert(id, f);
    id
}

fn paginator_from<T: serde::de::DeserializeOwned>(v: &Value) -> Option<Paginator<T>> {
    serde_json::from_value::<Paginator<T>>(v.clone()).ok()
}

/// Flatten YouTube rich text (any serde shape) into plain text.
fn flatten_text(v: &Value) -> String {
    match v {
        Value::String(s) => s.clone(),
        Value::Array(a) => a.iter().map(flatten_text).collect::<Vec<_>>().join(""),
        Value::Object(o) => match o.get("text") {
            Some(Value::String(t)) => t.clone(),
            _ => o.values().map(flatten_text).collect::<Vec<_>>().join(""),
        },
        _ => String::new(),
    }
}

fn simplify_comments(v: Value) -> Value {
    let list = v.as_array().cloned().unwrap_or_default();
    Value::Array(
        list.iter()
            .map(|c| {
                let a = &c["author"];
                json!({
                    "id": c["id"],
                    "text": flatten_text(&c["text"]),
                    "author": a["name"],
                    "author_id": a["id"],
                    "avatar": a["avatar"],
                    "likes": c["like_count"],
                    "date": c["publish_date_txt"],
                    "replies": c["reply_count"],
                })
            })
            .collect(),
    )
}

/// Register a feed and return {handle, items (first page), done}.
fn open_feed(f: Feed) -> Result<Value, String> {
    let (items, done) = match &f {
        Feed::Yt(p) => (serde_json::to_value(&p.items), p.ctoken.is_none()),
        Feed::Video(p) => (serde_json::to_value(&p.items), p.ctoken.is_none()),
        Feed::Playlist(p) => (serde_json::to_value(&p.items), p.ctoken.is_none()),
        Feed::Comment(p) => (serde_json::to_value(&p.items), p.ctoken.is_none()),
        Feed::Ytdlp(_) => (Ok(Value::Array(vec![])), true),
    };
    let mut items = items.map_err(|e| e.to_string())?;
    if matches!(f, Feed::Comment(_)) {
        items = simplify_comments(items);
    }
    let handle = register(f);
    Ok(json!({ "handle": handle, "items": items, "done": done }))
}

/// Next page of a feed: {items (new ones only), done}.
pub fn feed_more(handle: u64) -> Result<Value, String> {
    // Take the feed OUT of the map while extending it. The old code held the FEEDS mutex
    // across the network call, so opening/closing any other feed (register/feed_close)
    // stalled behind a slow page load. Trade-off: a feed closed mid-extend is reinserted
    // below (a bounded leak -- the closed page will simply never ask for it again).
    let mut f = {
        let mut map = feeds().lock().map_err(|_| "feed lock poisoned".to_string())?;
        map.remove(&handle).ok_or("unknown feed handle")?
    };
    let q = yq();
    macro_rules! go {
        ($p:expr) => {{
            let n = $p.items.len();
            rt()
                .block_on($p.extend(&q))
                .map_err(|e| e.to_string())
                .and_then(|_| serde_json::to_value(&$p.items[n..]).map_err(|e| e.to_string()))
                .map(|v| (v, $p.ctoken.is_none()))
        }};
    }
    let result: Result<(Value, bool), String> = match &mut f {
        Feed::Yt(p) => go!(p),
        Feed::Video(p) => go!(p),
        Feed::Playlist(p) => go!(p),
        Feed::Comment(p) => go!(p).map(|(v, d)| (simplify_comments(v), d)),
        Feed::Ytdlp(s) => ytdlp_page(s),
    };
    let _ = feeds().lock().map(|mut m| m.insert(handle, f));
    let (items, done) = result?;
    Ok(json!({ "items": items, "done": done }))
}


// ---------------------------------------------------------------------------------------
// yt-dlp feeds (account pages: history, playlists, watch later, liked videos)
// ---------------------------------------------------------------------------------------

const YTDLP_PAGE: usize = 50;

/// A paginated yt-dlp listing. Pages are fetched on demand with --playlist-items.
struct YtdlpSource {
    url: String,
    kind: String, // "videos" or "playlists"
    cookies: Option<String>,
    next_start: usize,
}

/// yt-dlp.exe next to the app (portable build) wins over the one in PATH.
fn ytdlp_exe() -> PathBuf {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            let local = dir.join("yt-dlp.exe");
            if local.exists() {
                return local;
            }
        }
    }
    PathBuf::from("yt-dlp")
}

fn run_ytdlp(args: &[String]) -> Result<Value, String> {
    use std::process::{Command, Stdio};
    let mut cmd = Command::new(ytdlp_exe());
    cmd.args(args).stdout(Stdio::piped()).stderr(Stdio::piped());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        cmd.creation_flags(0x0800_0000); // CREATE_NO_WINDOW: no console flash
    }
    let out = cmd.output().map_err(|e| format!("could not start yt-dlp: {e}"))?;
    if !out.status.success() {
        let err = String::from_utf8_lossy(&out.stderr);
        let last = err.lines().rev().find(|l| !l.trim().is_empty()).unwrap_or("yt-dlp failed");
        return Err(last.to_string());
    }
    serde_json::from_slice(&out.stdout).map_err(|e| format!("unexpected yt-dlp output: {e}"))
}

/// Convert one flat-playlist entry into the same JSON shape rustypipe items use.
fn map_ytdlp_entry(e: &Value, kind: &str) -> Option<Value> {
    let id = e["id"].as_str()?.to_string();
    let title = e["title"].as_str().unwrap_or("").to_string();
    let channel = e["channel"].as_str().or_else(|| e["uploader"].as_str()).unwrap_or("");
    let is_playlist = kind == "playlists";
    let thumbs = match e["thumbnails"].as_array() {
        Some(a) if !a.is_empty() => Value::Array(a.clone()),
        _ if is_playlist => json!([]),
        _ => json!([{ "url": format!("https://i.ytimg.com/vi/{id}/hqdefault.jpg"), "width": 480, "height": 360 }]),
    };
    Some(if is_playlist {
        json!({ "Playlist": { "id": id, "name": title, "channel": { "name": channel },
                              "video_count": e["playlist_count"], "thumbnail": thumbs } })
    } else {
        json!({ "Video": { "id": id, "name": title, "channel": { "name": channel },
                           "view_count": e["view_count"], "thumbnail": thumbs } })
    })
}

fn ytdlp_page(src: &mut YtdlpSource) -> Result<(Value, bool), String> {
    let end = src.next_start + YTDLP_PAGE - 1;
    let mut args: Vec<String> = vec![
        "-J".into(),
        "--flat-playlist".into(),
        "--no-warnings".into(),
        "--playlist-items".into(),
        format!("{}-{}", src.next_start, end),
    ];
    if let Some(c) = &src.cookies {
        args.push("--cookies".into());
        args.push(c.clone());
    }
    args.push(src.url.clone());
    let data = run_ytdlp(&args)?;
    let entries = data["entries"].as_array().cloned().unwrap_or_default();
    let items: Vec<Value> = entries.iter().filter_map(|e| map_ytdlp_entry(e, &src.kind)).collect();
    src.next_start = end + 1;
    Ok((Value::Array(items), entries.len() < YTDLP_PAGE))
}

/// Start a yt-dlp backed feed. `cookies` may be empty (public content only).
pub fn ytdlp_feed(url: &str, kind: &str, cookies: &str) -> Result<Value, String> {
    let mut src = YtdlpSource {
        url: url.to_string(),
        kind: kind.to_string(),
        cookies: if cookies.is_empty() { None } else { Some(cookies.to_string()) },
        next_start: 1,
    };
    let (items, done) = ytdlp_page(&mut src)?;
    let handle = register(Feed::Ytdlp(src));
    Ok(json!({ "handle": handle, "items": items, "done": done }))
}

// ---------------------------------------------------------------------------------------
// Account actions (subscribe, like, dislike) and Return YouTube Dislike
// ---------------------------------------------------------------------------------------

/// Basic video data from yt-dlp, used when the RustyPipe extraction fails. Same JSON shape as `video_info`.
pub fn video_info_ytdlp(id: &str, cookies: &str) -> Result<Value, String> {
    let mut args: Vec<String> = vec!["-J".into(), "--no-playlist".into(), "--skip-download".into(), "--no-warnings".into()];
    if !cookies.is_empty() {
        args.push("--cookies".into());
        args.push(cookies.to_string());
    }
    args.push(format!("https://www.youtube.com/watch?v={id}"));
    let d = run_ytdlp(&args)?;
    let date = d["upload_date"].as_str().map(|s| {
        if s.len() == 8 { format!("{}-{}-{}", &s[0..4], &s[4..6], &s[6..8]) } else { s.to_string() }
    });
    Ok(json!({
        "name": d["title"],
        "description": d["description"],
        "channel": { "id": d["channel_id"], "name": d["channel"] },
        "view_count": d["view_count"],
        "like_count": d["like_count"],
        "publish_date_txt": date,
        "recommended_handle": 0, "recommended_items": [], "recommended_done": true,
        "comments_handle": 0, "comments_items": [],
    }))
}

/// Second source for a channel's subscriber count: yt-dlp's `channel_follower_count`.
pub fn channel_followers(id: &str) -> Result<Value, String> {
    let args: Vec<String> = vec![
        "-J".into(), "--flat-playlist".into(), "--playlist-end".into(), "1".into(), "--no-warnings".into(),
        format!("https://www.youtube.com/channel/{id}/videos"),
    ];
    let d = run_ytdlp(&args)?;
    Ok(json!({ "followers": d["channel_follower_count"] }))
}

// Web client version sent with write requests. If YouTube starts rejecting it, bump this value.
const WEB_CLIENT_VERSION: &str = "2.20261120.00.00";

/// Read (domain, name, value) triples from a Netscape cookies.txt file.
fn read_cookie_triples(path: &str) -> Result<Vec<(String, String, String)>, String> {
    let text = std::fs::read_to_string(path).map_err(|e| format!("cannot read cookies file: {e}"))?;
    let mut out = Vec::new();
    for raw in text.lines() {
        let line = raw.trim_end().strip_prefix("#HttpOnly_").unwrap_or(raw.trim_end());
        if line.is_empty() || line.starts_with('#') {
            continue;
        }
        let f: Vec<&str> = line.split('\t').collect();
        if f.len() >= 7 {
            out.push((f[0].to_string(), f[5].to_string(), f[6].to_string()));
        }
    }
    Ok(out)
}

fn sapisid_hash(ts: u64, sapisid: &str, origin: &str) -> String {
    use sha1::{Digest, Sha1};
    let mut hasher = Sha1::new();
    hasher.update(format!("{ts} {sapisid} {origin}").as_bytes());
    let hex: String = hasher.finalize().iter().map(|b| format!("{b:02x}")).collect();
    format!("{ts}_{hex}")
}

/// action: subscribe | unsubscribe | like | dislike | removelike. `target` is a channel id or a video id.
pub fn account_action(action: &str, target: &str, cookies_path: &str) -> Result<Value, String> {
    if cookies_path.is_empty() {
        return Err("not signed in".into());
    }
    let (endpoint, extra) = match action {
        "subscribe" => ("subscription/subscribe", json!({ "channelIds": [target], "params": "EgIIAhgA" })),
        "unsubscribe" => ("subscription/unsubscribe", json!({ "channelIds": [target], "params": "CgIIAhgA" })),
        "like" => ("like/like", json!({ "target": { "videoId": target } })),
        "dislike" => ("like/dislike", json!({ "target": { "videoId": target } })),
        "removelike" => ("like/removelike", json!({ "target": { "videoId": target } })),
        "post_like" => ("like/like", json!({ "target": { "backstagePostId": target } })),
        "post_dislike" => ("like/dislike", json!({ "target": { "backstagePostId": target } })),
        "post_removelike" => ("like/removelike", json!({ "target": { "backstagePostId": target } })),
        other => return Err(format!("unknown action: {other}")),
    };

    let triples = read_cookie_triples(cookies_path)?;
    let yt: Vec<&(String, String, String)> = triples.iter().filter(|t| t.0.contains("youtube.com")).collect();
    let find = |name: &str| yt.iter().find(|t| t.1 == name).map(|t| t.2.clone());
    let sapisid = find("SAPISID").or_else(|| find("__Secure-3PAPISID")).ok_or("login cookie SAPISID not found, sign in again")?;
    let cookie_header = yt.iter().map(|t| format!("{}={}", t.1, t.2)).collect::<Vec<_>>().join("; ");

    let origin = "https://www.youtube.com";
    let ts = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map_err(|e| e.to_string())?.as_secs();
    let mut auth = format!("SAPISIDHASH {}", sapisid_hash(ts, &sapisid, origin));
    if let Some(v) = find("__Secure-1PAPISID") {
        auth.push_str(&format!(" SAPISID1PHASH {}", sapisid_hash(ts, &v, origin)));
    }
    if let Some(v) = find("__Secure-3PAPISID") {
        auth.push_str(&format!(" SAPISID3PHASH {}", sapisid_hash(ts, &v, origin)));
    }

    let mut body = json!({ "context": { "client": {
        "clientName": "WEB", "clientVersion": WEB_CLIENT_VERSION, "hl": "en", "gl": "US" } } });
    if let (Some(obj), Some(more)) = (body.as_object_mut(), extra.as_object()) {
        for (k, v) in more {
            obj.insert(k.clone(), v.clone());
        }
    }
    let url = format!("https://www.youtube.com/youtubei/v1/{endpoint}?prettyPrint=false");

    rt().block_on(async move {
        let resp = reqwest::Client::new()
            .post(url)
            .header("Content-Type", "application/json")
            .header("Cookie", cookie_header)
            .header("Authorization", auth)
            .header("Origin", origin)
            .header("X-Origin", origin)
            .header("X-Goog-AuthUser", "0")
            .header("X-Youtube-Client-Name", "1")
            .header("X-Youtube-Client-Version", WEB_CLIENT_VERSION)
            .header("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36")
            .body(body.to_string())
            .send()
            .await
            .map_err(|e| e.to_string())?;
        let status = resp.status();
        let text = resp.text().await.map_err(|e| e.to_string())?;
        if !status.is_success() {
            let short: String = text.chars().take(160).collect();
            return Err(format!("HTTP {}: {}", status.as_u16(), short));
        }
        let v: Value = serde_json::from_str(&text).unwrap_or(Value::Null);
        if let Some(msg) = v["error"]["message"].as_str() {
            return Err(msg.to_string());
        }
        Ok::<Value, String>(json!({ "ok": true }))
    })
}

/// Shared InnerTube POST (WEB client). With `authed`, sends the SAPISIDHASH headers
/// built from a Netscape cookies.txt, like account_action does.
fn inner_post(endpoint: &str, extra: Value, cookies_path: &str, authed: bool) -> Result<Value, String> {
    let mut body = json!({ "context": { "client": {
        "clientName": "WEB", "clientVersion": WEB_CLIENT_VERSION, "hl": "en", "gl": "US" } } });
    if let (Some(obj), Some(more)) = (body.as_object_mut(), extra.as_object()) {
        for (k, v) in more {
            obj.insert(k.clone(), v.clone());
        }
    }
    let url = format!("https://www.youtube.com/youtubei/v1/{endpoint}?prettyPrint=false");
    let origin = "https://www.youtube.com";
    let (cookie_header, auth) = if authed {
        let triples = read_cookie_triples(cookies_path)?;
        let yt: Vec<&(String, String, String)> =
            triples.iter().filter(|t| t.0.contains("youtube.com")).collect();
        let find = |name: &str| yt.iter().find(|t| t.1 == name).map(|t| t.2.clone());
        let sapisid = find("SAPISID")
            .or_else(|| find("__Secure-3PAPISID"))
            .ok_or("login cookie SAPISID not found, sign in again")?;
        let ts = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map_err(|e| e.to_string())?
            .as_secs();
        let mut a = format!("SAPISIDHASH {}", sapisid_hash(ts, &sapisid, origin));
        if let Some(v) = find("__Secure-1PAPISID") {
            a.push_str(&format!(" SAPISID1PHASH {}", sapisid_hash(ts, &v, origin)));
        }
        if let Some(v) = find("__Secure-3PAPISID") {
            a.push_str(&format!(" SAPISID3PHASH {}", sapisid_hash(ts, &v, origin)));
        }
        let ck = yt.iter().map(|t| format!("{}={}", t.1, t.2)).collect::<Vec<_>>().join("; ");
        (ck, a)
    } else {
        (String::new(), String::new())
    };

    rt().block_on(async move {
        let mut req = reqwest::Client::new()
            .post(url)
            .header("Content-Type", "application/json")
            .header("Origin", origin)
            .header("X-Origin", origin)
            .header("X-Goog-AuthUser", "0")
            .header("X-Youtube-Client-Name", "1")
            .header("X-Youtube-Client-Version", WEB_CLIENT_VERSION)
            .header("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        if authed {
            req = req.header("Cookie", cookie_header).header("Authorization", auth);
        }
        let resp = req.body(body.to_string()).send().await.map_err(|e| e.to_string())?;
        let status = resp.status();
        let text = resp.text().await.map_err(|e| e.to_string())?;
        if !status.is_success() {
            let short: String = text.chars().take(300).collect();
            return Err(format!("HTTP {}: {}", status.as_u16(), short));
        }
        let v: Value = serde_json::from_str(&text).unwrap_or(Value::Null);
        if let Some(msg) = v["error"]["message"].as_str() {
            return Err(msg.to_string());
        }
        Ok::<Value, String>(v)
    })
}

/// Browse with the WEB client. Uses the signed-in session when a cookies file is
/// given and exists (so like states are real), and falls back to anonymous.
fn web_browse(extra: Value, cookies_path: &str) -> Result<Value, String> {
    let authed = !cookies_path.is_empty() && std::path::Path::new(cookies_path).exists();
    match inner_post("browse", extra.clone(), cookies_path, authed) {
        Ok(v) => Ok(v),
        Err(e) if authed => {
            let _ = e;
            inner_post("browse", extra, cookies_path, false)
        }
        Err(e) => Err(e),
    }
}

fn last_thumb(v: &Value) -> String {
    let arr = v.get("thumbnails").and_then(|t| t.as_array()).or_else(|| v.as_array());
    arr.and_then(|a| a.last())
        .and_then(|t| t.get("url"))
        .and_then(|u| u.as_str())
        .unwrap_or("")
        .to_string()
}

fn find_key<'a>(v: &'a Value, key: &str) -> Option<&'a Value> {
    match v {
        Value::Object(o) => {
            if let Some(x) = o.get(key) {
                return Some(x);
            }
            o.values().find_map(|x| find_key(x, key))
        }
        Value::Array(a) => a.iter().find_map(|x| find_key(x, key)),
        _ => None,
    }
}

fn find_string(v: &Value, key: &str) -> String {
    find_key(v, key).and_then(|x| x.as_str()).unwrap_or("").to_string()
}

fn find_uc(v: &Value) -> String {
    match v {
        Value::Object(o) => {
            if let Some(Value::String(s)) = o.get("browseId") {
                if s.starts_with("UC") {
                    return s.clone();
                }
            }
            o.values().find_map(|x| {
                let r = find_uc(x);
                if r.is_empty() { None } else { Some(r) }
            }).unwrap_or_default()
        }
        Value::Array(a) => a.iter().find_map(|x| {
            let r = find_uc(x);
            if r.is_empty() { None } else { Some(r) }
        }).unwrap_or_default(),
        _ => String::new(),
    }
}

fn parse_count_str(s: &str) -> u64 {
    let digits: String = s.chars().filter(|c| c.is_ascii_digit()).collect();
    digits.parse().unwrap_or(0)
}

/// Text of one rich-text field without duplicating simpleText + runs (authorText has both).
fn runs_only(v: &Value) -> String {
    if let Some(runs) = v.get("runs").and_then(|r| r.as_array()) {
        return runs.iter().map(|r| flatten_text(r)).collect::<Vec<_>>().join("");
    }
    if let Some(s) = v.get("simpleText").and_then(|s| s.as_str()) {
        return s.to_string();
    }
    flatten_text(v)
}

fn parse_post(r: &Value) -> Value {
    let att = &r["backstageAttachment"];
    let mut image = String::new();
    if let Some(img) = find_key(att, "backstageImageRenderer") {
        image = last_thumb(&img["image"]);
    }
    if image.is_empty() {
        if let Some(t) = find_key(att, "thumbnails") {
            image = last_thumb(t);
        }
    }
    let mut poll_choices: Vec<Value> = Vec::new();
    let mut poll_total = String::new();
    if let Some(poll) = find_key(att, "backstagePollRenderer") {
        poll_total = flatten_text(&poll["totalVotes"]);
        if let Some(choices) = poll["choices"].as_array() {
            for c in choices {
                let pct = c
                    .as_object()
                    .and_then(|o| {
                        o.iter()
                            .find(|(k, _)| k.contains("ercent"))
                            .and_then(|(_, v)| v.as_u64().or_else(|| v.as_f64().map(|f| f as u64)))
                    })
                    .unwrap_or(0);
                poll_choices.push(json!({ "text": runs_only(&c["text"]), "pct": pct }));
            }
        }
    }
    let buttons = &r["actionButtons"];
    let comment_params = find_key(buttons, "showEngagementPanelEndpoint")
        .and_then(|e| e.get("params"))
        .and_then(|p| p.as_str())
        .unwrap_or("")
        .to_string();
    let reply_label = find_key(buttons, "replyButton")
        .map(|b| flatten_text(b))
        .unwrap_or_default();
    json!({
        "post_id": r["postId"],
        "author": runs_only(&r["authorText"]),
        "avatar": last_thumb(&r["authorThumbnail"]),
        "time": runs_only(&r["publishedTimeText"]),
        "text": flatten_text(&r["contentText"]),
        "image": image,
        "video_id": find_string(att, "videoId"),
        "poll_choices": poll_choices,
        "poll_total": poll_total,
        "like_count": parse_count_str(&flatten_text(&r["voteCount"])),
        "liked": r["voteStatus"] == "LIKE",
        "comment_params": comment_params,
        "comment_count": parse_count_str(&reply_label),
    })
}

fn collect_posts(v: &Value, out: &mut Vec<Value>) {
    match v {
        Value::Object(o) => {
            if let Some(p) = o.get("backstagePostRenderer") {
                out.push(parse_post(p));
            }
            for x in o.values() {
                collect_posts(x, out);
            }
        }
        Value::Array(a) => {
            for x in a {
                collect_posts(x, out);
            }
        }
        _ => {}
    }
}

fn posts_page(v: &Value) -> Value {
    let mut items = Vec::new();
    collect_posts(v, &mut items);
    let cont = find_key(v, "continuationEndpoint")
        .and_then(|e| e.get("token"))
        .and_then(|t| t.as_str())
        .map(|s| json!(s))
        .unwrap_or(Value::Null);
    json!({ "items": items, "continuation": cont })
}

/// Community posts of a channel (InnerTube browse, Posts tab params).
/// `cookies` may be empty (anonymous read; like states then stay default).
pub fn channel_posts(id: &str, cookies: &str) -> Result<Value, String> {
    let v = web_browse(
        json!({ "browseId": id, "params": "EgVwb3N0c_IGBAoCSgA%3D" }),
        cookies,
    )?;
    Ok(posts_page(&v))
}

pub fn channel_posts_more(cont: &str, cookies: &str) -> Result<Value, String> {
    let v = web_browse(json!({ "continuation": cont }), cookies)?;
    Ok(posts_page(&v))
}

/// The signed-in account's own channel id (first UC browseId in accountMenu).
pub fn account_channel(cookies: &str) -> Result<Value, String> {
    let v = inner_post("account/accountMenu", json!({}), cookies, true)?;
    let id = find_uc(&v);
    if id.is_empty() {
        return Err("no channel found for this account".into());
    }
    Ok(json!({ "channel_id": id }))
}

/// Create a text community post on the signed-in account's channel.
pub fn create_post_text(text: &str, cookies: &str) -> Result<Value, String> {
    inner_post(
        "post/create_post",
        json!({ "contentText": { "runs": [{ "text": text }] } }),
        cookies,
        true,
    )
}

/// Comment on a community post. `params` is the engagement-panel params extracted
/// from the post renderer when available.
pub fn post_comment(post_id: &str, params: &str, text: &str, cookies: &str) -> Result<Value, String> {
    let extra = if params.is_empty() {
        json!({ "commentText": text, "target": { "backstagePostId": post_id } })
    } else {
        json!({ "commentText": text, "params": params, "target": { "backstagePostId": post_id } })
    };
    inner_post("comment/create", extra, cookies, true)
}

#[allow(dead_code)] // superseded by collect_lockups (the real notification item shape)
fn collect_notifs(v: &Value, out: &mut Vec<Value>) {
    match v {
        Value::Object(o) => {
            let is_notif = o.contains_key("notificationText")
                || o.contains_key("notificationId")
                || (o.contains_key("text") && (o.contains_key("timeDescription") || o.contains_key("publishedTimeText")));
            if is_notif {
                let pick = |keys: &[&str]| -> String {
                    for k in keys {
                        if let Some(x) = o.get(*k) {
                            let t = flatten_text(x);
                            if !t.is_empty() {
                                return t;
                            }
                        }
                    }
                    String::new()
                };
                let text = pick(&["notificationText", "text", "mainText", "rhsText"]);
                let time = pick(&["timeDescription", "publishedTimeText"]);
                let avatar = last_thumb(&o["avatar"]).to_string();
                let mut thumb = last_thumb(&o["thumbnail"]);
                if thumb.is_empty() {
                    if let Some(t) = find_key(v, "thumbnails") {
                        thumb = last_thumb(t);
                    }
                }
                let item = json!({
                    "id": format!("{text}|{time}"),
                    "text": text,
                    "time": time,
                    "channel": pick(&["channelName", "authorText", "headerText"]),
                    "avatar": avatar,
                    "thumb": thumb,
                    "video_id": find_string(v, "videoId"),
                    "channel_id": find_uc(v),
                });
                if !item["text"].as_str().unwrap_or("").is_empty() {
                    out.push(item);
                    return;
                }
            }
            for x in o.values() {
                collect_notifs(x, out);
            }
        }
        Value::Array(a) => {
            for x in a {
                collect_notifs(x, out);
            }
        }
        _ => {}
    }
}

fn best_source(v: &Value) -> String {
    let Some(arr) = find_key(v, "sources").and_then(|s| s.as_array()) else {
        return String::new();
    };
    let mut best = "";
    let mut best_w: i64 = -1;
    for s in arr {
        let w = s["width"].as_i64().unwrap_or(0);
        if let Some(u) = s["url"].as_str() {
            if best.is_empty() || (w <= 360 && w > best_w) {
                best = u;
                best_w = w;
            }
        }
    }
    if best.is_empty() {
        if let Some(u) = arr.last().and_then(|s| s["url"].as_str()) {
            return u.to_string();
        }
    }
    best.to_string()
}

/// Notifications arrive as lockupViewModel items (same cards as the home grid):
/// contentId + contentImage sources, title, decorated channel avatar, and metadata
/// rows [channel] / [views, time].
fn collect_lockups(v: &Value, out: &mut Vec<Value>) {
    match v {
        Value::Object(o) => {
            if let Some(lv) = o.get("lockupViewModel") {
                let meta = &lv["metadata"]["lockupMetadataViewModel"];
                let title = meta["title"]["content"].as_str().unwrap_or("").to_string();
                let ctype = lv["contentType"].as_str().unwrap_or("").to_string();
                let content_id = lv["contentId"].as_str().unwrap_or("").to_string();
                let rows = meta["metadata"]["contentMetadataViewModel"]["metadataRows"]
                    .as_array()
                    .cloned()
                    .unwrap_or_default();
                let parts = |r: usize| -> Vec<String> {
                    rows.get(r)
                        .and_then(|row| row["metadataParts"].as_array())
                        .map(|ps| {
                            ps.iter()
                                .map(|p| p["text"]["content"].as_str().unwrap_or("").to_string())
                                .filter(|t| !t.is_empty())
                                .collect()
                        })
                        .unwrap_or_default()
                };
                let channel = parts(0).into_iter().next().unwrap_or_default();
                let row1 = parts(1);
                let time = if row1.len() > 1 {
                    row1[1..].join(" · ")
                } else {
                    row1.into_iter().next().unwrap_or_default()
                };
                let video_id = if ctype.contains("VIDEO") { content_id.clone() } else { String::new() };
                let item = json!({
                    "id": format!("{content_id}|{title}"),
                    "text": title,
                    "time": time,
                    "channel": channel,
                    "avatar": best_source(&meta["image"]["decoratedAvatarViewModel"]["avatar"]["avatarViewModel"]["image"]),
                    "thumb": best_source(&lv["contentImage"]["thumbnailViewModel"]["image"]),
                    "video_id": video_id,
                    "channel_id": find_uc(&meta["metadata"]),
                });
                if !item["text"].as_str().unwrap_or("").is_empty() {
                    out.push(item);
                }
                return;
            }
            for x in o.values() {
                collect_lockups(x, out);
            }
        }
        Value::Array(a) => {
            for x in a {
                collect_lockups(x, out);
            }
        }
        _ => {}
    }
}

/// Notifications feed (InnerTube browse, signed-in session). The notifications tab
/// lives under FEwhat_to_watch with tab params; the plain FEnotifications browseId
/// is rejected with HTTP 400 by the API (verified live).
pub fn notifications(cookies: &str) -> Result<Value, String> {
    let v = web_browse(
        json!({ "browseId": "FEwhat_to_watch", "params": "Eg1ub3RpZmljYXRpb25z8gYECgJKAA==" }),
        cookies,
    )?;
    let mut items = Vec::new();
    collect_lockups(&v, &mut items);
    let mut seen = std::collections::HashSet::new();
    items.retain(|it| seen.insert(it["id"].as_str().unwrap_or("").to_string()));
    Ok(json!({ "items": items }))
}

/// Return YouTube Dislike: {likes, dislikes, ...} for a video id.
pub fn ryd_votes(video_id: &str) -> Result<Value, String> {
    let url = format!("https://returnyoutubedislikeapi.com/votes?videoId={video_id}");
    block(async move {
        let resp = reqwest::Client::new()
            .get(url)
            .header("User-Agent", "FluentTube/0.2")
            .send()
            .await
            .map_err(|e| e.to_string())?;
        if !resp.status().is_success() {
            return Err(format!("HTTP {}", resp.status().as_u16()));
        }
        resp.json::<Value>().await.map_err(|e| e.to_string())
    })
}

pub fn feed_close(handle: u64) {
    if let Ok(mut m) = feeds().lock() {
        m.remove(&handle);
    }
}

/// Search as an infinite feed. `videos_only` drops channels and playlists (used for Home).
pub fn search_feed(query: &str, videos_only: bool) -> Result<Value, String> {
    let q = query.to_owned();
    let feed = if videos_only {
        let r = rt()
            .block_on(async move { yq().search::<VideoItem, _>(q).await })
            .map_err(|e| e.to_string())?;
        Feed::Video(r.items)
    } else {
        let r = rt()
            .block_on(async move { yq().search::<YouTubeItem, _>(q).await })
            .map_err(|e| e.to_string())?;
        Feed::Yt(r.items)
    };
    open_feed(feed)
}

/// Channel header ("meta") plus its Videos tab as a feed.
pub fn channel(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    let mut ch = block({
        let id = id.clone();
        async move { yq().channel_videos(id).await }
    })?;
    // The videos-tab header count is unreliable: RustyPipe's PageHeader parsing can pick
    // the *video* count text ("1.2K videos") as the subscriber text (HK15 showed 1.2K
    // subscribers instead of 856K). The About tab of the same InnerTube browse API carries
    // the correct count, so prefer it and keep the header value only as a fallback.
    if let Ok(info) = block(async move { yq().channel_info(id).await }) {
        if let Some(n) = info["subscriber_count"].as_u64().filter(|n| *n > 0) {
            ch["subscriber_count"] = json!(n);
        }
    }
    let content = match ch.as_object_mut().and_then(|o| o.remove("content")) {
        Some(c) => c,
        None => {
            let keys: Vec<String> = ch.as_object().map(|o| o.keys().cloned().collect()).unwrap_or_default();
            return Err(format!("unexpected channel JSON, keys: {keys:?}"));
        }
    };
    let feed = match paginator_from::<VideoItem>(&content) {
        Some(p) => open_feed(Feed::Video(p))?,
        None => json!({ "handle": 0, "items": [], "done": true }),
    };
    Ok(json!({ "meta": ch, "feed": feed }))
}

pub fn channel_playlists(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    let mut ch = block(async move { yq().channel_playlists(id).await })?;
    let content = ch.as_object_mut().and_then(|o| o.remove("content")).unwrap_or(Value::Null);
    match paginator_from::<PlaylistItem>(&content) {
        Some(p) => open_feed(Feed::Playlist(p)),
        None => Ok(json!({ "handle": 0, "items": [], "done": true })),
    }
}

pub fn channel_about(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    let d = block(async move { yq().channel_info(id).await })?;
    Ok(json!({
        "description": flatten_text(&d["description"]),
        "view_count": d["view_count"],
    }))
}

/// Video page data: title, description (plain text), channel, stats, plus handles for the
/// recommended-videos feed and the comments feed.
pub fn video_info(id: &str) -> Result<Value, String> {
    let id = id.to_owned();
    let d = block(async move { yq().video_details(id).await })?;

    let (mut rec_handle, mut rec_items, mut rec_done) = (0u64, json!([]), true);
    if let Some(p) = paginator_from::<VideoItem>(&d["recommended"]) {
        rec_done = p.ctoken.is_none();
        rec_items = serde_json::to_value(&p.items).map_err(|e| e.to_string())?;
        rec_handle = register(Feed::Video(p));
    }
    let (mut com_handle, mut com_items) = (0u64, json!([]));
    if let Some(p) = paginator_from::<Comment>(&d["top_comments"]) {
        com_items = simplify_comments(serde_json::to_value(&p.items).map_err(|e| e.to_string())?);
        com_handle = register(Feed::Comment(p));
    }
    Ok(json!({
        "name": d["name"],
        "description": flatten_text(&d["description"]),
        "channel": d["channel"],
        "view_count": d["view_count"],
        "like_count": d["like_count"],
        "publish_date_txt": d["publish_date_txt"],
        "tags": d["tags"],
        "recommended_handle": rec_handle,
        "recommended_items": rec_items,
        "recommended_done": rec_done,
        "comments_handle": com_handle,
        "comments_items": com_items,
    }))
}

/// Fetch the player and pick the best streams up to `max_height` (2160 = 4K).
/// Video and audio are separate streams: hand both URLs to libmpv.
pub fn player(id: &str, max_height: u64) -> Result<Value, String> {
    let id = id.to_owned();
    let p = block(async move { yq().player(id).await })?;
    Ok(pick_streams(p, max_height))
}

fn pick_streams(p: Value, max_h: u64) -> Value {
    let list = |k: &str| p.get(k).and_then(Value::as_array).cloned().unwrap_or_default();
    let video_only = list("video_only_streams");
    let audio = list("audio_streams");
    let muxed = list("video_streams");

    let num = |s: &Value, k: &str| s.get(k).and_then(Value::as_u64).unwrap_or(0);

    // H.264 (avc1) is the cheapest to decode and has wide hardware support, which matters on
    // older CPUs. At the same height/fps prefer avc1, then VP9, then AV1, then bitrate.
    // (4K has no H.264, so it falls back to VP9/AV1 automatically.)
    let codec_rank = |s: &Value| -> u64 {
        let mime = s.get("mime").and_then(Value::as_str).unwrap_or("");
        if mime.contains("avc1") {
            2
        } else if mime.contains("vp09") || mime.contains("vp9") {
            1
        } else {
            0
        }
    };
    let best_video = video_only
        .iter()
        .filter(|s| num(s, "height") <= max_h)
        .max_by_key(|s| (num(s, "height"), num(s, "fps"), codec_rank(s), num(s, "bitrate")))
        .cloned();
    let best_audio = audio.iter().max_by_key(|s| num(s, "bitrate")).cloned();
    // Fallback: muxed stream (video+audio in one URL, usually <= 720p).
    let best_muxed = muxed
        .iter()
        .filter(|s| num(s, "height") <= max_h)
        .max_by_key(|s| num(s, "height"))
        .cloned();

    let mut heights: Vec<u64> = video_only
        .iter()
        .chain(muxed.iter())
        .map(|s| num(s, "height"))
        .filter(|h| *h > 0)
        .collect();
    heights.sort_unstable();
    heights.dedup();

    json!({
        "details": p.get("details"),
        "video": best_video,
        "audio": best_audio,
        "muxed": best_muxed,
        "available_heights": heights,
        "subtitles": p.get("subtitles"),
    })
}

/// SponsorBlock segments for a video. `categories_json` is a JSON array string, e.g.
/// ["sponsor","intro"]; `None` uses a sensible default set.
pub fn sponsorblock(video_id: &str, categories_json: Option<&str>) -> Result<Value, String> {
    let id = video_id.to_owned();
    let cats = categories_json
        .unwrap_or(r#"["sponsor","selfpromo","interaction","intro","outro","preview"]"#)
        .to_owned();
    block(async move {
        let resp = reqwest::Client::new()
            .get("https://sponsor.ajay.app/api/skipSegments")
            .query(&[("videoID", id.as_str()), ("categories", cats.as_str())])
            .header("User-Agent", "yt-client/0.1")
            .send()
            .await
            .map_err(|e| e.to_string())?;
        // 404 = no segments submitted for this video.
        if resp.status().as_u16() == 404 {
            return Ok::<Value, String>(json!([]));
        }
        let resp = resp.error_for_status().map_err(|e| e.to_string())?;
        resp.json::<Value>().await.map_err(|e| e.to_string())
    })
}

// ---------------------------------------------------------------------------------------
// C ABI
// ---------------------------------------------------------------------------------------

unsafe fn arg(p: *const c_char) -> Result<String, String> {
    if p.is_null() {
        return Err("null argument".into());
    }
    CStr::from_ptr(p).to_str().map(str::to_owned).map_err(|e| e.to_string())
}

fn out(r: Result<Value, String>) -> *mut c_char {
    let v = match r {
        Ok(data) => json!({ "ok": true, "data": data }),
        Err(error) => json!({ "ok": false, "error": error }),
    };
    CString::new(v.to_string()).unwrap_or_default().into_raw()
}

fn guard<F: FnOnce() -> Result<Value, String>>(f: F) -> *mut c_char {
    out(catch_unwind(AssertUnwindSafe(f)).unwrap_or_else(|_| Err("internal panic in ytcore".into())))
}

/// Free a string returned by any `yt_*` function.
#[no_mangle]
pub unsafe extern "C" fn yt_free(p: *mut c_char) {
    if !p.is_null() {
        drop(CString::from_raw(p));
    }
}

#[no_mangle]
pub extern "C" fn yt_version() -> *mut c_char {
    out(Ok(json!(env!("CARGO_PKG_VERSION"))))
}

/// Optional. Sets where RustyPipe keeps its cache (deobfuscation JS, cookies...).
/// Call once at startup, before any other call. Put rustypipe-botguard(.exe) in PATH or in
/// the process working directory so RustyPipe can find it for PO tokens.
#[no_mangle]
pub unsafe extern "C" fn yt_init(storage_dir: *const c_char) -> *mut c_char {
    guard(|| {
        let dir = arg(storage_dir)?;
        let client = RustyPipe::builder()
            .storage_dir(PathBuf::from(dir))
            .build()
            .map_err(|e| e.to_string())?;
        // Replace (not set-once): a query may already have created the default client
        // before init ran. Subsequent queries then use this storage_dir client.
        *rp_slot().write().unwrap_or_else(|e| e.into_inner()) = Arc::new(client);
        Ok(json!(true))
    })
}

macro_rules! ffi_str {
    ($name:ident, $f:path) => {
        #[no_mangle]
        pub unsafe extern "C" fn $name(a: *const c_char) -> *mut c_char {
            guard(|| $f(&arg(a)?))
        }
    };
}

ffi_str!(yt_search, search);
ffi_str!(yt_search_suggestion, search_suggestion);
ffi_str!(yt_video_info, video_info);
ffi_str!(yt_channel, channel);
ffi_str!(yt_channel_playlists, channel_playlists);
ffi_str!(yt_channel_about, channel_about);
ffi_str!(yt_channel_videos, channel_videos);
ffi_str!(yt_channel_rss, channel_rss);
ffi_str!(yt_playlist, playlist);
ffi_str!(yt_resolve, resolve);

#[no_mangle]
pub extern "C" fn yt_trending() -> *mut c_char {
    guard(trending)
}

/// `max_height`: 2160 for 4K, 1440, 1080...
#[no_mangle]
pub unsafe extern "C" fn yt_player(video_id: *const c_char, max_height: u32) -> *mut c_char {
    guard(|| player(&arg(video_id)?, max_height as u64))
}

/// `categories_json` may be NULL for the default set.
#[no_mangle]
pub unsafe extern "C" fn yt_sponsorblock(
    video_id: *const c_char,
    categories_json: *const c_char,
) -> *mut c_char {
    guard(|| {
        let id = arg(video_id)?;
        let cats = if categories_json.is_null() { None } else { Some(arg(categories_json)?) };
        sponsorblock(&id, cats.as_deref())
    })
}

/// Start a search feed. `videos_only` != 0 drops channels and playlists.
#[no_mangle]
pub unsafe extern "C" fn yt_feed_search(query: *const c_char, videos_only: i32) -> *mut c_char {
    guard(|| search_feed(&arg(query)?, videos_only != 0))
}

#[no_mangle]
pub extern "C" fn yt_feed_more(handle: u64) -> *mut c_char {
    guard(|| feed_more(handle))
}

#[no_mangle]
pub extern "C" fn yt_feed_close(handle: u64) -> *mut c_char {
    guard(|| {
        feed_close(handle);
        Ok(json!(true))
    })
}

/// `lang` like "vi" or "zh-CN", `country` like "VN"; empty strings clear the setting.
#[no_mangle]
pub unsafe extern "C" fn yt_set_locale(lang: *const c_char, country: *const c_char) -> *mut c_char {
    guard(|| set_locale(&arg(lang)?, &arg(country)?))
}

ffi_str!(yt_ryd_votes, ryd_votes);
ffi_str!(yt_channel_followers, channel_followers);

/// Start a yt-dlp feed. `kind` is "videos" or "playlists"; `cookies` may be an empty string.
#[no_mangle]
pub unsafe extern "C" fn yt_feed_ytdlp(url: *const c_char, kind: *const c_char, cookies: *const c_char) -> *mut c_char {
    guard(|| ytdlp_feed(&arg(url)?, &arg(kind)?, &arg(cookies)?))
}

/// action: subscribe | unsubscribe | like | dislike | removelike.
#[no_mangle]
pub unsafe extern "C" fn yt_account_action(action: *const c_char, target: *const c_char, cookies: *const c_char) -> *mut c_char {
    guard(|| account_action(&arg(action)?, &arg(target)?, &arg(cookies)?))
}

/// Video details from yt-dlp (fallback). `cookies` may be an empty string.
#[no_mangle]
pub unsafe extern "C" fn yt_video_info_ytdlp(id: *const c_char, cookies: *const c_char) -> *mut c_char {
    guard(|| video_info_ytdlp(&arg(id)?, &arg(cookies)?))
}

/// Community posts of a channel. `cookies` may be empty (anonymous read).
#[no_mangle]
pub unsafe extern "C" fn yt_channel_posts(id: *const c_char, cookies: *const c_char) -> *mut c_char {
    guard(|| channel_posts(&arg(id)?, &arg(cookies)?))
}

#[no_mangle]
pub unsafe extern "C" fn yt_channel_posts_more(cont: *const c_char, cookies: *const c_char) -> *mut c_char {
    guard(|| channel_posts_more(&arg(cont)?, &arg(cookies)?))
}

/// Notifications feed for the signed-in account (cookies.txt path required).
#[no_mangle]
pub unsafe extern "C" fn yt_notifications(cookies: *const c_char) -> *mut c_char {
    guard(|| notifications(&arg(cookies)?))
}

/// The signed-in account's own channel id.
#[no_mangle]
pub unsafe extern "C" fn yt_account_channel(cookies: *const c_char) -> *mut c_char {
    guard(|| account_channel(&arg(cookies)?))
}

/// Create a text community post (`cookies` = cookies.txt path).
#[no_mangle]
pub unsafe extern "C" fn yt_create_post_text(text: *const c_char, cookies: *const c_char) -> *mut c_char {
    guard(|| create_post_text(&arg(text)?, &arg(cookies)?))
}

/// Comment on a community post. `params` may be empty.
#[no_mangle]
pub unsafe extern "C" fn yt_post_comment(
    post_id: *const c_char,
    params: *const c_char,
    text: *const c_char,
    cookies: *const c_char,
) -> *mut c_char {
    guard(|| post_comment(&arg(post_id)?, &arg(params)?, &arg(text)?, &arg(cookies)?))
}
