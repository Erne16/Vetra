# Sürüm Geçmişi / Changelog

## [1.0.1]

### Eklenenler
- **Tek tık kurulum dosyası (`Vetra-Kurulum-1.0.1.exe`):** Çift tıklayınca paket geçici klasöre açılır ve Vetra'nın kendi kurulum penceresi başlar; ağa bağlanmaz. Taşınabilir `Vetra-1.0.1-win-x64.zip` paketi de sürümle birlikte yayınlanır. Sürüm iş akışı ikisini de üretir.

### Düzeltmeler
- **Uygulama içi güncelleme sınırı:** İndirme üst sınırı 250 MB idi, çok dosyalı CEF paketi (~274 MB) bunu aştığı için güncellemeler reddedilirdi. Sınır 700 MB yapıldı.

## [1.0.0] — Big Major Release (Bağımsız Chromium / CEF)

> **Büyük Mimari Geçiş:** Vetra, `1.0.0` sürümüyle birlikte Microsoft Edge WebView2 bağımlılığını tamamen geride bırakarak kendi bağımsız **Chromium Embedded Framework (CEF 158 / Chromium 158)** motoruna geçti. Eski `0.7.2` sürümündeki tüm özellikler %100 korundu; üzerine motor düzeyinde gizlilik, ağ kontrolü ve performans yetenekleri eklendi.

### Öne Çıkan Büyük Değişiklikler (0.7.2 → 1.0.0)

- **Sıfır Microsoft / Edge WebView2 Bağımlılığı:**
  - `Microsoft.Web.WebView2` projeden ve kurulum gereksinimlerinden tamamen kaldırıldı (`CefSharp.Wpf.HwndHost 158.0.70`, `Chromium 158`).
  - Motor düzeyinde gereksiz arka plan ağ bağlantıları, bileşen güncelleyici, alan adı güvenilirliği, eşitleme ve ping telemetrisi (`disable-background-networking`, `disable-component-update`, `disable-domain-reliability`, `disable-sync`, `no-pings`) başlatma bayraklarıyla kapatıldı.
- **Yerleşik DNS-over-HTTPS (DoH):**
  - *Ayarlar > Ağ ve bağlantı* altına **DNS-over-HTTPS** yönetimi eklendi: **Cloudflare (önerilen)**, **Quad9**, **Özel DoH adresi** (`https://...` doğrulamalı) veya **Kapalı**.
  - Chromium'un global `Local State` dosyasına (`dns_over_https`) doğrudan uygulanır.
- **Ağ Katmanında Gerçek 3. Taraf Çerez Engelleme:**
  - `VetraCefCookieAccessFilter` (`CanSendCookie` / `CanSaveCookie`) ve `profile.cookie_controls_mode` tercihi eklendi.
  - Sıkı izleme koruması açıkken tüm dış HTTP/HTTPS alt kaynak ve alt çerçeve isteklerinde 3. taraf çerez gönderimi ve kaydı C++/CEF ağ katmanında engellenir; 1. taraf alt alanlara ve site istisnalarına saygı gösterilir.
- **Tüm Kaynaklı Depolama ve HTTP Önbellek Temizliği:**
  - `VetraProfile.ClearBrowsingDataAsync` artık çerezler silinmeden önce aktif sayfa, mevcut çerez alan adları ve son gezinme geçmişinden kaynakları toplar; çerezler, HTTP disk önbelleği (`ClearHttpCache` + CDP) ve tüm kaynaklardaki DOM depolaması (`Storage.clearDataForOrigin`, `storageTypes = "all"`) eksiksiz temizlenir.
- **Chrome Uzantıları Deneyimi ve Tek Tıkla Yeniden Başlatma:**
  - `--load-extension` ile Chrome/Edge uzantı desteği ve `manifest.json` `"key"`/klasör yolu üzerinden gerçek Chromium 32 karakterlik uzantı kimliği (`ComputeExtensionId`) eklendi.
  - Mağaza çubuğu, araç çubuğu uzantı paneli ve *Ayarlar > Uzantılar* sayfasında uzantı ekleme, açma/kapama ve kaldırma sonrasında tek tıkla **"Şimdi yeniden başlat"** (`App.Restart` + `--restart-wait`) sunulur.
