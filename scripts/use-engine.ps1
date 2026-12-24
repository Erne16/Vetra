<#
.SYNOPSIS
  Yayın klasöründeki hazır CEF dosyalarını, kendi derlediğimiz motorla değiştirir (H.264/AAC'yi Windows çözer).

.DESCRIPTION
  Motor tools/ColabCef/Vetra-CEF-Derleme.ipynb ile derlenir. Dosyanın adı, SHA-256 özeti ve GitHub etiketi
  scripts/engine.json içinde sabittir. Özet ya da CEF sürümü tutmazsa hiçbir dosyaya dokunulmaz.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\use-engine.ps1 -Target publish -Zip C:\yol\cef158-windows.zip
#>
param([Parameter(Mandatory)][string]$Target, [Parameter(Mandatory)][string]$Zip, [string]$Manifest)
$ErrorActionPreference = "Stop"
# Windows PowerShell 5.1, param varsayılanında $PSScriptRoot'u boş verir; bu yüzden burada hesaplanır.
if (-not $Manifest) { $Manifest = Join-Path $PSScriptRoot "engine.json" }
$m = Get-Content $Manifest -Raw -Encoding UTF8 | ConvertFrom-Json
$Target = (Resolve-Path $Target).Path
$hash = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($m.sha256 -notmatch '^[0-9a-f]{64}$' -or $hash -ne $m.sha256) { throw "Motor özeti uyuşmuyor. Beklenen: $($m.sha256)  Bulunan: $hash" }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("vetra-motor-" + [guid]::NewGuid().ToString("N"))
try {
    Expand-Archive -Path $Zip -DestinationPath $tmp
    foreach ($req in @("libcef.dll", "chrome_elf.dll", "snapshot_blob.bin", "icudtl.dat", "resources.pak", "locales\en-US.pak")) {
        if (-not (Test-Path (Join-Path $tmp $req))) { throw "Motor paketinde eksik dosya: $req" }
    }
    # CefSharp yalnızca aynı CEF sürümüyle çalışır.
    $old = (Get-Item (Join-Path $Target "libcef.dll")).VersionInfo.FileVersion
    $new = (Get-Item (Join-Path $tmp "libcef.dll")).VersionInfo.FileVersion
    if ($new -ne $old) { throw "CEF sürümü uyuşmuyor. CefSharp: $old  Motor: $new" }
    Remove-Item (Join-Path $tmp "args.gn") -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $tmp "*") $Target -Recurse -Force
    "Vetra motoru yerleştirildi: $new"
} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
