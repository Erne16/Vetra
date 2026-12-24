<#
.SYNOPSIS
  Vetra'nın dağıtılabilir Windows paketini (zip + SHA256) üretir.

.DESCRIPTION
  Varsayılan: framework-dependent tek dosya. Küçüktür, ek indirme gerektirmez; çalıştırmak için
  hedef bilgisayarda .NET 8 Desktop Runtime kurulu olmalıdır.
  -SelfContained: .NET çalışma zamanını pakete gömer (kullanıcıdan hiçbir şey kurması gerekmez),
  ama derleme sırasında NuGet'ten çalışma zamanı paketlerini (~100 MB) indirir ve çıktı daha büyüktür.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
  powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -SelfContained
#>
param(
    [string]$Version = "1.4.0",
    [switch]$SelfContained,
    [string]$EngineZip # kendi derlediğimiz, H.264/AAC'yi Windows'a çözdüren motor (bkz. scripts/engine.json); verilmezse hazır CEF kullanılır
)

$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

$root = Split-Path $PSScriptRoot -Parent
$kind = if ($SelfContained) { "selfcontained" } else { "fdd" }
$name = "Vetra-$Version-win-x64-$kind"
$dist = Join-Path $root "dist"
$out  = Join-Path $dist $name

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $dist | Out-Null

$sc = if ($SelfContained) { "true" } else { "false" }
dotnet publish (Join-Path $root "src\Vetra\Vetra.csproj") -c Release -r win-x64 --self-contained $sc `
    -p:DebugType=none -p:Version=$Version -o $out
if ($LASTEXITCODE -ne 0) { throw "publish başarısız (çıkış kodu $LASTEXITCODE)" }

# Zorunlu CEF çalışma zamanı dosyalarını doğrula.
foreach ($req in @("Vetra.exe", "libcef.dll", "icudtl.dat", "CefSharp.BrowserSubprocess.exe", "locales\en-US.pak")) {
    if (-not (Test-Path (Join-Path $out $req))) { throw "Eksik CEF dosyası: $req" }
}

if ($EngineZip) { & (Join-Path $PSScriptRoot "use-engine.ps1") -Target $out -Zip $EngineZip }

# Pakete gereksiz geliştirici dosyaları (XML belgeleri, hata ayıklama sembolleri) girmesin.
Get-ChildItem $out -Recurse -File -Include *.xml, *.pdb | Remove-Item -Force

$zip = Join-Path $dist "$name.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $name.zip" | Set-Content (Join-Path $dist "$name.zip.sha256") -Encoding ascii

"{0}`n  boyut: {1:N1} MB`n  sha256: {2}" -f $zip, ((Get-Item $zip).Length / 1MB), $hash
