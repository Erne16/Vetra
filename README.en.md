<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/svg/dark-mode/vetra-logo-horizontal.svg">
    <img alt="Vetra" src="assets/brand/svg/light-mode/vetra-logo-horizontal-light.svg" width="420">
  </picture>
</p>

<p align="center"><a href="README.md">Türkçe</a> · <b>English</b></p>

<p align="center">
  <a href="https://github.com/Erne16/vetra/releases/latest"><strong>Download Vetra (Windows 64-bit)</strong></a>
  <br>
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="https://github.com/Erne16/vetra/releases">All releases</a>
</p>

# Vetra

An **open-source, independent Chromium (CEF)-based Windows browser** that puts privacy and user control first.
No Microsoft Edge WebView2 required; search goes to the engine you pick, while the interface, privacy engine, password vault, and data management are written entirely in this project.

## Why?

No hidden behaviour: no crypto, no ads, no paid add-ons, no telemetry, no referral codes rewriting your addresses.
When launching independent Chromium (CEF), background networking, component updates, domain reliability, sync, and pings are disabled via startup flags; every feature has an on/off switch and Settings shows everything Vetra's own code connects to.

## Features

| Area | What it does |
|---|---|
| **Independent Engine & DoH** | Powered by **Chromium 158 (CEF)** with zero Microsoft Edge WebView2 dependency. **Built-in DNS-over-HTTPS (DoH)** (Cloudflare, Quad9, custom URL, or Off) is configured directly in Settings > Connection |
| **Protection** | Ad, tracker, cosmetic, and phishing filters (EasyList / EasyPrivacy, auto-updated), **network-level real 3rd-party cookie blocking**, HTTPS upgrade, tracking-parameter stripping, skipping in-between pages that only record your click, a different device trace for every site (canvas, audio, screen, fonts), WebRTC local IP leak prevention, strict Referer, Force Dark, risky download warnings |
| **Network log & Absolute Silence Mode** | Every outbound request Vetra's own code makes (filter lists, icons, suggestions, translation) is listed under Settings > Network log. With Silence Mode on, nothing connects unless you explicitly press a button; Vetra asks whether you want it on first launch |
| **All updates in one place** | Vetra, the ad and security lists, extensions and the protected video component are checked together from the shield |
| **Browsing & productivity** | Tabs (pin, audio indicator & mute, duplicate, sleeping tabs), workspaces, vertical tabs, split screen (two tabs side by side), command palette (`Ctrl+K`), side web panels & quick notes, mouse gestures, reader mode, in-page translation, QR code generator, multi-connection fast downloads |
| **Isolated tabs** | Tabs that leave no trace (deleted on close) and separate account tabs (such as Work or Banking, each with its own sign-ins). "Where did this page connect" shows contacted third parties and clears cookies, HTTP cache, and DOM storage across origins |
| **Password & cookie vault** | Can be turned off with one switch if you use another password app. Serverless local password vault (AES-256-GCM + Windows PIN / Argon2id), **TOTP (RFC 6238)** codes, password health & breach checks, optional DPAPI-encrypted **cookie vault** (`cookies.vetra`), encrypted folder sync, and stealer decoy files |
| **Appearance & new tab** | 30 preset themes, 8 layout/shape styles, 8 offline high-res wallpapers, custom photo support, customizing right on the page or in Settings > Home with a live preview (ready layouts, a new view every day, drag to reorder), optional boxes (to-do, notes, calendar, weather, countdown, focus time, recently closed, reading list), site shortcuts, and customizable toolbar |
| **Extensions & scripts** | Install Chrome Web Store / Edge Add-ons / folder extensions (with real Chromium extension IDs); adding, toggling, and removing them works **without a restart**. Per-site userscripts are supported too |
| **Updates & language** | New versions are downloaded in the background and installed when you confirm or when Vetra closes; you can choose "notify only" or "off". Nothing installs until the ECDSA P-256 signature and SHA-256 digest are verified (`docs/RELEASING.md`). Full Turkish & English UI |

