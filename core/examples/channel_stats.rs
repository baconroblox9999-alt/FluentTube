// cargo run --example channel_stats -- <channel id>
// Prints the channel header numbers exactly as the Rust core reads them, to compare with youtube.com.

fn main() {
    let id = std::env::args().nth(1).expect("usage: channel_stats <channel id, e.g. UCxxxx>");
    match ytcore::channel(&id) {
        Ok(v) => {
            let meta = &v["meta"];
            println!("name:             {}", meta["name"]);
            println!("subscriber_count: {}", meta["subscriber_count"]);
            println!("video_count:      {}", meta["video_count"]);
        }
        Err(e) => eprintln!("error: {e}"),
    }
}
