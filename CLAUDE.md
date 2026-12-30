# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Vetra: Windows için, gizlilik öncelikli, açık kaynaklı tarayıcı. C# / WPF (.NET 8) + Chromium (CEF 158, `CefSharp.Wpf.HwndHost`). WebView2 kullanılmaz. Kod yorumları, commit mesajları ve arayüz metinleri Türkçedir.

## Komutlar

```powershell
# Çalıştır (ayrı veri klasörüyle: gerçek profile dokunmaz)
$env:VETRA_DATA = "$env:TEMP\vetra-deneme"; dotnet run --project src/Vetra

# Testler (~10 sn)
dotnet run --project tests/Vetra.Tests -c Release

# Dağıtım paketi (zip + SHA256)
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1 -SelfContained

# Yayın klasörüne kendi motorumuzu koy (MP4 için gerekli), sonra zip'ten kurulum dosyası üret
powershell -ExecutionPolicy Bypass -File scripts/use-engine.ps1 -Target <klasör> -Zip <cef158-windows.zip>
powershell -ExecutionPolicy Bypass -File scripts/make-installer.ps1 -Zip <paket.zip> -Out <kurulum.exe>
```

- Test projesi xUnit/NUnit değildir: `tests/Vetra.Tests/Program.cs` içindeki `Test("ad", () => …)` çağrılarından oluşan bir konsol programıdır. Tek test seçme seçeneği yoktur, hepsi birlikte çalışır.
- Testler uygulama projesine başvurmaz; sınanan kaynak dosyalar `Vetra.Tests.csproj` içinde tek tek `<Compile Include … Link>` ile bağlanır. Yeni bir dosyayı sınamak için oraya eklenmeli ve dosya CefSharp'a ya da pencerelere bağlı olmamalıdır. Bu yüzden kararlar saf sınıflarda (`ThirdParties`, `EnginePolicies`, `CookieVault`, `Updater`…), motor ve arayüz bağlantısı ayrı dosyalarda durur.
- Hazır NuGet motoru MP4 (H.264/AAC) açmaz; bu, kaynaktan derlemede beklenen davranıştır.

Teşhis ortam değişkenleri: `VETRA_DATA` (veri klasörü), `VETRA_TRACE=1` (yerel ölçüm izi ve motor günlüğü), `VETRA_REMOTE_DEBUGGING_PORT` (DevTools, yalnızca 127.0.0.1), `VETRA_SLEEP_SECONDS` (sekme uyutma süresi).

## Mimari

**Tek exe, birkaç görev.** `Program.Main` sırayla bakar: `--apply-update` ise güncellemeyi uygular; `--type=` ise Chromium'un yardımcı işlemi olur (görev yöneticisinde hepsi Vetra görünür); değilse WPF uygulaması açılır. `--install` / `--uninstall` kurulum penceresini açar (`Installer`).

**Motor katmanı `src/Vetra/Cef/`.** `VetraWebView` / `VetraWebCore`, eski WebView2 API'sinin biçimini CEF üzerinde sürdürür; uygulamanın geri kalanı CefSharp'ı değil bunları kullanır.
- `CefRuntimeHost`: açılıştaki motor bayrakları. Kapatılan her Chromium özelliğinin nedeni yanında yazılıdır; CEF yükseltmesinde hepsi yeniden denenmelidir.
- `VetraCefHandlers`: istek, çerez, indirme ve izin işleyicileri.
- `VetraBrowserControl`: CefSharp'ın gizlenen sayfayı 0×0'a küçülten özel dinleyicisini (`OnIsVisibleChanged`) yansımayla kaldırır; CefSharp yükseltilince sekme değiştirme yeniden denenmelidir.
- `PageClicks`: sayfaya tıklama WPF'e ulaşmaz; Chromium'un iş parçacığına kurulan `WH_GETMESSAGE` dinleyicisi açık menü, panel ve önerileri kapatır. `WH_MOUSE` kullanılmaz: gönderilen (denemedeki) tıklamaları görmez.
- Sayfanın açtığı pencere (`HostPopup`, `IsAdoptedPopup`) gerçek bir sekmede barındırılır. Motor onu "açılır pencere" sayar: `DoClose` false dönerse bütün Vetra kapanır, `HostPopup` içinde motorun pencerelerine dokunulursa iki iş parçacığı birbirini bekler.
- `FrameScripts`: gömülü yabancı çerçevelere betik ekler (Chromium onları ayrı işlemde çalıştırır).
- `namespace Vetra.Cef` içinde CefSharp'ın sınıfı tam adıyla yazılır: `CefSharp.Cef.*`.

**`MainWindow` partial dosyalara bölünmüştür** (`MainWindow.Tabs.cs`, `.Protection.cs`, `.Vault.cs`…). `AppState` bütün pencerelerin ortak durumudur; ayarlar `Prefs` içindedir.

