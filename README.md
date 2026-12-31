<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/svg/dark-mode/vetra-logo-horizontal.svg">
    <img alt="Vetra" src="assets/brand/svg/light-mode/vetra-logo-horizontal-light.svg" width="420">
  </picture>
</p>

<p align="center"><b>Türkçe</b> · <a href="README.en.md">English</a></p>

<p align="center">
  <a href="https://github.com/Erne16/vetra/releases/latest"><strong>Vetra'yı indir (Windows 64 bit)</strong></a>
  <br>
  <a href="CHANGELOG.md">Sürüm notları</a> ·
  <a href="https://github.com/Erne16/vetra/releases">Tüm sürümler</a>
</p>

# Vetra

Gizliliğe ve kullanıcı kontrolüne öncelik veren, **açık kaynaklı, bağımsız Chromium (CEF) tabanlı Windows tarayıcısı**.
Microsoft Edge WebView2 gerektirmez; arama seçtiğiniz motorla yapılır, arayüz, gizlilik motoru, şifre ve veri yönetimi tamamen bu projede yazılmıştır.

## Neden?

Gizli davranış yok: kripto, reklam, ücretli eklenti, telemetri, adres değiştiren referans kodu yok.
Bağımsız Chromium (CEF) başlatılırken bileşen güncelleme, eşitleme, arka plan ağı ve ping servisleri kapalı tutulur; her özelliğin bir açma/kapama anahtarı vardır ve tarayıcının kendi kodunun neye bağlandığı ayarlarda açıkça listelenir.

## Özellikler

| Alan | Ne yapar |
|---|---|
| **Bağımsız Motor & DoH** | **Chromium 158 (CEF)** ile Microsoft Edge WebView2 olmadan çalışır. **Yerleşik DNS-over-HTTPS (DoH)** (Cloudflare, Quad9, özel DoH adresi veya kapalı) doğrudan Ayarlar > Bağlantı içinden yönetilir |
| **Koruma** | Reklam, izleyici, kozmetik ve oltalama filtreleri (EasyList / EasyPrivacy, kendiliğinden güncellenir), **ağ katmanında gerçek 3. taraf çerez engelleme**, HTTPS yükseltme, izleme parametresi temizleme, tıklamayı kaydeden ara sayfaları atlama, her siteye farklı cihaz izi (tuval, ses, ekran, yazı tipleri), WebRTC yerel IP sızıntısı önleme, sıkı Referer, Force Dark, riskli indirme uyarısı |
| **Ağ günlüğü ve Mutlak Sessizlik Modu** | Vetra'nın kendi kodunun yaptığı her dış isteği (filtre listesi, simgeler, öneriler, çeviri) Ayarlar > Ağ günlüğü'nde görürsünüz. Sessizlik modu açıkken siz bir düğmeye basmadıkça hiçbir bağlantı kurulmaz; ilk açılışta isteyip istemediğiniz sorulur |
| **Güncellemeler tek yerde** | Vetra, reklam ve güvenlik listeleri, uzantılar ve korumalı video parçası kalkandan birlikte denetlenir |
| **Gezinme ve üretkenlik** | Sekmeler (sabitleme, ses göstergesi ve kapatma, çoğaltma, uyuyan sekmeler), çalışma alanları, dikey sekmeler, bölünmüş ekran (iki sekme yan yana), komut paleti (`Ctrl+K`), yan web panelleri ve hızlı notlar, fare hareketleri, okuma modu, sayfa içi çeviri, QR kod oluşturucu, çok bağlantılı hızlı indirme |
| **Yalıtılmış sekmeler** | İz bırakmayan sekme (kapanınca silinir) ve ayrı hesap sekmeleri (İş, Banka gibi, her biri kendi girişleriyle). "Bu sayfa nerelere bağlandı": sayfanın hangi üçüncü taraflara istek attığını gösterir, tüm kaynaklı depolamayla birlikte siteyi unutturur |
| **Şifre ve çerez kasası** | Başka bir şifre uygulaması kullanıyorsanız tek anahtarla kapatılabilir. Sunucusuz yerel şifre kasası (AES-256-GCM + Windows PIN / Argon2id), **TOTP (RFC 6238)** doğrulama kodları, şifre sağlığı/sızıntı denetimi, isteğe bağlı DPAPI şifreli **çerez kasası** (`cookies.vetra`), şifreli klasör eşitleme ve stealer tuzak dosyaları |
| **Görünüm ve ana sayfa** | 30 hazır tema, 8 pencere/sekme düzen stili, 8 çevrimdışı yüksek çözünürlüklü duvar kağıdı, kendi fotoğrafınız, hem sayfanın içinden hem Ayarlar > Ana sayfa'dan canlı önizlemeyle özelleştirme (hazır düzenler, her gün değişen manzara, sürükleyip sıralama), isteğe bağlı kutular (yapılacaklar, notlar, takvim, hava durumu, geri sayım, odak süresi, son kapatılanlar, okuma listesi), site kısayolları ve özelleştirilebilir araç çubuğu |
| **Uzantılar ve betikler** | Chrome Web Mağazası / Edge Eklentileri / klasörden uzantı yükleme (gerçek Chromium kimliğiyle); ekleme, açma/kapatma ve kaldırma **yeniden başlatmadan** uygulanır. Ayrıca site bazlı kullanıcı betikleri (Userscripts) |
| **Güncelleme ve dil** | Yeni sürüm arka planda indirilir, siz onaylayınca ya da Vetra kapanırken kurulur; "yalnızca bildir" ya da "kapalı" seçilebilir. ECDSA P-256 imzası ve SHA-256 doğrulanmadan hiçbir sürüm kurulmaz (`docs/RELEASING.md`). Tam Türkçe ve İngilizce arayüz |

