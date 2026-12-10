# Vetra

Gizliliğe ve kullanıcı kontrolüne öncelik veren, **açık kaynaklı, Chromium tabanlı Windows tarayıcısı**.
Arama Google (ya da seçtiğiniz motor) ile yapılır; geri kalan her şey (arayüz, engelleme, gizlilik ve veri yönetimi) bu projede yazılmıştır.

> **Durum: alfa (0.4.0).** Günlük kullanıma aday, ama henüz genç bir proje. Aşağıdaki "Bilinen sınırlar" bölümünü okuyun.

## Neden?

Hiçbir gizli davranış yok: kripto, reklam, ücretli eklenti ya da zorla gelen servis yok; telemetri yok; yazdığınız adresi değiştiren referans kodu yok.
Her özelliğin bir açma/kapama anahtarı var ve tarayıcının neye bağlandığı ayarlar ekranında açıkça yazıyor.

## Özellikler

| Alan | Ne yapar |
|---|---|
| **Gezinme** | Sekmeler (site simgeli, çok sekmede daralır), adres çubuğu (adres/arama ayrımı, kilit/uyarı simgesi), yüklenme çubuğu, geri/ileri/yenile-durdur, yer imleri, geçmiş, klavye kısayolları (sayfa içindeyken de çalışır) |
| **Arayüz** | Koyu, Windows 11 tarzı tema: vektör simgeler, koyu başlık çubuğu, yeni sekme sayfasında en çok gezilen siteler (yalnızca yerel geçmişten), gizli pencerede mor tonlu şerit |
| **Reklam ve izleyici engelleme** | EasyList söz dizimini işleyen kendi filtre motoru; yerleşik küçük bir başlangıç listesi; EasyList ve EasyPrivacy'yi isteğe bağlı indirme |
| **Kozmetik filtreleme** | EasyList'in `##` kurallarıyla, engellenen reklamların sayfada bıraktığı boş kutuları gizler. Seçiciler CSS'e gömüldüğü için sıkı doğrulanır (CSS enjeksiyonu denemeleri reddedilir). Sayfa başına yaklaşık 520 KB CSS, sayfada 4-10 ms |
| **HTTPS yükseltme** | `http://` adresleri `https://` olur. HTTPS açılmazsa sessizce HTTP'ye düşmez, açık bir uyarı sayfası gösterir |
| **Adres temizleme** | `utm_*`, `fbclid`, `gclid` vb. izleme parametrelerini siler; `google.com/url?q=…` yönlendirmelerini doğrudan hedefe çevirir |
| **Sıkı izleme koruması** | WebView2'nin bilinen izleyici listesine göre çerez ve depolama engellemesi |
| **Gizli pencere** | Her pencere geçici ve ayrı bir profille açılır, geçmişe yazılmaz, kapanınca silinir |
| **Çıkışta temizleme** | İsteğe bağlı: çerezler, site verileri, önbellek, geçmiş |
| **İndirme uyarısı** | Çalıştırılabilir dosyalar (`.exe`, `.msi`, `.ps1`, …) ve şifresiz (http) kaynaklar için indirmeden önce sorar |
| **Gizlilik panosu (🛡)** | Sayfanın yaptığı istek ve engellenen sayısı (düğmenin üstüne gelince), oturum boyunca en çok engellenen alanlar, site başına koruma kapatma |
| **Arama motoru** | Google (varsayılan), DuckDuckGo, Bing, Startpage ya da kendi adresiniz |

### Klavye kısayolları

| Kısayol | İşlev | Kısayol | İşlev |
|---|---|---|---|
| Ctrl+T | Yeni sekme | Ctrl+D | Yer imi ekle/kaldır |
| Ctrl+W | Sekmeyi kapat | Ctrl+Shift+O | Yer imleri |
| Ctrl+L / F6 | Adres çubuğuna git | Ctrl+H | Geçmiş |
| F5 / Ctrl+R | Yenile | Ctrl+Shift+N | Gizli pencere |
| Alt+← / Alt+→ | Geri / ileri | Ctrl+, | Ayarlar (⚙ düğmesi de açar) |
| Ctrl+Tab / Ctrl+Shift+Tab | Sonraki / önceki sekme | | |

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
`VETRA_TRACE=1` verilirse, sayfa yüklenme ve kozmetik filtre süreleri yerel bir `trace.log` dosyasına yazılır (varsayılan kapalı, hiçbir yere gönderilmez).

