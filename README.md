<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/svg/dark-mode/vetra-logo-horizontal.svg">
    <img alt="Vetra" src="assets/brand/svg/light-mode/vetra-logo-horizontal-light.svg" width="420">
  </picture>
</p>

<p align="center"><b>Türkçe</b> · <a href="README.en.md">English</a></p>

# Vetra

Gizliliğe ve kullanıcı kontrolüne öncelik veren, **açık kaynaklı, Chromium tabanlı Windows tarayıcısı**.
Arama Google (ya da seçtiğiniz motor) ile yapılır; geri kalan her şey (arayüz, gizlilik, şifre ve veri yönetimi) bu projede yazılmıştır.

> **Durum: alfa (0.6.1).** Günlük kullanıma aday, ama henüz genç bir proje. "Bilinen sınırlar" bölümünü okuyun.

## Neden?

Gizli davranış yok: kripto, reklam, ücretli eklenti, telemetri, adres değiştiren referans kodu yok.
Her özelliğin bir açma/kapama anahtarı var ve tarayıcının neye bağlandığı ayarlarda açıkça yazıyor.

## Özellikler

| Alan | Ne yapar |
|---|---|
| **Gezinme** | Sekmeler (sabitleme, sesi kapatma, çoğaltma), adres çubuğu önerileri (yer imi, geçmiş ve isteğe bağlı arama motoru önerileri), sayfada bul, indirme paneli, yer imleri, geçmiş, resim içinde resim, sayfa ekran görüntüsü, çeviri (Google Çeviri, yalnızca istenince) |
| **Koruma** | Reklam ve izleyici engelleme (EasyList / EasyPrivacy, kendiliğinden güncellenir), HTTPS yükseltme, adreslerden izleme parametresi temizleme, sıkı izleme koruması, site başına koruma kapatma, riskli indirme uyarısı |
| **Ağ günlüğü ve Mutlak Sessizlik Modu** | Vetra'nın kendi kodunun yaptığı her dış isteği (filtre listesi, simgeler, öneriler, çeviri) Ayarlar > Ağ günlüğü'nde görürsünüz. Sessizlik modu açıkken siz bir düğmeye basmadıkça hiçbir bağlantı kurulmaz. Yalnızca Vetra'nın kendi istekleri: gezdiğiniz siteler ve web motorunun kendi bağlantıları görünmez |
| **Sekmeler ve çalışma alanı** | Sekme sürükle-bırak (pencere dışına bırakınca yeni pencere), dikey sekmeler, bölünmüş ekran (iki sekme yan yana), komut paleti (`Ctrl+K`), yer imleri çubuğu (`Ctrl+Shift+B`) ve HTML içe/dışa aktarma, site başına yakınlaştırma, okuma modu |
| **Yalıtılmış sekmeler** | Tek kullanımlık sekme (kapanınca silinen ayrı profil) ve konteyner sekmeleri (İş, Banka gibi kalıcı ayrı profiller). Gizlilik röntgeni: sayfanın hangi üçüncü taraflara istek attığını gösterir, siteyi unutturur |
| **Doğrulama kodları** | Şifre kasasında TOTP (iki adımlı doğrulama) kodları; RFC 6238 test vektörleriyle doğrulanmıştır |
| **Güncelleme** | "Güncellemeleri denetle" yalnızca siz basınca bağlanır; sürüm dosyası ECDSA imzası ve SHA-256 ile doğrulanmadan hiçbir şey çalıştırılmaz (bkz. `docs/RELEASING.md`) |
| **Dil** | Arayüz Türkçe ve İngilizce (Ayarlar > Görünüm > Dil) |
| **Gizli pencere** | Geçici, ayrı ve bellekte tutulan profil; geçmişe yazılmaz, kapanınca silinir |
| **Şifre yöneticisi** | Sunucusuz, hesapsız, yerel kasa (AES-256-GCM). Varsayılan olarak Windows PIN'iyle açılır; isteğe bağlı ana parola (Argon2id) eklenip kaldırılabilir. Kaydetme, aynı sitede doldurma, otomatik kilit, parola üretici, Chrome/Edge/Firefox CSV içe aktarma, şifreli yedek |
| **Çerez kasası** (isteğe bağlı) | Çerezler diskte kalıcı olarak yalnızca şifreli saklanır; tarayıcı açıkken profil yalnızca bellekte tutulur (geçici oturum klasörü yalnızca mevcut kullanıcıya izinlidir ve kapanınca silinir). Kayıt dayanıklıdır: yedekli, yarım ya da bozuk dosyada geçerli çerezlerin üzerine yazılmaz; son yarım dakikaya kadar kayıp olabilir. **Sınır:** yalnızca çerezler saklanır; localStorage, IndexedDB, önbellek ve site izinleri her açılışta sıfırlanır |
| **Görünüm** | Koyu / gece / açık tema, vurgu rengi (renk seçici), animasyonlar, araç çubuğunda hangi düğmelerin görüneceği |
| **Ana sayfa** | Kendi fotoğrafınız ya da düz renk arka plan, site kısayolları (sitenin kendi simgesiyle ya da seçtiğiniz resimle), en çok gezilen siteler |
| **Uzantılar** | Chrome Web Mağazası bağlantısıyla ya da klasörden yükleme |
| **Performans** | Kullanılmayan sekmeleri uyutma, arka plan sekmelerinde düşük bellek modu |
| **Diğer** | Sekmeleri ve pencere boyutunu hatırlama, varsayılan tarayıcı olma, kurulum / kaldırma |

