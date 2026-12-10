# Vetra

Gizliliğe ve kullanıcı kontrolüne öncelik veren, **açık kaynaklı, Chromium tabanlı Windows tarayıcısı**.
Arama Google (ya da seçtiğiniz motor) ile yapılır; geri kalan her şey (arayüz, gizlilik ve veri yönetimi) bu projede yazılmıştır.

> **Durum: alfa (0.4.0).** Günlük kullanıma aday, ama henüz genç bir proje. Aşağıdaki "Bilinen sınırlar" bölümünü okuyun.

## Neden?

Hiçbir gizli davranış yok: kripto, reklam, ücretli eklenti ya da zorla gelen servis yok; telemetri yok; yazdığınız adresi değiştiren referans kodu yok.
Her özelliğin bir açma/kapama anahtarı var ve tarayıcının neye bağlandığı ayarlar ekranında açıkça yazıyor.

## Özellikler

| Alan | Ne yapar |
|---|---|
| **Gezinme** | Sekmeler (site simgeli, çok sekmede daralır), adres çubuğu (adres/arama ayrımı, kilit/uyarı simgesi), yüklenme çubuğu, geri/ileri/yenile-durdur, yer imleri, geçmiş |
| **Arayüz** | Koyu, Windows 11 tarzı tema: vektör simgeler, koyu başlık çubuğu, yeni sekme sayfasında en çok gezilen siteler (yalnızca yerel geçmişten), gizli pencerede mor tonlu şerit |
| **HTTPS yükseltme** | `http://` adresleri `https://` olur. HTTPS açılmazsa sessizce HTTP'ye düşmez, açık bir uyarı sayfası gösterir |
| **Adres temizleme** | `utm_*`, `fbclid`, `gclid` vb. izleme parametrelerini siler; `google.com/url?q=…` yönlendirmelerini doğrudan hedefe çevirir |
| **Sıkı izleme koruması** | WebView2'nin bilinen izleyici listesine göre çerez ve depolama engellemesi |
| **Gizli pencere** | Her pencere geçici ve ayrı bir profille açılır, geçmişe yazılmaz, kapanınca silinir |
| **Çıkışta temizleme** | İsteğe bağlı: çerezler, site verileri, önbellek, geçmiş |
| **İndirme uyarısı** | Çalıştırılabilir dosyalar (`.exe`, `.msi`, `.ps1`, …) ve şifresiz (http) kaynaklar için indirmeden önce sorar |
| **Gizlilik panosu (🛡)** | Koruma ayarlarını tek yerden açıp kapatma ve site başına koruma kapatma |
| **Arama motoru** | Google (varsayılan), DuckDuckGo, Bing, Startpage ya da kendi adresiniz |

## Gizlilik: tam olarak ne olur?

**Bu uygulamanın kendi kodu hiçbir yere veri göndermez.** Telemetri, analiz, hesap ya da çökme raporu gönderimi yoktur.
Çökme günlüğü yalnızca yerelde tutulur.

Bağlantı kurulan yerler, hepsi sizin yaptığınız bir şeyin sonucudur:

- Gezdiğiniz siteler.
- Seçtiğiniz arama motoru, bir şey aradığınızda (sorgunuzu o motor görür).
- `easylist.to`: yalnızca ayarlarda **"Listeleri güncelle"** düğmesine bastığınızda.

**Sınırlar (dürüstçe):**

- Web motoru olarak **Microsoft Edge WebView2** kullanılır. Güvenlik güncellemelerini Microsoft getirir; motorun kendi tanılama ve güncelleme bağlantıları olabilir ve bu uygulama bunları kapatamaz.
- **DNS-over-HTTPS yok.** WebView2 bunu uygulamadan ayarlamaya izin vermiyor (denendi: komut satırı bayrakları etkisiz). Tek yol, tüm Edge'i etkileyen bir kayıt defteri politikası olurdu; bunu bilerek yapmıyoruz.
- **Üçüncü taraf çerezlerin tamamı engellenmez.** Yalnızca WebView2'nin bilinen izleyici listesindekiler engellenir ("sıkı izleme koruması").
- Gizli pencere yerel iz bırakmaz, ama internet sağlayıcınızdan ya da gezdiğiniz sitelerden gizlenmez. VPN değildir.

