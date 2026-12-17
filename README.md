<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/svg/dark-mode/vetra-logo-horizontal.svg">
    <img alt="Vetra" src="assets/brand/svg/light-mode/vetra-logo-horizontal-light.svg" width="420">
  </picture>
</p>

<p align="center"><b>Türkçe</b> · <a href="README.en.md">English</a></p>

<p align="center">
  <a href="https://github.com/Erne16/vetra/releases/latest"><strong>⬇️ Vetra'yı İndir (Son Sürüm — Windows 64-bit)</strong></a>
  <br>
  <a href="https://github.com/Erne16/vetra/releases/download/v1.0.0/Vetra-1.0.0-win-x64.zip">Kurulum / Taşınabilir Paket (.zip)</a> ·
  <a href="CHANGELOG.md">Sürüm Notları (1.0.0 Big Major)</a> ·
  <a href="https://github.com/Erne16/vetra/releases">Tüm Sürümler</a>
</p>

# Vetra

Gizliliğe ve kullanıcı kontrolüne öncelik veren, **açık kaynaklı, bağımsız Chromium (CEF) tabanlı Windows tarayıcısı**.
Microsoft Edge WebView2 gerektirmez; arama seçtiğiniz motorla yapılır, arayüz, gizlilik motoru, şifre ve veri yönetimi tamamen bu projede yazılmıştır.

> **Durum: 1.0.0 — Big Major Release (Bağımsız Chromium / CEF 158).** Microsoft Edge WebView2 tamamen kaldırıldı; yerleşik DNS-over-HTTPS (DoH) ve ağ katmanında gerçek 3. taraf çerez engelleme eklendi. Tüm değişiklikler için [CHANGELOG.md](CHANGELOG.md) dosyasına bakın.

## Neden?

Gizli davranış yok: kripto, reklam, ücretli eklenti, telemetri, adres değiştiren referans kodu yok.
Bağımsız Chromium (CEF) başlatılırken bileşen güncelleme, eşitleme, arka plan ağı ve ping servisleri kapalı tutulur; her özelliğin bir açma/kapama anahtarı vardır ve tarayıcının kendi kodunun neye bağlandığı ayarlarda açıkça listelenir.

## Özellikler

| Alan | Ne yapar |
|---|---|
| **Bağımsız Motor & DoH** | **Chromium 158 (CEF)** ile Microsoft Edge WebView2 olmadan çalışır. **Yerleşik DNS-over-HTTPS (DoH)** (Cloudflare, Quad9, özel DoH adresi veya kapalı) doğrudan Ayarlar > Ağ ve bağlantı içinden yönetilir |
| **Koruma** | Reklam, izleyici, kozmetik ve oltalama filtreleri (EasyList / EasyPrivacy, kendiliğinden güncellenir), **ağ katmanında gerçek 3. taraf çerez engelleme**, HTTPS yükseltme, izleme parametresi temizleme, WebRTC yerel IP sızıntısı önleme, sıkı Referer, Force Dark, riskli indirme uyarısı |
| **Ağ günlüğü ve Mutlak Sessizlik Modu** | Vetra'nın kendi kodunun yaptığı her dış isteği (filtre listesi, simgeler, öneriler, çeviri) Ayarlar > Ağ günlüğü'nde görürsünüz. Sessizlik modu açıkken siz bir düğmeye basmadıkça hiçbir bağlantı kurulmaz |
| **Gezinme ve üretkenlik** | Sekmeler (sabitleme, ses göstergesi ve kapatma, çoğaltma, uyuyan sekmeler), çalışma alanları, dikey sekmeler, bölünmüş ekran (iki sekme yan yana), komut paleti (`Ctrl+K`), yan web panelleri ve hızlı notlar, fare hareketleri, okuma modu, sayfa içi çeviri, QR kod oluşturucu, çok bağlantılı hızlı indirme |
| **Yalıtılmış sekmeler** | Tek kullanımlık sekme (kapanınca silinen ayrı profil) ve konteyner sekmeleri (İş, Banka gibi kalıcı ayrı profiller). Gizlilik röntgeni: sayfanın hangi üçüncü taraflara istek attığını gösterir, tüm kaynaklı depolamayla birlikte siteyi unutturur |
| **Şifre ve çerez kasası** | Sunucusuz yerel şifre kasası (AES-256-GCM + Windows PIN / Argon2id), **TOTP (RFC 6238)** doğrulama kodları, şifre sağlığı/sızıntı denetimi, isteğe bağlı DPAPI şifreli **çerez kasası** (`cookies.vetra`), şifreli klasör eşitleme ve stealer tuzak dosyaları |
| **Görünüm ve ana sayfa** | 30 hazır tema, 8 pencere/sekme düzen stili, 8 çevrimdışı yüksek çözünürlüklü duvar kağıdı, kendi fotoğrafınız, site kısayolları ve özelleştirilebilir araç çubuğu |
| **Uzantılar ve betikler** | Chrome Web Mağazası / Edge Eklentileri / klasörden uzantı yükleme (gerçek Chromium kimliği + **tek tıkla yeniden başlatma**) ve site bazlı kullanıcı betikleri (Userscripts) |
| **Güncelleme ve dil** | "Güncellemeleri denetle" yalnızca siz basınca bağlanır; ECDSA P-256 imzası ve SHA-256 doğrulanmadan hiçbir sürüm kurulmaz (`docs/RELEASING.md`). Tam Türkçe ve İngilizce arayüz |