- **Çok Dosyalı CEF Kurulumcu ve İmzalı Güncelleyici:**
  - Kurulumcu (`Installer.cs`), tüm CEF çalışma zamanını (`libcef.dll`, `icudtl.dat`, `locales/`, alt süreçler) `%LOCALAPPDATA%\Programs\Vetra` klasörüne temiz biçimde kopyalar.
  - Uygulama içi imzalı güncelleyici (`Updater.cs` & `MainWindow.Update.cs`), ECDSA P-256 + SHA-256 doğrulamasının ardından çok dosyalı `Vetra-*.zip` sürümlerini indirip geçici klasöre açar ve `--install` ile günceller.
  - Önceki sürümlerdeki `%LOCALAPPDATA%\Vetra` kullanıcı verileri (ayarlar, şifre kasası, yer imleri, geçmiş, çerez kasası) ve varsa `VetraCef` / `Tarayici` verileri otomatik korunur ve taşınır.
- **WebView2 → CEF Motor Eşliği (0.7.2 Özelliklerinin Tamamı Korundu):**
  - Reklam, izleyici, kozmetik ve oltalama koruma motorları, HTTPS yükseltme, izleme parametresi temizliği, Mutlak Sessizlik Modu ve ağ günlüğü, WebRTC yerel IP sızıntısı engelleme, sıkı Referer ve parmak izi gürültüsü.
  - HTML5 medya sesi algılama (`IsDocumentPlayingAudio`), kullanıcı/klavye/fare yakınlaştırma senkronizasyonu (`ZoomFactorChanged`), sayfa içi çeviri, sekme önizleme yakalama, PDF yazdırma ve DevTools.
  - AES-256-GCM / Argon2id / DPAPI şifre kasası, TOTP (RFC 6238), şifreli çerez kasası (`cookies.vetra`), şifreli klasör eşitleme ve tuzak dosyalar (honeypot).
  - Konteyner ve tek kullanımlık sekmeler, uyuyan sekmeler, dikey sekmeler, bölünmüş ekran, çalışma alanları, sağ kenar panelleri ve hızlı notlar, Force Dark, QR kod, kullanıcı betikleri, çok bağlantılı hızlı indirme, 30 hazır tema / 8 düzen stili / 8 çevrimdışı duvar kağıdı ve tam Türkçe/İngilizce arayüz (`719/719`).

---

### English Summary (1.0.0 — Big Major Release)

- **Independent Chromium (CEF 158) Engine:** Replaced Microsoft Edge WebView2 with `CefSharp.Wpf.HwndHost 158.0.70` (`0` WebView2 dependencies). Background networking, component updates, domain reliability, sync, and pings are disabled via CEF startup flags.
- **Built-in DNS-over-HTTPS (DoH):** Cloudflare, Quad9, custom DoH URL, or Off configured in *Settings > Network & connections* and applied to Chromium `Local State`.
- **Network-Level 3rd-Party Cookie Blocking:** `VetraCefCookieAccessFilter` (`CanSendCookie` / `CanSaveCookie`) + `profile.cookie_controls_mode` enforces strict 3rd-party cookie blocking on subresources/subframes while respecting 1st-party subdomains and per-site exceptions.
- **Complete Data & Cache Clearing:** `ClearBrowsingDataAsync` clears cookies, HTTP disk cache (`ClearHttpCache` + CDP), and `Storage.clearDataForOrigin` (`storageTypes = "all"`) across current/cookie/history origins.
- **Extensions UX:** Added real Chromium `--load-extension` ID computation (`ComputeExtensionId`) and 1-click **"Restart now"** (`App.Restart`) across the store prompt, toolbar popup, and Settings.
- **Multi-File CEF Installer & Signed Zip Updater:** `Installer.cs` copies the full CEF runtime to `%LOCALAPPDATA%\Programs\Vetra` while preserving all `%LOCALAPPDATA%\Vetra` user data; `Updater.cs` supports ECDSA-P256 + SHA-256 verified `.zip` releases alongside `.exe`.
- **100% Feature Parity with 0.7.2:** All privacy, vault, tab, customization, download, and TR/EN localization (`719/719`) features carried over intact.

## [0.7.2] — 2026-12-16

- WebView2 tabanlı son alfa sürüm: WebRTC IP sızıntısı önleme, sıkı Referer, parmak izi koruması, yan paneller, çalışma alanları, kullanıcı betikleri, Force Dark, QR kod, çok bağlantılı indirmeler, 30 tema ve gömülü duvar kağıtları.