Derleme çıktısı `src/Vetra/bin/Debug/net8.0-windows/Vetra.exe` olur.

## Testler

```powershell
dotnet run --project tests/Vetra.Tests
```

Paket gerektirmeyen, kendi kendine yeten bir test projesidir: filtre motoru, adres temizleyici, adres çubuğu, arama motorları, ayarlar ve depolama (58 test; bozuk dosyalar, garip girdiler, CSS enjeksiyonu denemeleri ve hız dahil).
Testler geçici bir veri klasörü kullanır.

Ölçülen hız (geliştirici bilgisayarında): 60 bin kural ~40 ms'de yüklenir; 20 bin adres sorgusu ~40 ms sürer.

Arayüz akışları (gezinme, engelleme, HTTPS yükseltme, gizli pencere, çıkışta temizleme, indirme uyarısı, ayarlar) ve yoğun sekme açıp kapama (45 sekme, bellek ve tutamaçlar dengede) Windows UI Automation ile elle ve otomatik denendi.

## Reklam engelleme ölçümü

**9 Aralık 2026**, 12 gerçek sitenin ana sayfasında ölçüldü (EasyList `202612091305`, EasyPrivacy `202612091309`, listeler uygulamadaki "Listeleri güncelle" düğmesiyle indirildi). Her ölçüm taze bir profille, sayfa açıldıktan sonra 14 sn beklenerek, kaydırma, giriş ya da çerez onayı tıklaması yapılmadan alındı. Her yapılandırma iki kez ölçüldü (ikinci tur ters sırayla).

Ölçülen şey: **sayfanın ağa gönderebildiği istek sayısı** (sayfanın yapmaya çalıştığı istekler eksi engellenenler). Engellenen sayısı tek başına yanıltıcıdır: bir reklam yükleyicisini engellemek, onun zincirleme çağıracağı onlarca isteği de ortadan kaldırır.

| Yapılandırma | Ağa geçen istek (11 site, 2 tur ortalaması) | Taban çizgisine göre |
|---|---:|---:|
| **A** Engelleme kapalı (taban çizgisi) | 3707 | - |
| **B** Yalnızca yerleşik küçük liste | 1753 | %53 azalma |
| **C** EasyList + EasyPrivacy | 1142 | %69 azalma |
| **D** C + sıkı izleme koruması (varsayılan ayarlar) | 1157 (*) | %69 azalma |

Yalnızca haber/eğlence sitelerinde (wikipedia ve github hariç, 9 site): A 3593 → B 1639 (%54) → C 1033 (%71) → D 1048 (%71).

Siteye göre ağa geçen istek (2 tur ortalaması):

| Site | A | B | C | D |
|---|---:|---:|---:|---:|
| wikipedia.org | 8 | 8 | 8 | 8 |
| github.com | 106 | 106 | 101 | 101 |
| bbc.com | 172 | 162 | 113 | 111 |
| cnn.com | 496 | 284 | 98 | 98 |
| theguardian.com | 132 | 126 | 110 | 110 |
| dailymail.co.uk | 436 | 314 | 178 | 176 |
| imdb.com | 140 | 123 | 72 | 102 |
| hurriyet.com.tr | 535 | 173 | 124 | 84 |
| sabah.com.tr | 648 | 146 | 150 | 157 |
| milliyet.com.tr | 275 | 137 | 101 | 110 |
| sozcu.com.tr | 759 | 174 | 87 | 100 |

Ham veriler: [docs/benchmarks](docs/benchmarks). Aynı ölçümü yeniden yapmak için: [scripts/measure.ps1](scripts/measure.ps1).

**Bu sayılar neyi söylemez (dürüstçe):**