## Gizlilik: tam olarak ne olur?

**Vetra'nın kendi kodu hiçbir yere kişisel veri göndermez.** Telemetri, hesap ya da çökme raporu gönderimi yoktur. Bağlantı kurulan yerler:

- Gezdiğiniz siteler, seçtiğiniz DoH çözümleyicisi (varsa) ve seçtiğiniz arama motoru (aradığınızda).
- Arama önerileri açıksa: adres çubuğuna yazdıklarınız arama motoruna (gizli pencerede hiç gönderilmez; ayarlardan kapatılabilir).
- `easylist.to`: reklam/izleyici listeleri (ilk açılışta ve haftada bir; kapatılabilir).
- Ana sayfa kısayollarının simgeleri: yalnızca o sitenin kendisinden.
- Google Çeviri, Chrome Web Mağazası ve GitHub güncelleme denetimi: yalnızca siz tetiklediğinizde.

Verileriniz yalnızca bu bilgisayarda, `%LOCALAPPDATA%\Vetra` klasöründedir (önceki `VetraCef` / `Tarayici` verileri otomatik taşınır).

## Kurulum

👉 **[Son Sürümü İndir (v1.0.0 — Big Major)](https://github.com/Erne16/vetra/releases/latest)**

- **[Vetra-Kurulum-1.0.0.exe](https://github.com/Erne16/vetra/releases/download/v1.0.0/Vetra-Kurulum-1.0.0.exe)**: tek tık kurulum. Çift tıklayın, kurulum penceresi açılır.
- **[Vetra-1.0.0-win-x64.zip](https://github.com/Erne16/vetra/releases/download/v1.0.0/Vetra-1.0.0-win-x64.zip)**: ZIP'i açıp doğrudan `Vetra.exe`'yi çalıştırabilir (taşınabilir) ya da `Vetra.exe --install` komutuyla `%LOCALAPPDATA%\Programs\Vetra` altına kalıcı kurabilirsiniz. Kaldırmak için: Ayarlar > Uygulamalar > Vetra.
- Tüm sürümler ve değişiklik günlüğü: [Tüm Sürümler](https://github.com/Erne16/vetra/releases) · [CHANGELOG.md](CHANGELOG.md)

Gereksinim: Windows 10/11 (64-bit). **Microsoft Edge WebView2 Runtime gerekmez.**

## Kaynaktan derleme

```powershell
dotnet run --project src/Vetra
```

Bağımsız (self-contained) CEF yayın paketi:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1 -SelfContained
```

Testler: `dotnet run --project tests/Vetra.Tests`

## Bilinen sınırlar

- Yalnızca Windows (64-bit) desteklenir.
- Chrome uzantıları açılışta `--load-extension` ile yüklendiği için yeni uzantı ekleme/kapatma/kaldırma işlemleri sunulan **"Şimdi yeniden başlat"** düğmesinden sonra geçerli olur. Reklam/izleyici engellemesi ağ katmanında doğrudan Vetra tarafından yapılır.
- Bu bilgisayarda Windows Hello (güvenlik çipi) yoksa, Windows PIN'iyle açılan kasa Windows hesabınıza bağlı korumayla saklanır; aynı hesapta çalışan bir zararlı yazılıma karşı ana parola eklemek daha güçlüdür.
- Gizli pencere yerel iz bırakmaz, ama VPN değildir.

## Lisans

[MIT](LICENSE)
