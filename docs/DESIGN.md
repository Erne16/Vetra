# Vetra tasarım dili

Vetra'nın tasarım dili **Fluent 2**'dir (Windows 11'in kendi dili): sakin yüzeyler, tek vurgu rengi, 8 ve 12 köşe, gruplu listeler.
Tüm ekranlar (ayarlar, şifre kasası, geçmiş, açılır paneller, iletişim kutuları) aynı kuralları kullanır.
Renkler ve stiller `src/Vetra/Theme.xaml` içinde durur; ekranlarda sabit renk, köşe ya da yazı boyutu yazılmaz.

## Renk (koyu tema; açık ve siyah tema aynı anahtarları kullanır)
| Anahtar | Kullanım |
|---|---|
| `BgFrame` | Pencere ve sayfa arka planı |
| `BgToolbar` | Kart, araç çubuğu |
| `BgRaised` | Üste çıkan yüzey: açılır panel, iletişim kutusu |
| `BgField`, `BgHover`, `BgPressed` | Düğme ve alan; üzerine gelme ve basma |
| `Border` | İnce çizgiler |
| `Fg`, `FgMuted`, `FgDim` | Ana metin, açıklama, ikincil/pasif metin |
| `Accent`, `AccentFg` | Seçili öğe, ana eylem düğmesi. `Accent` üstündeki her yazı ve simge `AccentFg` olur, sabit beyaz yazılmaz |
| `Warn`, `Danger` | Uyarı, tehlikeli işlem |

## Biçim
- **Köşe:** iki ölçü vardır. Denetim 8 (düğme, alan, liste satırı, simge düğmesi, küçük resim), yüzey 12 (kart, açılır panel, menü, iletişim kutusu). Denetimler `ControlCornerRadius`, kartlar `CardCornerRadius` kullanır.
- **Boşluk:** 4 / 8 / 12 / 16 / 24 / 28. Sayfa kenarı 28, en geniş içerik 960.
- **Yazı:** Segoe UI Variable. Sayfa başlığı 28 yarı kalın, panel başlığı 20 yarı kalın, grup ve satır başlığı 14 yarı kalın, gövde 13, açıklama 12-12.5 (`FgMuted`).
- **Hareket:** 130-200 ms, yumuşak çıkış; ayarlardan kapatılabilir (`Prefs.Animations`).

## Bileşenler
- **Ayar satırı:** `SettingRow` (başlık + açıklama solda, kontrol sağda), satırlar `Card` içinde `CardSeparator` ile ayrılır.
- **Açma/kapama:** `ToggleSwitch` stilindeki `CheckBox`. Onay kutusu yalnızca bir listede çoklu seçimde.
- **Düğme:** varsayılan stil ikincil düğmedir; ana eylem `IsDefault="True"` ya da `PrimaryButton` ile vurgu renginde olur. Bir pencerede tek ana eylem bulunur. Silme gibi geri alınamaz işlemlerde varsayılan düğme "Hayır/İptal" olur.
- **Yazı düğmesi:** `TextButton` (`AccentText` renginde, zeminsiz). Bir bilginin yanındaki "Kopyala", "Göster", "Klasörde göster" gibi eylemler yazıyla durur; ne işe yaradığı ancak üzerine gelince anlaşılan simge kullanılmaz ("..." menüsü dışında).
- **Liste ve ayrıntı:** çok bilgisi olan kayıtlarda (şifreler) solda liste, sağda seçilenin ayrıntısı. Her bilginin adı değerin üstünde `Hint` ile yazar.
- **İletişim kutusu:** `MessageBox` kullanılmaz; her yerde `Msg.Show` (temalı kart, simge, aynı düğmeler).
- **Açılır panel:** `PopupWindow` (8 köşe, dışarı tıklayınca kapanır). Başlık 20, sağında simge düğmeleri; satırlar çerçevesizdir, sayfaya geçiş en altta tek satırdır.
- **Liste:** satırlar ayrı ayrı kutulanmaz; bir grup tek `Card` içindedir, üzerine gelinen satır `BgHover` olur. Satırda en sık 3-4 eylem simge olarak durur, kalanı "..." menüsündedir.
- **Seçici çubuk:** aynı listenin görünümleri arasında geçiş `FilterPill` ile yapılır (seçilinin altında kısa vurgu çizgisi).
- **Klavye odağı:** `FocusVisualStyle` boş bırakılmaz; `SwitchFocusRing` (anahtar) ya da `ItemFocusRing` (liste ve menü öğesi) verilir. Yalnızca klavyeyle gezerken görünür.
- **Metin alanı:** odaktayken altında 2 kalınlığında vurgu çizgisi çıkar.
- **Uyarı şeridi:** yalnızca yapılacak bir şey varsa görünür: simge, tek cümle, tek düğme (bkz. şifreler sayfası).
- **Logo:** ekranlarda `BrandLogo` kaynağı ya da `ThemeManager.LogoImage(zemin)` kullanılır, sabit renkli resim konmaz; beyaz kol açık zeminde kayboluyordu.
- **Süren iş çubuğu:** dakikalar sürebilen iş (güncelleme indirme) `UpdateBar` gibi sekme değişince kalkmayan bir çubukta, yüzdesi ve "Vazgeç" düğmesiyle gösterilir. Bilgi çubuğu ve kısa bildirim bunun için kullanılmaz.
- **Sayaç/özet kutusu:** büyük sayı (24, yarı kalın) + `FgMuted` açıklama, `Card` ile aynı kenarlık.

## Kurallar
1. Yeni ekranda önce buradaki bileşeni kullan; yoksa `Theme.xaml`'a ekle, ekrana özel stil yazma.
2. Metinlerde kısaltma ve teknik söz kullanılmaz (DoH, TPM, TOTP, SHA-256, "kasa", "sn"). Ayarın adı ne işe yaradığını söyler; "söyleme", "kullanma" gibi iki anlama gelen adlardan kaçınılır. Teknik ad, aramada bulunsun diye ayarın `Tag` alanında kalabilir.
3. Her metin `Loc` ile çevrilir; XAML metinleri ve `Loc.Fmt` anahtarları için İngilizce karşılık `Strings.en.tsv`'ye eklenir (testler denetler).
4. Her ekran klavyeyle kullanılabilir olmalı (Tab sırası, Enter ana eylem, Esc kapat) ve `AutomationProperties.Name` taşımalı.