Verileriniz şurada durur: `%LOCALAPPDATA%\Vetra` (ayarlar, yer imleri, geçmiş, filtre listeleri, çökme günlüğü). Hepsi düz JSON/metin dosyasıdır.
Uygulama eski adıyla (`%LOCALAPPDATA%\Tarayici`) kaydedilmiş veriniz varsa, ilk açılışta onu yeni klasöre taşır; geçmişiniz, yer imleriniz ve ayarlarınız kaybolmaz.

## Kurulum ve çalıştırma

**Gereksinimler:** Windows 10/11, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (derlemek için) ya da .NET 8 Desktop Runtime (hazır paketi çalıştırmak için), Microsoft Edge WebView2 Runtime (Windows 11'de hazır gelir).

Kaynaktan çalıştırma:

```powershell
dotnet run --project src/Vetra
```

Dağıtım paketi üretme (zip + SHA256, `dist/` altına):

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

Varsayılan paket küçüktür (~0,5 MB) ama .NET 8 Desktop Runtime ister. Çalışma zamanını gömmek için `-SelfContained` ekleyin (derleme sırasında NuGet'ten çalışma zamanı paketlerini indirir, çıktı daha büyük olur).

Ortam değişkeni `VETRA_DATA` (eski adıyla `TARAYICI_DATA`) verilirse, veri klasörü olarak o kullanılır (testler gerçek verilerinize dokunmasın diye).
`VETRA_TRACE=1` verilirse, sayfa yüklenme süreleri yerel bir `trace.log` dosyasına yazılır (varsayılan kapalı, hiçbir yere gönderilmez).

Derleme çıktısı `src/Vetra/bin/Debug/net8.0-windows/Vetra.exe` olur.

## Testler

```powershell
dotnet run --project tests/Vetra.Tests
```

Paket gerektirmeyen, kendi kendine yeten bir test projesidir: adres temizleyici, adres çubuğu, arama motorları, ayarlar ve depolama (60 test; bozuk dosyalar ve garip girdiler dahil).
Testler geçici bir veri klasörü kullanır.

Arayüz akışları (gezinme, HTTPS yükseltme, gizli pencere, çıkışta temizleme, indirme uyarısı, ayarlar) ve yoğun sekme açıp kapama (45 sekme, bellek ve tutamaçlar dengede) Windows UI Automation ile elle ve otomatik denendi.

## Proje yapısı

```
src/Vetra/
  MainWindow.xaml(.cs)   Pencere, sekmeler, gezinme, koruma kancaları
  UrlCleaner.cs          İzleme parametresi ve yönlendirme temizleme
  Omnibox.cs             Adres / arama ayrımı
  SearchEngines.cs       Arama motorları
  Prefs.cs, Storage.cs   Ayarlar, yer imleri, geçmiş (yerel JSON)
  SettingsWindow, PrivacyWindow, ListWindow   Arayüz pencereleri
tests/Vetra.Tests/       Birim testleri
scripts/publish.ps1      Dağıtım paketi
```

## Bilinen sınırlar

- Yalnızca Windows. Web motoru WebView2 olduğu için Chromium'u kendimiz güncellemiyoruz (artı), ama tanılama bağlantılarını da yönetemiyoruz (eksi).
- Kapatılan sekmeyi geri açma, açılışta sekmeleri geri yükleme ve uzantı desteği yok.
- Kendi indirme yöneticisi yok; WebView2'nin varsayılanı kullanılır.
- Adres temizleme ve HTTPS yükseltme, bir form gönderimini (POST) yeniden başlatabilir. Nadir ama mümkün.
- Aynı anda iki tarayıcı süreci açarsanız geçmiş ve yer imi dosyalarına en son yazan kazanır.
- Yükleyici (kurulum sihirbazı) yok; zip paketi.

## Yol haritası

- Daha fazla kontrol için CEF'e (tam Chromium) geçiş: DNS-over-HTTPS, tam üçüncü taraf çerez engelleme, telemetri bağlantılarının kontrolü.
- Kurulum sihirbazı, oturum geri yükleme.

## Lisans

[MIT](LICENSE)
