<#
.SYNOPSIS
  Tek tık kurulum dosyası üretir: küçük açıcı (tools/Setup) + paket zip'i + uzunluk/imza alanı.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\make-installer.ps1 -Zip C:\yol\Vetra-1.0.0-win-x64.zip -Out C:\yol\Vetra-Kurulum-1.0.0.exe
#>
param([Parameter(Mandatory)][string]$Zip, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$root = Split-Path $PSScriptRoot -Parent
$stubDir = Join-Path ([IO.Path]::GetTempPath()) ("vetra-setup-" + [guid]::NewGuid().ToString("N"))
dotnet publish (Join-Path $root "tools\Setup\Setup.csproj") -c Release -o $stubDir
if ($LASTEXITCODE -ne 0) { throw "kurulum açıcısı derlenemedi ($LASTEXITCODE)" }
$stub = Join-Path $stubDir "VetraSetup.exe"
if (-not (Test-Path $stub)) { throw "VetraSetup.exe üretilmedi" }
$Zip = (Resolve-Path $Zip).Path
$Out = [IO.Path]::GetFullPath($Out)
Copy-Item $stub $Out -Force
$zipLen = (Get-Item $Zip).Length
$fs = [IO.File]::Open($Out, [IO.FileMode]::Append, [IO.FileAccess]::Write)
try {
    $in = [IO.File]::OpenRead($Zip)
    try { $in.CopyTo($fs) } finally { $in.Dispose() }
    $fs.Write([BitConverter]::GetBytes([int64]$zipLen), 0, 8)
    $b = [Text.Encoding]::ASCII.GetBytes("VETRAPAY"); $fs.Write($b, 0, $b.Length)
} finally { $fs.Dispose() }
Remove-Item $stubDir -Recurse -Force -ErrorAction SilentlyContinue
"{0}`n  boyut: {1:N1} MB" -f $Out, ((Get-Item $Out).Length / 1MB)
