<#
.SYNOPSIS
  Gerçek sitelerde, bir veri klasörüyle (profil) açılan Vetra'nın yaptığı ve engellediği istekleri ölçer.

.DESCRIPTION
  Uygulamayı verilen -Data klasörüyle (VETRA_DATA) açar, her siteye gider, -Wait saniye bekler ve
  kalkan düğmesinin yardım metninden "toplam" ve "engellenen" istek sayılarını okur (Windows UI Automation).
  Sonuçları ekrana yazar ve -OutDir altına CSV olarak kaydeder.

  Her ölçüm için TAZE bir profil klasörü verin (önbellek/çerez sonucu etkilemesin).
  Yapılandırmalar settings.json ile belirlenir, örn.:
    taban çizgisi : {"BlockAds":false,"StrictTrackingPrevention":false}
    yerleşik liste: {"StrictTrackingPrevention":false}
    EasyList      : yukarıdaki + <Data>\lists\easylist.txt ve easyprivacy.txt
    varsayılan    : ayar dosyası yok (+ listeler)

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\measure.ps1 -Label C -Data C:\temp\profil_c -OutDir docs\benchmarks
#>
param(
    [Parameter(Mandatory)][string]$Label,
    [Parameter(Mandatory)][string]$Data,
    [int]$Wait = 14,
    [string]$Exe,      # varsayılan: depodaki Debug derlemesi
    [string]$OutDir,   # varsayılan: docs\benchmarks
    [string[]]$Sites = @(
        "https://www.wikipedia.org", "https://github.com",
        "https://www.bbc.com", "https://www.cnn.com", "https://www.theguardian.com", "https://www.dailymail.co.uk",
        "https://www.imdb.com", "https://www.reddit.com",
        "https://www.hurriyet.com.tr", "https://www.sabah.com.tr", "https://www.milliyet.com.tr", "https://www.sozcu.com.tr"
    )
)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms

$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $Exe)    { $Exe    = Join-Path $scriptDir "..\src\Vetra\bin\Debug\net8.0-windows\Vetra.exe" }
if (-not $OutDir) { $OutDir = Join-Path $scriptDir "..\docs\benchmarks" }

function Get-ById($root, $id) {
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)))
}

New-Item -ItemType Directory -Force $Data | Out-Null
$env:VETRA_DATA = (Resolve-Path $Data).Path
$p = Start-Process (Resolve-Path $Exe).Path -PassThru
Remove-Item Env:VETRA_DATA
Start-Sleep -Seconds 7

$rows = @()
try {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $addr = Get-ById $root "AddressBox"
    $shield = Get-ById $root "ShieldBtn"
    foreach ($s in $Sites) {
        $addr.SetFocus(); Start-Sleep -Milliseconds 300
        [System.Windows.Forms.SendKeys]::SendWait("^a")
        [System.Windows.Forms.SendKeys]::SendWait("$s{ENTER}")
        Start-Sleep -Seconds $Wait
        $p.Refresh()
        $help = $shield.Current.HelpText
        $total = if ($help -match 'toplam=(\d+)') { [int]$Matches[1] } else { -1 }
        $blocked = if ($help -match 'engellenen=(\d+)') { [int]$Matches[1] } else { -1 }
        $title = ($p.MainWindowTitle -replace ' — Vetra$', '')
        $rows += [pscustomobject]@{
            Config     = $Label
            Site       = ($s -replace 'https://(www\.)?', '')
            Toplam     = $total
            Engellenen = $blocked
            Gecen      = ($total - $blocked)   # ağa geçen istek
            Baslik     = $title.Substring(0, [Math]::Min(40, $title.Length))
        }
    }
}
finally {
    if (-not $p.HasExited) {
        $p.CloseMainWindow() | Out-Null
        Start-Sleep -Seconds 4
        if (-not $p.HasExited) { $p.Kill() }
    }
}

$rows | Format-Table -AutoSize | Out-String -Width 200
New-Item -ItemType Directory -Force $OutDir | Out-Null
$rows | Export-Csv (Join-Path $OutDir "measure_$Label.csv") -NoTypeInformation -Encoding UTF8