## Privacy: what exactly happens?

**Vetra's own code never sends personal data anywhere.** No telemetry, no accounts, no crash reports. Connections are made to:

- Vetra's own requests also go through your chosen DoH resolver and proxy.
- The sites you visit, your chosen DoH resolver (if enabled), and your search engine when you search.
- If search suggestions are on: what you type in the address bar goes to the search engine (never in private windows; can be turned off).
- `easylist.to`, `filters.adtidy.org`, `secure.fanboy.co.nz`, and `phishing.army`: ad, tracker, and phishing lists (after the silence mode question on first run, and weekly; can be turned off).
- `clients2.google.com` and the Google download servers it redirects to: the list of revoked security certificates (once a day; same setting turns it off). Its signature is checked before use.
- `update.googleapis.com` and the Google download servers it points to: only if you turn on "Protected video and music"; the Widevine module is downloaded and checked for updates weekly. Its signature is verified before it is installed.
- `accounts.google.com`: only while you are signed in to Google; the engine renews the session key (even without a Google tab). Needed to stay signed in.
- `api.pwnedpasswords.com`: only when you start a breached-password check; it receives the first 5 characters of the password's hash, never the password.
- Shortcut icons on the new tab page: fetched only from that site itself.
- Site icons in the password list: only when you press "Get icons", from those sites themselves. They are stored locked together with your passwords.
- `geocoding-api.open-meteo.com` and `api.open-meteo.com`: only if you turn on the weather box on the new tab page and press its button; the name and approximate location of the city you typed are sent. Data: [Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0).
- `github.com`: update checks (at most every 12 hours; can be turned off). Never automatic in Absolute Silence Mode or private windows.
- Google Translate: only when you use it.
- Extension stores (`clients2.google.com`, `edge.microsoft.com`): when you add an extension, and once a day to look for new versions if you have extensions from a store; the store sees which ones are installed. Can be turned off in Settings > Extensions, and never happens in Absolute Silence Mode.
- Windows location service (Microsoft): only when you allow a site to see your location.

Your data stays on this computer, in `%LOCALAPPDATA%\Vetra` (previous `VetraCef` / `Tarayici` folders are migrated automatically).

## Installation

Get one of these from the [latest release page](https://github.com/Erne16/vetra/releases/latest):

- **`Vetra-Kurulum-….exe`**: one-click installer. Double-click it and press "Install".
- **`Vetra-…-win-x64.zip`**: portable. Extract it and run `Vetra.exe`.

To uninstall: Windows Settings > Apps > Vetra.

Requirements: Windows 10/11 (64-bit). No .NET or WebView2 runtime needed.

## Building from source

```powershell
dotnet run --project src/Vetra
```

Self-contained CEF release bundle:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1 -SelfContained
```

Tests: `dotnet run --project tests/Vetra.Tests`

**MP4 (H.264/AAC):** In released builds, Windows decodes MP4; the package contains no H.264/AAC decoder. The stock CEF package cannot do this, so MP4 videos do not play in a Vetra built from source. To build the same engine yourself, use the [Colab notebook](tools/ColabCef/Vetra-CEF-Derleme.ipynb) and install the resulting package with `scripts/use-engine.ps1`.

## Known limitations

- Windows only (64-bit).
- Protected content (Widevine DRM) is off by default; turn it on in Settings > General > Performance & media. Sites that only serve browsers approved by Google (such as Netflix) may still not work: Vetra has no such approval.
- MP4 (H.264) video is decoded on the GPU; it does not play while "Turn off hardware acceleration" is on.
- Without Windows Hello (a security chip) on the PC, a vault opened with the Windows PIN is protected by your Windows account; adding a master password is stronger against malware running under the same account.
- Private windows leave no local traces, but they are not a VPN.

## License

[MIT](LICENSE)