## Gizlilik: tam olarak ne olur?

**Vetra'nın kendi kodu hiçbir yere kişisel veri göndermez.** Telemetri, hesap ya da çökme raporu gönderimi yoktur. Bağlantı kurulan yerler:

- Gezdiğiniz siteler ve seçtiğiniz arama motoru (aradığınızda).
- Arama önerileri açıksa: adres çubuğuna yazdıklarınız arama motoruna (gizli pencerede hiç gönderilmez; ayarlardan kapatılabilir).
- `easylist.to`: reklam/izleyici listeleri (ilk açılışta ve haftada bir; kapatılabilir).
- Ana sayfa kısayollarının simgeleri: yalnızca o sitenin kendisinden.
- Google Çeviri ve Chrome Web Mağazası: yalnızca siz kullandığınızda.

Verileriniz yalnızca bu bilgisayarda, `%LOCALAPPDATA%\Vetra` klasöründedir.

## Kurulum

[Sürümler](https://github.com/Erne16/vetra/releases) sayfasından:

- **Vetra Kurulum.exe**: çift tıklayıp "Kur"a basın. Kaldırmak için: Ayarlar > Uygulamalar > Vetra.
- **Vetra Taşınabilir.zip**: kurmadan çalışır; çıkarıp `Vetra.exe`'yi açın.

Gereksinim: Windows 10/11 (64 bit) ve Microsoft Edge WebView2 Runtime (Windows 11'de hazır gelir).

## Kaynaktan derleme

```powershell
dotnet run --project src/Vetra
```

Tek dosyalık sürüm:

```powershell
dotnet publish src/Vetra -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

Testler: `dotnet run --project tests/Vetra.Tests`

## Bilinen sınırlar

- Yalnızca Windows. Web motoru Microsoft Edge WebView2'dir; güvenlik güncellemelerini Microsoft getirir, motorun kendi tanılama bağlantılarını Vetra kapatamaz.
- DNS-over-HTTPS yok (WebView2 izin vermiyor). Üçüncü taraf çerezlerin tamamı engellenmez.
- Uzantılar: sayfa içinde çalışanlar çalışır; reklam engelleyici uzantıların ağ kuralları WebView2'de uygulanmaz (bunu Vetra'nın kendi koruması yapar). Uzantı simgeleri araç çubuğunda görünmez.
- Bu bilgisayarda Windows Hello (güvenlik çipi) yoksa, Windows PIN'iyle açılan kasa Windows hesabınıza bağlı korumayla saklanır; aynı hesapta çalışan bir zararlı yazılıma karşı ana parola eklemek daha güçlüdür.
- Gizli pencere yerel iz bırakmaz, ama VPN değildir.

## Lisans

[MIT](LICENSE)
