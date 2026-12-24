# Sürüm yayınlama

1. `src/Vetra/Vetra.csproj` içindeki `<Version>` değerini artırın, değişiklikleri işleyin.
   - **Motor değiştiyse** (yalnızca o zaman): `scripts/engine.json` içindeki etiketle GitHub'da bir **ön sürüm (pre-release)** açıp motor zip'ini ekleyin. İş akışı motoru oradan indirir ve SHA-256 özetini denetler; ön sürüm yoksa derleme durur. Ön sürüm olarak kalmalıdır, yoksa Vetra onu güncelleme sanabilir. Motor `tools/ColabCef` defteriyle derlenir.
2. Etiketi itin: `git tag v0.6.0 && git push origin v0.6.0`.
3. GitHub Actions (`.github/workflows/release.yml`) testleri çalıştırır, paketleri (`Vetra-X-win-x64.zip` taşınabilir paket ve `Vetra-Kurulum-X.exe` tek tık kurulum dosyası) ve `SHA256SUMS.txt` dosyasını üretip **taslak** bir sürüm açar. Kurulum dosyasını elle üretmek için: `powershell -ExecutionPolicy Bypass -File scripts\make-installer.ps1 -Zip <zip> -Out <exe>`.
4. Taslaktaki `SHA256SUMS.txt` dosyasını indirin ve kendi bilgisayarınızda imzalayın:
   `powershell -ExecutionPolicy Bypass -File scripts\sign-release.ps1 -File C:\yol\SHA256SUMS.txt`
5. Üretilen `SHA256SUMS.txt.sig` dosyasını taslağa ekleyip sürümü yayımlayın.

İmza anahtarı `~/.vetra-signing/private.key` içindedir (ilk kurulumda `scripts\sign-release.ps1 -Init`). **Yedekleyin, depoya ya da CI'a koymayın.**
Kaybolursa eski sürümler yeni sürümleri doğrulayamaz: yeni anahtar üretilip `Updater.PublicKeyBase64` değiştirilmeli ve bir kez elle kurulum gerekir.

Vetra, "Güncellemeleri denetle" ile yalnızca kullanıcı isteyince bağlanır; imza ve SHA-256 doğrulanmadan hiçbir dosya çalıştırılmaz.
