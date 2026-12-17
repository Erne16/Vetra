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
  <a href="https://github.com/Erne16/vetra/releases/download/v1.0.0/Vetra-1.0.0-win-x64.zip">Installer / Portable Bundle (.zip)</a> ·
  <a href="CHANGELOG.md">Changelog (1.0.0 Big Major)</a> ·
  <a href="https://github.com/Erne16/vetra/releases">All Releases</a>
</p>

# Vetra

An **open-source, independent Chromium (CEF)-based Windows browser** that puts privacy and user control first.
No Microsoft Edge WebView2 required; search goes to the engine you pick, while the interface, privacy engine, password vault, and data management are written entirely in this project.

> **Status: 1.0.0 — Big Major Release (Independent Chromium / CEF 158).** Microsoft Edge WebView2 has been completely removed; built-in DNS-over-HTTPS (DoH) and network-level 3rd-party cookie blocking are now included. See [CHANGELOG.md](CHANGELOG.md) for full details.

## Why?

No hidden behaviour: no crypto, no ads, no paid add-ons, no telemetry, no referral codes rewriting your addresses.
When launching independent Chromium (CEF), background networking, component updates, domain reliability, sync, and pings are disabled via startup flags; every feature has an on/off switch and Settings shows everything Vetra's own code connects to.

## Features

| Area | What it does |
|---|---|
| **Independent Engine & DoH** | Powered by **Chromium 158 (CEF)** with zero Microsoft Edge WebView2 dependency. **Built-in DNS-over-HTTPS (DoH)** (Cloudflare, Quad9, custom URL, or Off) is configured directly in Settings > Network & connections |
| **Protection** | Ad, tracker, cosmetic, and phishing filters (EasyList / EasyPrivacy, auto-updated), **network-level real 3rd-party cookie blocking**, HTTPS upgrade, tracking-parameter stripping, WebRTC local IP leak prevention, strict Referer, Force Dark, risky download warnings |
| **Network log & Absolute Silence Mode** | Every outbound request Vetra's own code makes (filter lists, icons, suggestions, translation) is listed under Settings > Network log. With Silence Mode on, nothing connects unless you explicitly press a button |
| **Browsing & productivity** | Tabs (pin, audio indicator & mute, duplicate, sleeping tabs), workspaces, vertical tabs, split screen (two tabs side by side), command palette (`Ctrl+K`), side web panels & quick notes, mouse gestures, reader mode, in-page translation, QR code generator, multi-connection fast downloads |
| **Isolated tabs** | Disposable tabs (separate profile deleted on close) and container tabs (persistent separate profiles such as Work or Banking). Privacy x-ray shows contacted third parties and clears cookies, HTTP cache, and DOM storage across origins |
| **Password & cookie vault** | Serverless local password vault (AES-256-GCM + Windows PIN / Argon2id), **TOTP (RFC 6238)** codes, password health & breach checks, optional DPAPI-encrypted **cookie vault** (`cookies.vetra`), encrypted folder sync, and stealer decoy files |
| **Appearance & new tab** | 30 preset themes, 8 layout/shape styles, 8 offline high-res wallpapers, custom photo support, site shortcuts, and customizable toolbar |
| **Extensions & scripts** | Install Chrome Web Store / Edge Add-ons / folder extensions (real Chromium extension IDs + **1-click restart**) plus per-site Userscripts |
| **Updates & language** | "Check for updates" connects only on demand; nothing installs until ECDSA P-256 signature and SHA-256 digest verification succeeds (`docs/RELEASING.md`). Full Turkish & English UI |

## Privacy: what exactly happens?

**Vetra's own code never sends personal data anywhere.** No telemetry, no accounts, no crash reports. Connections are made to:

- The sites you visit, your chosen DoH resolver (if enabled), and your search engine when you search.
- If search suggestions are on: what you type in the address bar goes to the search engine (never in private windows; can be turned off).
- `easylist.to`: ad/tracker lists (on first run and weekly; can be turned off).
- Shortcut icons on the new tab page: fetched only from that site itself.
- Google Translate, extension stores, and GitHub update checks: only when you trigger them.

Your data stays on this computer, in `%LOCALAPPDATA%\Vetra` (previous `VetraCef` / `Tarayici` folders are migrated automatically).

## Installation

👉 **[Download Latest Release (v1.0.0 — Big Major)](https://github.com/Erne16/vetra/releases/latest)**

- **[Vetra-Kurulum-1.0.0.exe](https://github.com/Erne16/vetra/releases/download/v1.0.0/Vetra-Kurulum-1.0.0.exe)**: one-click installer. Double-click and the setup window opens.
- **[Vetra-1.0.0-win-x64.zip](https://github.com/Erne16/vetra/releases/download/v1.0.0/Vetra-1.0.0-win-x64.zip)**: extract and run `Vetra.exe` directly (portable), or run `Vetra.exe --install` to install permanently into `%LOCALAPPDATA%\Programs\Vetra`. To uninstall: Settings > Apps > Vetra.
- Releases & changelog: [All Releases](https://github.com/Erne16/vetra/releases) · [CHANGELOG.md](CHANGELOG.md)

Requirements: Windows 10/11 (64-bit). **Microsoft Edge WebView2 Runtime is NOT required.**

## Building from source

```powershell
dotnet run --project src/Vetra
```

Self-contained CEF release bundle:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1 -SelfContained
```

Tests: `dotnet run --project tests/Vetra.Tests`

## Known limitations

- Windows only (64-bit).
- Because Chrome extensions load via `--load-extension` at startup, installing/toggling/removing an extension takes effect after clicking the built-in **"Restart now"** button. Ad & tracker blocking runs directly in Vetra's network engine.
- Without Windows Hello (a security chip) on the PC, a vault opened with the Windows PIN is protected by your Windows account; adding a master password is stronger against malware running under the same account.
- Private windows leave no local traces, but they are not a VPN.

## License

[MIT](LICENSE)