- İstek sayısıdır; veri miktarı (bayt), yüklenme süresi ya da gizlilik "puanı" değildir.
- Reklamlar açık artırmayla gelir, sayılar turdan tura oynar (aynı yapılandırmada toplam: A 3802/3616, B 1752/1752, C 1156/1131, D 1125/1188). Tek ölçümde %5-10 fark anlamsızdır.
- (*) D'de WebView2'nin kendi sıkı izleme koruması bazı istekleri bizim sayaçtan önce engeller; bunlar sayıma girmez. D'nin gerçek koruması tabloda göründüğünden biraz daha yüksek olabilir, ama bunu ölçemiyoruz.
- reddit.com tablodan çıkarıldı: ilk turlarda bot doğrulama duvarı çıktığı için sayfa gerçekten açılmadı.
- **Brave, Chrome ve diğer tarayıcılarla karşılaştırma yapılmadı.** Onların istek sayacına bu yöntemle erişemiyoruz; uydurma bir tablo koymuyoruz.
- EasyList Türkçe sitelerde zayıf: sabah.com.tr'de EasyList yerleşik listeye göre hiç iyileşme getirmedi. Türkçe siteler için ayrı bir liste gerekir.
- **Sayfa bozulması yalnızca iki sitede gözle kontrol edildi** (cnn.com, sozcu.com.tr): sayfalar okunabilir ve çalışıyor. Bu ölçüm kozmetik filtreleme eklenmeden önce yapıldı; sayılar ağ engellemesini gösterir, kozmetik filtre istek sayısını değiştirmez (aşağıya bakın).

## Proje yapısı

```
src/Vetra/
  MainWindow.xaml(.cs)   Pencere, sekmeler, gezinme, koruma kancaları
  FilterEngine.cs        EasyList söz dizimi filtre motoru
  UrlCleaner.cs          İzleme parametresi ve yönlendirme temizleme
  Omnibox.cs             Adres / arama ayrımı
  SearchEngines.cs       Arama motorları
  Prefs.cs, Storage.cs   Ayarlar, yer imleri, geçmiş (yerel JSON)
  ListUpdater.cs         İsteğe bağlı filtre listesi indirme
  SettingsWindow, PrivacyWindow, ListWindow   Arayüz pencereleri
tests/Vetra.Tests/    Birim testleri
scripts/publish.ps1      Dağıtım paketi
scripts/measure.ps1      Gerçek sitelerde engelleme ölçümü
docs/benchmarks/         Ölçüm ham verileri (CSV)
```

## Bilinen sınırlar

- Yalnızca Windows. Web motoru WebView2 olduğu için Chromium'u kendimiz güncellemiyoruz (artı), ama tanılama bağlantılarını da yönetemiyoruz (eksi).
- Site simgeleri (favicon), kapatılan sekmeyi geri açma, açılışta sekmeleri geri yükleme, uzantı desteği yok.
- **Kozmetik filtreleme kısmen çözüm:** reklam isteklerinin bıraktığı boş kutular için EasyList'in `##` kuralları uygulanır (cnn.com'daki büyük boş üst bant kayboldu). Ama bu kurallar siteye özeldir; EasyList'te hürriyet, sözcü, milliyet gibi Türkçe sitelerin kuralı yoktur, bu yüzden sozcu.com.tr'de beyaz bir boşluk kalıyor. Türkçe siteler için ek liste gerekir.
- Genel (her siteye uygulanan) kozmetik kurallar nadiren meşru içeriği gizleyebilir. 17 popüler sayfada denendi, yanlış gizleme görülmedi, ama bir site bozulursa 🛡 panelinden o site için korumayı kapatın. Kozmetik filtre Ayarlar'dan ayrıca kapatılabilir.
- Kendi indirme yöneticisi yok; WebView2'nin varsayılanı kullanılır.
- Adres temizleme ve HTTPS yükseltme, bir form gönderimini (POST) yeniden başlatabilir. Nadir ama mümkün.
- Aynı anda iki tarayıcı süreci açarsanız geçmiş ve yer imi dosyalarına en son yazan kazanır.
- Yükleyici (kurulum sihirbazı) yok; zip paketi.

## Yol haritası

- Daha fazla kontrol için CEF'e (tam Chromium) geçiş: DNS-over-HTTPS, tam üçüncü taraf çerez engelleme, telemetri bağlantılarının kontrolü.
- Kurulum sihirbazı, site simgeleri, oturum geri yükleme.
- Türkçe siteler için ek filtre listesi desteği (ağ ve kozmetik kurallar).
- Kozmetik filtrede genişletilmiş kurallar (`:has-text`, `+js()` vb.); şu an güvenlik için atlanıyor (~390 kural).

## Lisans

[MIT](LICENSE)