## Gizlilik: tam olarak ne olur?

**Vetra'nın kendi kodu hiçbir yere kişisel veri göndermez.** Telemetri, hesap ya da çökme raporu gönderimi yoktur. Bağlantı kurulan yerler:

- Vetra'nın kendi istekleri de seçtiğiniz DoH çözümleyicisinden ve vekil sunucudan geçer.
- Gezdiğiniz siteler, seçtiğiniz DoH çözümleyicisi (varsa) ve seçtiğiniz arama motoru (aradığınızda).
- Arama önerileri açıksa: adres çubuğuna yazdıklarınız arama motoruna (gizli pencerede hiç gönderilmez; ayarlardan kapatılabilir).
- `easylist.to`, `filters.adtidy.org`, `secure.fanboy.co.nz` ve `phishing.army`: reklam, izleyici ve oltalama listeleri (ilk açılıştaki sessizlik modu sorusundan sonra ve haftada bir; kapatılabilir).
- `clients2.google.com` ve yönlendirdiği Google indirme sunucuları: iptal edilmiş güvenlik sertifikalarının listesi (günde bir; aynı ayardan kapatılabilir). İmzası denetlenmeden kullanılmaz.
- `update.googleapis.com` ve yönlendirdiği Google indirme sunucuları: yalnızca "Korumalı video ve müzik" ayarını açarsanız; Widevine parçası indirilir, haftada bir yenisine bakılır. İmzası denetlenmeden kurulmaz.
- `accounts.google.com`: yalnızca Google hesabınız açıkken; motor oturum anahtarını yeniler (Google sekmesi olmasa da). Hesabın kapanmaması için gereklidir.
- `api.pwnedpasswords.com`: yalnızca siz sızan şifre kontrolünü başlatınca; şifre değil, özetinin ilk 5 karakteri gider.
- Ana sayfa kısayollarının simgeleri: yalnızca o sitenin kendisinden.
- Şifre listesindeki site simgeleri: yalnızca "simgesini getir"e bastığınızda, o sitelerin kendisinden. Simgeler şifrelerle birlikte kilitli saklanır.
- `geocoding-api.open-meteo.com` ve `api.open-meteo.com`: yalnızca ana sayfadaki hava durumu kutusunu açıp düğmesine bastığınızda; yazdığınız şehrin adı ve yaklaşık konumu gider. Veri: [Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0).
- `github.com`: güncelleme denetimi (en sık 12 saatte bir; kapatılabilir). Mutlak Sessizlik Modu'nda ve gizli pencerede kendiliğinden yapılmaz.
- Google Çeviri: yalnızca siz kullandığınızda.
- Uzantı mağazaları (`clients2.google.com`, `edge.microsoft.com`): uzantı eklerken ve mağazadan yüklenmiş uzantınız varsa günde bir kez yeni sürüm için; mağaza hangi uzantıların yüklü olduğunu görür. Ayarlar > Uzantılar'dan kapatılabilir, Mutlak Sessizlik Modu'nda yapılmaz.
- Windows konum hizmeti (Microsoft): yalnızca bir siteye konum izni verdiğinizde.

Verileriniz yalnızca bu bilgisayarda, `%LOCALAPPDATA%\Vetra` klasöründedir (önceki `VetraCef` / `Tarayici` verileri otomatik taşınır).

## Kurulum

[Son sürüm sayfasından](https://github.com/Erne16/vetra/releases/latest) birini indirin:

- **`Vetra-Kurulum-….exe`**: tek tık kurulum. Çift tıklayın, açılan pencerede "Kur"a basın.
- **`Vetra-…-win-x64.zip`**: kurmadan kullanım. ZIP'i açıp `Vetra.exe`'yi çalıştırın.

Kaldırmak için: Windows Ayarları > Uygulamalar > Vetra.

Gereksinim: Windows 10/11 (64 bit). .NET ya da WebView2 kurmanız gerekmez.

## Kaynaktan derleme

```powershell
dotnet run --project src/Vetra
```

Bağımsız (self-contained) CEF yayın paketi:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1 -SelfContained
```

Testler: `dotnet run --project tests/Vetra.Tests`

**MP4 (H.264/AAC):** Yayımlanan Vetra'da MP4'ü Windows çözer; pakette H.264/AAC çözücüsü yoktur. Hazır CEF paketi bunu yapamaz, bu yüzden kaynaktan derlenen Vetra'da MP4 videolar açılmaz. Aynı motoru kendiniz derlemek için [Colab defterini](tools/ColabCef/Vetra-CEF-Derleme.ipynb) kullanabilir, çıkan paketi `scripts/use-engine.ps1` ile yerleştirebilirsiniz.

## Bilinen sınırlar

- Yalnızca Windows (64 bit) desteklenir.
- Korumalı içerik (Widevine DRM) varsayılan kapalıdır; Ayarlar > Genel > Performans ve medya bölümünden açılır. Yayını yalnızca Google'ın onayladığı tarayıcılara veren siteler (ör. Netflix) yine çalışmayabilir: Vetra'nın böyle bir onayı yoktur.
- MP4 (H.264) video ekran kartıyla çözülür; "Donanım ivmesini kapat" açıkken oynamaz.
- Bu bilgisayarda Windows Hello (güvenlik çipi) yoksa, Windows PIN'iyle açılan kasa Windows hesabınıza bağlı korumayla saklanır; aynı hesapta çalışan bir zararlı yazılıma karşı ana parola eklemek daha güçlüdür.
- Gizli pencere yerel iz bırakmaz, ama VPN değildir.

## Lisans

[MIT](LICENSE)
