<#
.SYNOPSIS
  Vetra sürüm imzası (ECDSA P-256 + SHA-256). Özel anahtar yalnızca sizin bilgisayarınızda durur; depoya ve CI'a KONMAZ.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\sign-release.ps1 -Init                      # bir kez: anahtar çifti üretir
  powershell -ExecutionPolicy Bypass -File scripts\sign-release.ps1 -File C:\yol\SHA256SUMS.txt  # her sürümde: .sig üretir
#>
param([switch]$Init, [string]$File)
$ErrorActionPreference = "Stop"
$tool = Join-Path (Split-Path $PSScriptRoot -Parent) "tools\SignTool"
if ($Init) { dotnet run --project $tool -- init } else { if (-not $File) { throw "-File gerekli." }; dotnet run --project $tool -- sign $File }