**Ağ.** Vetra'nın kendi kodunun yaptığı her istek `AppNet.CreateClient(amaç, userInitiated, …)` üzerinden gider: ağ günlüğüne yazılır, Mutlak Sessizlik Modu'na uyar, `SecureRoute` ile seçili DoH ve vekil sunucudan geçer. Doğrudan `HttpClient` kurulmaz (istisna: `FastDownload` ve `SecureRoute`'un kendisi).

**Çerezler.** `CookieKeeper` ana profilin çerezlerini şifreli `cookies.vetra` ile eş tutar: açılışta ilk sayfadan önce geri koyar, kapanışta kaydedip düz profilden siler. Dikkat:
- Motor kapanıştaki silmeyi görür. Chromium'un Google oturumunu cihaza bağlayan sistemi (BoundSessionCredentials) çerezleri silinince çerezsiz istek atıp bağı kalıcı koparır; bu yüzden bağlı sitelerin çerezleri kapanışta profilde bırakılır (`BoundSitesAsync`, `StoredCookie.Kept`). Sistemi kapatmayın: anahtarı sekmeler uyurken yalnızca o yeniler, kapalıyken hesap yirmi dakikada düştü. "Hesabım kapandı" denirse önce `cookies.log` içindeki `Google oturumu:` satırlarına bakılır (`SessionTrace`).
- Üçüncü taraf çerez kararı `ThirdParties.BlocksCookie` içindedir. Sayfa değişirken motor eski ya da yeni adresi bildirebilir; yalnızca "sekmedeki sayfaya" bakmak hem oturum anahtarını kaybettirir hem çerez sızdırır. Değiştirilirse `SameSite=None; Secure` çerezlerle denenmelidir, `Lax` çerezler sızıntıyı gizler.

**Uzantı güncelleme ve eşitleme.** Yeni uzantı sürümü `extensions\.yeni` içinde bekler, `Extensions.ApplyPending` onu motor başlamadan önce yerine koyar; fazla izin isteyen sürüm onaysız hazır sayılmaz. Silinen yer imi ve şifreler `SyncDeletes` ile işaretlenir (adresin yalnızca özeti), yoksa eşitleme klasöründen geri gelir.

**Güncelleme.** `Updater` (saf doğrulama), `MainWindow.Update.cs` / `.AutoUpdate.cs` (elle ve arka plan denetimi), `UpdateApplier` (uygulama), `FolderSwap` (kurulu klasörü bir anda değiştirir: dosyalar tek tek üzerine yazılırsa o sırada açılan Vetra karışık kalır). Güven zinciri: gömülü ECDSA P-256 açık anahtarı → `SHA256SUMS.txt.sig` → SHA-256.

## Değişmez kurallar

- İmza ve SHA-256 doğrulanmadan inen hiçbir dosya açılmaz ya da çalıştırılmaz.
- Sessizlik Modu'nda, gizli pencerede ya da `AutoUpdateMode == "off"` iken arka plan güncelleme denetimi tek bir istek bile atmaz.
- Taşınabilir kopya, kurulu sürümün üzerine sessizce kurulum yapmaz; yalnızca bildirir.
- `~/.vetra-signing/private.key` okunmaz, kopyalanmaz, depoya ya da CI'a konmaz. Sürümü sahibi imzalar.
- Testler ve denemeler gerçek kullanıcı verisine (`%LOCALAPPDATA%\Vetra`) dokunmaz.

## Arayüz ve dil

- Türkçe metnin kendisi çeviri anahtarıdır. Yeni her XAML, `Loc.T` ya da `Loc.Fmt` metni için `src/Vetra/Assets/Strings.en.tsv` dosyasına İngilizcesi eklenir. Test çıktısındaki `çevirisi olmayan` sayısı 0 kalmalıdır (test ancak eksikler %5'i geçince başarısız olur, bu yüzden sayıya bakın).
- Tasarım kuralları `docs/DESIGN.md` içindedir: renk ve biçimler `Theme.xaml`'den gelir, `MessageBox` yerine `Msg.Show` kullanılır.

## Sürüm ve git

- Commit, push ve etiket yalnızca kullanıcı açıkça isteyince yapılır; sürüm numarasını kullanıcı belirler. Var olan etiketler taşınmaz.
- `v*` etiketi itilince `release.yml` testleri çalıştırır ve **taslak** sürüm açar; imza elle eklenir (`docs/RELEASING.md`). Motorun etiketi (`scripts/engine.json`) bu yüzden `v` ile başlamaz.
- Kullanıcıyı etkileyen her değişiklik `CHANGELOG.md` içinde `[Yayımlanmadı]` altına, "Eklenenler" ve "Düzeltilenler" ayrı olacak biçimde yazılır. Sürüm notları buradan üretilir.
- `README.md` ile `README.en.md` birlikte güncellenir.
