// cargo run --example smoke -- <video id or url> [max_height, default 1080]
// Prints the best 4K (or lower) stream URLs so you can test them before touching the UI.

fn main() {
    let mut args = std::env::args().skip(1);
    let input = args.next().unwrap_or_else(|| "dQw4w9WgXcQ".into());
    let max_h: u64 = args.next().and_then(|s| s.parse().ok()).unwrap_or(1080);

    let id = match ytcore::resolve(&input) {
        Ok(t) => t["Video"]["id"].as_str().map(str::to_owned).unwrap_or(input.clone()),
        Err(_) => input.clone(),
    };

    println!("== player {id} (max {max_h}p)");
    match ytcore::player(&id, max_h) {
        Err(e) => eprintln!("player error: {e}"),
        Ok(p) => {
            println!("available heights: {}", p["available_heights"]);
            for k in ["video", "audio", "muxed"] {
                let s = &p[k];
                if s.is_null() {
                    println!("{k}: none");
                } else {
                    println!(
                        "{k}: {}x{} codec={} mime={}\n  {}",
                        s["width"], s["height"], s["codec"], s["mime"], s["url"]
                    );
                }
            }
        }
    }

    println!("== sponsorblock");
    match ytcore::sponsorblock(&id, None) {
        Ok(v) => println!("{} segment(s)", v.as_array().map(|a| a.len()).unwrap_or(0)),
        Err(e) => eprintln!("sponsorblock error: {e}"),
    }

    println!("== search 'windows 11'");
    match ytcore::search("windows 11") {
        Ok(v) => println!("{} items", v["items"].as_array().map(|a| a.len()).unwrap_or(0)),
        Err(e) => eprintln!("search error: {e}"),
    }
}
