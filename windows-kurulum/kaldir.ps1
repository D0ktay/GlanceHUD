<#
.SYNOPSIS
    kur.ps1 ile kurulan GlanceHUD'u kaldırır.

.DESCRIPTION
    Uygulamayı kapatır; exe'yi, Başlat menüsü ve otomatik başlatma kısayollarını siler.
    API anahtarı ve ayar dosyası, istenmedikçe yerinde kalır.

.PARAMETER RemoveKey
    Kimlik Bilgileri Yöneticisi'ndeki API anahtarlarını da siler (üç sağlayıcınınkini de: GlanceHUD,
    GlanceHUD-OpenAI, GlanceHUD-Gemini).

.PARAMETER RemoveSettings
    Ayar dosyasını (%APPDATA%\GlanceHUD) ve günlükleri (%LOCALAPPDATA%\GlanceHUD) de siler.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kaldir.ps1 -RemoveKey -RemoveSettings
#>
[CmdletBinding()]
param(
    [switch]$RemoveKey,
    [switch]$RemoveSettings
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\GlanceHUD'
$DataDir = Join-Path $env:LOCALAPPDATA 'GlanceHUD'
$SettingsDir = Join-Path $env:APPDATA 'GlanceHUD'
$Links = @(
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'GlanceHUD.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Startup')) 'GlanceHUD.lnk')
)

try {
    $running = @(Get-Process -Name 'GlanceHUD' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        $running | Stop-Process -Force -ErrorAction SilentlyContinue
        foreach ($process in $running) {
            try { [void]$process.WaitForExit(5000) } catch { }
        }
        Write-Host "GlanceHUD kapatıldı."
    }

    foreach ($link in $Links) {
        if (Test-Path $link) { Remove-Item $link -Force }
    }
    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }
    Write-Host "Uygulama ve kısayolları silindi."

    if ($RemoveKey) {
        $previous = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            # Olmayan bir kaydı silmeye çalışmak yalnızca bir hata satırı yazar; o da yutulur.
            foreach ($target in 'GlanceHUD', 'GlanceHUD-OpenAI', 'GlanceHUD-Gemini') {
                & cmdkey.exe "/delete:$target" 2>&1 | Out-Null
            }
        }
        finally { $ErrorActionPreference = $previous }
        Write-Host "API anahtarları Kimlik Bilgileri Yöneticisi'nden silindi."
    }
    else { Write-Host "API anahtarları yerinde bırakıldı (silmek için -RemoveKey)." }

    if ($RemoveSettings) {
        foreach ($directory in $SettingsDir, $DataDir) {
            if (Test-Path $directory) { Remove-Item $directory -Recurse -Force }
        }
        Write-Host "Ayarlar ve günlükler silindi."
    }
    else {
        # Kurulumun geçici dosyaları her durumda gider.
        $work = Join-Path $DataDir 'kurulum'
        if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
        Write-Host "Ayar dosyası yerinde bırakıldı (silmek için -RemoveSettings)."
    }
    exit 0
}
catch {
    Write-Host "KALDIRMA BAŞARISIZ: $($_.Exception.Message)"
    exit 1
}
