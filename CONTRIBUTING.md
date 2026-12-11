# Contributing to FluentTube

Thank you for testing and contributing to **FluentTube**! Whether you are reporting bugs from early builds or submitting code to help push toward `v1.0.0`, please follow the guidelines below so we can keep the project fast, clean, and maintainable.

---

## 1. Reporting Bugs (For Testers)

Before opening a new issue, please check the [Issues](../../issues) tab to see if the bug has already been reported. When creating a bug report, please include:

- **App Version:** e.g., `v0.2.1`
- **Windows Version & Build:** e.g., `Windows 11 24H2 (Build 26100)`
- **Selected Region / Language:** If the issue involves feeds, search results, or playback streams.
- **Steps to Reproduce:** Short, clear steps to trigger the issue.
- **Logs / Screenshots:** Attach relevant logs from `%LOCALAPPDATA%\FluentTube` (if available) and screenshots for UI glitches.

---

## 2. Submitting Pull Requests (For Developers & Vibecoders)

AI-assisted contributions ("vibecoding") are completely welcome, provided the submitted code is tested locally and respects the project's architecture:

### Architecture Rules (Strict)
1. **Keep Core Logic in Rust (`ytcore`):** All YouTube API parsing, stream extraction, SponsorBlock filtering, authentication/cookie handling, and download logic **must** live inside the Rust backend (`ytcore`). Do not put network scraping or stream resolution logic in C#.
2. **Keep C# / WinUI 3 Focused on UI:** The WinUI 3 layer should only handle UI rendering, state binding, navigation, and calling into `ytcore` / `libmpv`.
3. **Preserve Portable Packaging:** Do not break the single-file portable build (`app\build-portable.ps1`) or alter `.pri` resource resolution behavior. Keep `libmpv-2.dll` and `ytcore.dll` copy rules intact.
4. **No Unsolicited `README.md` Edits:** Please do not modify `README.md` or release notes unless your PR specifically addresses documentation.

### Before Opening a PR
- **Build & Test Locally:** Verify both `cargo build --release` and `dotnet run -c Release -p:Platform=x64` compile cleanly without warnings or runtime crashes.
- **Small, Focused PRs:** Keep each Pull Request scoped to a single bug fix or feature so it is easy to review and merge.
- **Disclose AI Tools Used:** If your PR was largely generated using an AI coding agent, briefly mention the model/tool used in the PR description along with what you manually verified.

---

## 3. Feature Requests & Roadmap

Check the existing [Releases](../../releases) and open issues before proposing major features. If you plan to tackle a large feature (e.g., Downloader, Queue management, or UI enhancements), open a quick issue first to align on the design before writing code.