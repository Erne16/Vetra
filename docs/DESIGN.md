# Vetra tasarım dili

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
| `Accent`, `AccentFg` | Seçili öğe, ana eylem düğmesi |
| `Warn`, `Danger` | Uyarı, tehlikeli işlem |

## Biçim
- **Köşe:** düğme ve alan 8, kart 12, açılır panel ve iletişim kutusu 14, simge düğmesi 9.
- **Boşluk:** 4 / 8 / 12 / 18 / 24. Kart içi satır dolgusu 16-18 yatay, 12-14 dikey.
- **Yazı:** Segoe UI Variable. Sayfa başlığı 20-22, panel başlığı 18, satır başlığı 14, gövde 13, açıklama 12.5 (`FgMuted`).
- **Hareket:** 130-200 ms, yumuşak çıkış; ayarlardan kapatılabilir (`Prefs.Animations`).

## Bileşenler
- **Ayar satırı:** `SettingRow` (başlık + açıklama solda, kontrol sağda), satırlar `Card` içinde `CardSeparator` ile ayrılır.
- **Açma/kapama:** `ToggleSwitch` stilindeki `CheckBox`. Onay kutusu yalnızca bir listede çoklu seçimde.
- **Düğme:** varsayılan stil ikincil düğmedir; ana eylem `IsDefault="True"` ile vurgu renginde olur. Bir pencerede tek ana eylem bulunur. Silme gibi geri alınamaz işlemlerde varsayılan düğme "Hayır/İptal" olur.
- **İletişim kutusu:** `MessageBox` kullanılmaz; her yerde `Msg.Show` (temalı kart, simge, aynı düğmeler).
- **Açılır panel:** `PopupWindow` (14 köşe, gölge, dışarı tıklayınca kapanır).
- **Sayaç/özet kutusu:** büyük sayı (24, yarı kalın) + `FgMuted` açıklama, `Card` ile aynı kenarlık.

## Kurallar
1. Yeni ekranda önce buradaki bileşeni kullan; yoksa `Theme.xaml`'a ekle, ekrana özel stil yazma.
2. Her metin `Loc` ile çevrilir; XAML metinleri ve `Loc.Fmt` anahtarları için İngilizce karşılık `Strings.en.tsv`'ye eklenir (testler denetler).
3. Her ekran klavyeyle kullanılabilir olmalı (Tab sırası, Enter ana eylem, Esc kapat) ve `AutomationProperties.Name` taşımalı.
