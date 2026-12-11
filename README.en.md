<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/svg/dark-mode/vetra-logo-horizontal.svg">
    <img alt="Vetra" src="assets/brand/svg/light-mode/vetra-logo-horizontal-light.svg" width="420">
  </picture>
</p>

<p align="center"><a href="README.md">Türkçe</a> · <b>English</b></p>

<p align="center">
  <a href="https://github.com/Erne16/vetra/releases/latest"><strong>⬇️ Download Vetra (Latest — Windows 64-bit)</strong></a>
  <br>
  <a href="https://github.com/Erne16/vetra/releases/download/v0.6.2/Vetra-Kurulum-0.6.2.exe">Installer (.exe)</a> ·
  <a href="https://github.com/Erne16/vetra/releases/download/v0.6.2/Vetra-Tasinabilir-0.6.2.zip">Portable (.zip)</a> ·
  <a href="https://github.com/Erne16/vetra/releases">All Releases</a>
</p>

# Vetra

An **open-source, Chromium-based Windows browser** that puts privacy and user control first.
Search goes to Google (or the engine you pick); everything else (the interface, privacy, password and data management) is written in this project.

> **Status: alpha (0.6.2).** Ready for daily use, but still young. Please read "Known limitations".

## Why?

No hidden behaviour: no crypto, no ads, no paid add-ons, no telemetry, no referral codes rewriting your addresses.
Every feature has an on/off switch, and the settings page says exactly what the browser connects to.

## Features

| Area | What it does |
|---|---|
| **Browsing** | Tabs (pin, mute, duplicate), address bar suggestions (bookmarks, history and optional search engine suggestions), find in page, downloads panel, bookmarks, history, picture-in-picture, page screenshots, translation (Google Translate, only on request) |
| **Protection** | Ad and tracker blocking (EasyList / EasyPrivacy, updated automatically), HTTPS upgrade, tracking-parameter removal, strict tracking prevention, per-site protection toggle, risky download warnings |
| **Network log and Absolute Silence Mode** | Every outbound request Vetra's own code makes (filter lists, icons, suggestions, translation) is listed under Settings > Network log. With Silence Mode on, nothing connects unless you press a button. Only Vetra's own requests: the sites you visit and the web engine's own connections are not shown |
| **Tabs and workspace** | Tab drag-and-drop (drop outside to open a new window), vertical tabs, split screen (two tabs side by side), command palette (`Ctrl+K`), bookmarks bar (`Ctrl+Shift+B`) with HTML import/export, per-site zoom, reader mode |
| **Isolated tabs** | Disposable tabs (a separate profile deleted on close) and container tabs (persistent separate profiles such as Work or Banking). Privacy x-ray shows which third parties a page contacted and can make the browser forget a site |
| **Verification codes** | TOTP (two-step verification) codes in the password vault; verified against the RFC 6238 test vectors |
| **Updates** | "Check for updates" connects only when you press it; nothing is run until the release file's ECDSA signature and SHA-256 are verified (see `docs/RELEASING.md`) |
| **Language** | Turkish and English interface (Settings > Appearance > Language) |
| **Private window** | Temporary, separate, in-memory profile; nothing written to history, deleted on close |
| **Password manager** | Serverless, account-free local vault (AES-256-GCM). Opens with your Windows PIN by default; an optional master password (Argon2id) can be added or removed at any time. Saving, filling on the exact same site, auto-lock, password generator, Chrome/Edge/Firefox CSV import, encrypted backup |
| **Cookie vault** (optional) | On exit, cookies are saved encrypted with AES-256-GCM (`cookies.vetra`) using a key bound to your Windows account and cleared from the browser profile; restored automatically at startup without a password prompt. `localStorage`, `IndexedDB`, and extensions are preserved so your signed-in sessions stay intact. Saving is durable and backed up; a damaged or unreadable file is never overwritten |
| **Appearance** | Dark / night / light theme, accent colour (colour picker), animations, choose which toolbar buttons are shown |
| **New tab page** | Your own photo or a solid background, site shortcuts (with the site's own icon or an image you choose), most visited sites |
| **Extensions** | Install from a Chrome Web Store link or from a folder |
| **Performance** | Sleeping tabs, low-memory mode for background tabs |
| **Other** | Remembers tabs and window size, can be the default browser, installer / uninstaller |

## Privacy: what exactly happens?

**Vetra's own code never sends personal data anywhere.** No telemetry, no accounts, no crash reports. Connections are made to:

- The sites you visit, and your search engine when you search.
- If search suggestions are on: what you type in the address bar goes to the search engine (never in private windows; can be turned off).
- `easylist.to`: ad/tracker lists (on first run and weekly; can be turned off).
- Shortcut icons on the new tab page: fetched only from that site itself.
- Google Translate and the Chrome Web Store: only when you use them.

Your data stays on this computer, in `%LOCALAPPDATA%\Vetra`.

## Installation

👉 **[Download Latest Release (v0.6.2)](https://github.com/Erne16/vetra/releases/latest)** — or direct file links:

- **[Vetra-Kurulum-0.6.2.exe](https://github.com/Erne16/vetra/releases/download/v0.6.2/Vetra-Kurulum-0.6.2.exe)** (installer): double-click and press "Install". To remove: Settings > Apps > Vetra.
- **[Vetra-Tasinabilir-0.6.2.zip](https://github.com/Erne16/vetra/releases/download/v0.6.2/Vetra-Tasinabilir-0.6.2.zip)** (portable): runs without installing; extract it and open `Vetra.exe`.
- Previous releases: [All Releases](https://github.com/Erne16/vetra/releases)

Requirements: Windows 10/11 (64-bit) and Microsoft Edge WebView2 Runtime (included with Windows 11).

## Building from source

```powershell
dotnet run --project src/Vetra
```

Single-file build:

```powershell
dotnet publish src/Vetra -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

Tests: `dotnet run --project tests/Vetra.Tests`

## Known limitations

- Windows only. The engine is Microsoft Edge WebView2; Microsoft ships its security updates, and Vetra cannot turn off the engine's own diagnostic connections.
- No DNS-over-HTTPS (WebView2 does not allow it). Not all third-party cookies are blocked.
- Extensions: ones that run inside pages work; the network rules of ad-blocking extensions are not applied by WebView2 (Vetra's own protection does that). Extension icons are not shown in the toolbar.
- Without Windows Hello (a security chip) on the PC, a vault opened with the Windows PIN is protected by your Windows account; adding a master password is stronger against malware running under the same account.
- The private window leaves no local traces, but it is not a VPN.

## License

[MIT](LICENSE)
