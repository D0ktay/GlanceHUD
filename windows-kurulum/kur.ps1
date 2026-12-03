<#
.SYNOPSIS
    GlanceHUD'u bu Windows bilgisayara kurar: derler, kopyalar, kısayolları oluşturur, sınar ve başlatır.

.DESCRIPTION
    Yönetici yetkisi gerekmez; her şey kullanıcının kendi klasörlerine kurulur.
    Depoda hazır exe yoktur: betik kaynak koddan derler. .NET 10 SDK yoksa geçici olarak indirir,
    derleme bitince siler. Yeniden çalıştırmak güvenlidir; eski kurulumun üzerine yazar.

.PARAMETER Provider
    Yanıtı hangi hizmetin vereceği: claude (Anthropic), openai (ChatGPT) ya da gemini (Google).
    Verilirse ayar dosyasına yazılır. Verilmezse ayar dosyasındaki seçim kalır (dosya yoksa claude).

.PARAMETER ApiKey
    Geçerli sağlayıcının API anahtarı. Verilirse Windows Kimlik Bilgileri Yöneticisi'ne, o sağlayıcının
    kaydına (GlanceHUD, GlanceHUD-OpenAI ya da GlanceHUD-Gemini) kaydedilir.
    Verilmezse ve kayıtlı anahtar yoksa, betik bir kişi tarafından açılmışsa anahtarı sorar.

.PARAMETER NoAutostart
    Windows açılışında otomatik başlatma kısayolunu oluşturmaz.

.PARAMETER NoStart
    Kurulum bitince uygulamayı başlatmaz.

.PARAMETER NoSelfTest
    Kurulumdan sonraki öz-testi atlar (öz-test HUD'u ekranda birkaç saniye gösterir).

.PARAMETER OwnSdk
    Bilgisayarda .NET SDK olsa bile kendi geçici SDK'sını indirip onunla derler.

.PARAMETER KeepSdk
    İndirilen geçici SDK'yı derlemeden sonra silmez (yeniden kurulum hızlanır, yaklaşık 700 MB yer tutar).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1 -Provider gemini
#>
[CmdletBinding()]
param(
    [ValidateSet('claude', 'openai', 'gemini')]
    [string]$Provider,
    [string]$ApiKey,
    [switch]$NoAutostart,
    [switch]$NoStart,
    [switch]$NoSelfTest,
    [switch]$OwnSdk,
    [switch]$KeepSdk
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1'de ilerleme çubuğu indirmeleri çok yavaşlatır.
$ProgressPreference = 'SilentlyContinue'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjectDir = Join-Path $RepoRoot 'windows\src\GlanceHUD'
$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\GlanceHUD'
$InstallExe = Join-Path $InstallDir 'GlanceHUD.exe'
$DataDir = Join-Path $env:LOCALAPPDATA 'GlanceHUD'
$WorkDir = Join-Path $DataDir 'kurulum'
$SdkDir = Join-Path $WorkDir 'dotnet-sdk'
$StartMenuLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'GlanceHUD.lnk'
$StartupLink = Join-Path ([Environment]::GetFolderPath('Startup')) 'GlanceHUD.lnk'
$SettingsFile = Join-Path $env:APPDATA 'GlanceHUD\config.json'
# Her sağlayıcının anahtarı Kimlik Bilgileri Yöneticisi'nde ayrı bir kayıtta durur. Uygulama da aynı adlara bakar
# (windows/src/GlanceCore/Provider.cs); birini değiştirirseniz ötekini de değiştirin.
$ProviderInfo = @{
    claude = @{ Name = 'Claude (Anthropic)'; Target = 'GlanceHUD'; User = 'anthropic-api-key'; Variables = @('ANTHROPIC_API_KEY') }
    openai = @{ Name = 'ChatGPT (OpenAI)'; Target = 'GlanceHUD-OpenAI'; User = 'openai-api-key'; Variables = @('OPENAI_API_KEY') }
    gemini = @{ Name = 'Gemini (Google)'; Target = 'GlanceHUD-Gemini'; User = 'gemini-api-key'; Variables = @('GEMINI_API_KEY', 'GOOGLE_API_KEY') }
}
# ValidateSet büyük/küçük harfe bakmaz; tablo anahtarları ve uygulama küçük harf bekler.
if ($Provider) { $Provider = $Provider.ToLowerInvariant() }

$script:Warnings = New-Object System.Collections.Generic.List[string]

function Write-Step([string]$Text) { Write-Host "`n== $Text" }
function Write-Info([string]$Text) { Write-Host "   $Text" }
function Add-Warning([string]$Text) {
    $script:Warnings.Add($Text)
    Write-Host "   UYARI: $Text"
}

# Bir programı çalıştırır, çıktısının tamamını günlük dosyasına yazar, çıkış kodunu döndürür.
# (PowerShell 5.1'de $ErrorActionPreference = 'Stop' iken stderr'e yazan bir program hata sayılır;
# bu yüzden çağrı süresince 'Continue' kullanılır.)
function Invoke-Logged([string]$File, [string[]]$Arguments, [string]$Log) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $File @Arguments 2>&1 | ForEach-Object { "$_" } | Out-File -FilePath $Log -Encoding utf8
        return $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previous
    }
}

function Show-LogTail([string]$Log, [int]$Lines = 40) {
    if (Test-Path $Log) { Get-Content $Log -Tail $Lines | ForEach-Object { Write-Host "   | $_" } }
}

# Verilen dotnet.exe'de 10 ya da daha yeni bir SDK var mı?
function Test-DotnetSdk([string]$Dotnet) {
    if (-not $Dotnet -or -not (Test-Path $Dotnet)) { return $false }
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $sdks = & $Dotnet --list-sdks 2>$null }
    catch { return $false }
    finally { $ErrorActionPreference = $previous }
    foreach ($line in @($sdks)) {
        if ("$line" -match '^(\d+)\.') {
            if ([int]$Matches[1] -ge 10) { return $true }
        }
    }
    return $false
}

function Install-OwnSdk {
    $dotnet = Join-Path $SdkDir 'dotnet.exe'
    if (Test-DotnetSdk $dotnet) {
        Write-Info "Önceden indirilmiş geçici .NET SDK kullanılıyor."
        return $dotnet
    }
    Write-Info ".NET 10 SDK indiriliyor (yaklaşık 220 MB, birkaç dakika sürebilir)..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $installer = Join-Path $WorkDir 'dotnet-install.ps1'
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer -UseBasicParsing
    $log = Join-Path $WorkDir 'sdk-kurulum.log'
    $code = Invoke-Logged 'powershell.exe' @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $installer,
        '-Channel', '10.0', '-InstallDir', $SdkDir, '-NoPath'
    ) $log
    if ($code -ne 0 -or -not (Test-DotnetSdk $dotnet)) {
        Show-LogTail $log
        throw ".NET SDK indirilemedi. İnternet bağlantısını kontrol edin. Günlük: $log"
    }
    return $dotnet
}

function Find-Dotnet {
    if (-not $OwnSdk) {
        $candidates = @()
        $command = Get-Command dotnet -ErrorAction SilentlyContinue
        if ($command) { $candidates += $command.Source }
        $candidates += (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
        foreach ($candidate in $candidates) {
            if (Test-DotnetSdk $candidate) {
                Write-Info "Kurulu .NET SDK kullanılıyor: $candidate"
                return $candidate
            }
        }
        Write-Info "Bu bilgisayarda .NET 10 SDK yok; geçici bir kopya indirilecek."
    }
    return Install-OwnSdk
}

# Kurulacak exe'yi bulur: betiğin yanına konmuş hazır bir exe varsa onu, yoksa kaynak koddan derlenmişini.
function Get-AppExe {
    $prebuilt = Join-Path $PSScriptRoot 'GlanceHUD.exe'
    if (Test-Path $prebuilt) {
        Write-Info "Betiğin yanındaki hazır GlanceHUD.exe kullanılıyor; derleme atlandı."
        return $prebuilt
    }
    if (-not (Test-Path (Join-Path $ProjectDir 'GlanceHUD.csproj'))) {
        throw "Kaynak kod bulunamadı: $ProjectDir. Betiği deponun içindeki windows-kurulum klasöründen çalıştırın."
    }

    $dotnet = Find-Dotnet
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    # Derleme bitince arkada bekleyen yardımcı süreç kalmasın; kalırsa geçici SDK'nın dosyalarını kilitler.
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
    $output = Join-Path $WorkDir 'publish'
    if (Test-Path $output) { Remove-Item $output -Recurse -Force }
    $log = Join-Path $WorkDir 'derleme.log'
    Write-Info "Derleniyor (ilk seferde paketler indirilir, birkaç dakika sürebilir)..."
    $code = Invoke-Logged $dotnet @(
        'publish', $ProjectDir, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:UseSharedCompilation=false', '-o', $output
    ) $log
    $exe = Join-Path $output 'GlanceHUD.exe'
    if ($code -ne 0 -or -not (Test-Path $exe)) {
        Show-LogTail $log
        throw "Derleme başarısız oldu (çıkış kodu $code). Günlük: $log"
    }
    return $exe
}

# İndirilen geçici SDK'yı siler. Önce derlemeden kalan yardımcı süreçleri kapatır, çünkü açık kaldıkları
# sürece Windows dosyaları sildirmez.
function Remove-OwnSdk {
    if (-not (Test-Path $SdkDir)) { return }
    $dotnet = Join-Path $SdkDir 'dotnet.exe'
    if (Test-Path $dotnet) {
        [void](Invoke-Logged $dotnet @('build-server', 'shutdown') (Join-Path $WorkDir 'sdk-kapatma.log'))
    }
    foreach ($attempt in 1..5) {
        Remove-Item $SdkDir -Recurse -Force -ErrorAction SilentlyContinue
        if (-not (Test-Path $SdkDir)) { return }
        Start-Sleep -Seconds 2
    }
    Add-Warning "Geçici .NET SDK silinemedi (yaklaşık 700 MB). Elle silebilirsiniz: $SdkDir"
}

function Stop-App {
    $running = @(Get-Process -Name 'GlanceHUD' -ErrorAction SilentlyContinue)
    if ($running.Count -eq 0) { return }
    Write-Info "Çalışan GlanceHUD kapatılıyor."
    $running | Stop-Process -Force -ErrorAction SilentlyContinue
    foreach ($process in $running) {
        try { [void]$process.WaitForExit(5000) } catch { }
    }
}

function New-Shortcut([string]$LinkPath, [string]$Target) {
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($LinkPath)
    $link.TargetPath = $Target
    $link.WorkingDirectory = Split-Path -Parent $Target
    $link.Description = 'GlanceHUD'
    $link.Save()
}

# Ayar dosyasındaki sağlayıcı, uygulamanın kabul ettiği takma adlarla birlikte. Dosya yoksa, okunamazsa ya da
# değer tanınmıyorsa uygulama gibi claude kabul edilir.
function Get-ConfiguredProvider {
    if (-not (Test-Path $SettingsFile)) { return 'claude' }
    try {
        $json = Get-Content -Path $SettingsFile -Raw -Encoding UTF8 | ConvertFrom-Json
        $property = $json.PSObject.Properties['provider']
        if ($property -and ($property.Value -is [string])) {
            $value = $property.Value.Trim().ToLowerInvariant()
            if (@('claude', 'anthropic') -contains $value) { return 'claude' }
            if (@('openai', 'chatgpt', 'gpt') -contains $value) { return 'openai' }
            if (@('gemini', 'google') -contains $value) { return 'gemini' }
        }
    }
    catch { }
    return 'claude'
}

# Sağlayıcıyı uygulamanın kendisine yazdırır (GlanceHUD.exe --set-provider); ayar dosyasındaki diğer alanlar
# olduğu gibi kalır, dosya yoksa oluşturulur.
function Set-Provider([string]$Name) {
    $process = Start-Process -FilePath $InstallExe -ArgumentList '--set-provider', $Name -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        throw "Sağlayıcı ayar dosyasına yazılamadı (çıkış kodu $($process.ExitCode)). Günlük: $DataDir\glancehud.log"
    }
}

# Kimlik Bilgileri Yöneticisi'nde bu adda bir kayıt var mı? Uygulamanın kendisi gibi CredRead ile bakar;
# cmdkey'in liste çıktısı Windows'un diline ve sürümüne göre değiştiği için ona güvenilmez.
function Test-StoredKey([string]$Target) {
    if (-not ('GlanceHudSetup.Credentials' -as [type])) {
        Add-Type -Namespace GlanceHudSetup -Name Credentials -MemberDefinition @'
[DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

[DllImport("advapi32.dll")]
public static extern void CredFree(IntPtr buffer);
'@
    }
    $credential = [IntPtr]::Zero
    # 1 = CRED_TYPE_GENERIC
    if ([GlanceHudSetup.Credentials]::CredRead($Target, 1, 0, [ref]$credential)) {
        [GlanceHudSetup.Credentials]::CredFree($credential)
        return $true
    }
    return $false
}

# $Info: $ProviderInfo içindeki bir sağlayıcının kaydı.
function Save-Key([string]$Key, [hashtable]$Info) {
    $Key = $Key.Trim()
    if (-not $Key) { return $false }
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & cmdkey.exe "/generic:$($Info.Target)" "/user:$($Info.User)" "/pass:$Key" 2>&1 | Out-Null }
    finally { $ErrorActionPreference = $previous }
    return (Test-StoredKey $Info.Target)
}

# Geçerli sağlayıcının anahtarının nerede olduğunu döndürür: 'kayitli', 'ortam' ya da 'yok'.
# Yalnızca o sağlayıcının kaydına ve ortam değişkenlerine bakar; anahtar başka bir şirkete gitmez.
function Resolve-ApiKey([string]$ProviderId) {
    $info = $ProviderInfo[$ProviderId]
    if ($ApiKey) {
        if (Save-Key $ApiKey $info) {
            Write-Info "$($info.Name) API anahtarı Kimlik Bilgileri Yöneticisi'ne kaydedildi ($($info.Target))."
            return 'kayitli'
        }
        Add-Warning "API anahtarı kaydedilemedi."
    }
    if (Test-StoredKey $info.Target) {
        Write-Info "$($info.Name) API anahtarı Kimlik Bilgileri Yöneticisi'nde zaten kayıtlı ($($info.Target))."
        return 'kayitli'
    }
    foreach ($variable in $info.Variables) {
        foreach ($scope in 'User', 'Machine') {
            if ([Environment]::GetEnvironmentVariable($variable, $scope)) {
                Write-Info "API anahtarı $variable ortam değişkeninden okunacak."
                return 'ortam'
            }
        }
    }
    $canAsk = [Environment]::UserInteractive
    try { if ([Console]::IsInputRedirected) { $canAsk = $false } } catch { $canAsk = $false }
    if ($canAsk) {
        Write-Host "   $($info.Name) API anahtarını yapıştırıp Enter'a basın (yazdıklarınız görünmez)."
        $secure = Read-Host "   Anahtar (şimdilik atlamak için boş bırakın)" -AsSecureString
        $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
        try { $typed = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
        finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
        if ($typed -and (Save-Key $typed $info)) {
            Write-Info "$($info.Name) API anahtarı Kimlik Bilgileri Yöneticisi'ne kaydedildi ($($info.Target))."
            return 'kayitli'
        }
    }
    return 'yok'
}

function Invoke-SelfTest {
    $report = Join-Path $DataDir 'kurulum-oz-test.txt'
    if (Test-Path $report) { Remove-Item $report -Force }
    $process = Start-Process -FilePath $InstallExe -ArgumentList '--selftest', "`"$report`"" -Wait -PassThru
    if (Test-Path $report) {
        Get-Content $report -Encoding UTF8 | Where-Object { $_ -notmatch '^\[PASS\]' } | ForEach-Object { Write-Host "   | $_" }
    }
    if ($process.ExitCode -eq 0) {
        Write-Info "Öz-test geçti. Rapor: $report"
        return $true
    }
    Add-Warning "Öz-test başarısız (çıkış kodu $($process.ExitCode)). Rapor: $report"
    return $false
}

try {
    Write-Host "GlanceHUD kurulumu"

    Write-Step "1/6 Bilgisayar denetleniyor"
    if (-not [Environment]::Is64BitOperatingSystem) { throw "GlanceHUD 64 bit Windows gerektirir." }
    $build = [Environment]::OSVersion.Version.Build
    Write-Info "Windows derlemesi $build"
    if ($build -lt 19041) {
        Add-Warning "Bu Windows sürümü eski (2004 öncesi). Yazı, ekran kayıtlarında gizlenmek yerine siyah kutu olarak görünebilir."
    }
    New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null

    Write-Step "2/6 Uygulama hazırlanıyor"
    $builtExe = Get-AppExe

    Write-Step "3/6 Kuruluyor"
    Stop-App
    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    Copy-Item -Path $builtExe -Destination $InstallExe -Force
    # İnternetten indirilmiş bir exe ise Windows'un "bu dosya başka bilgisayardan geldi" işaretini kaldırır.
    Unblock-File -Path $InstallExe -ErrorAction SilentlyContinue
    Write-Info "Kuruldu: $InstallExe"
    New-Shortcut $StartMenuLink $InstallExe
    Write-Info "Başlat menüsü kısayolu oluşturuldu."
    if ($NoAutostart) {
        if (Test-Path $StartupLink) { Remove-Item $StartupLink -Force }
        Write-Info "Otomatik başlatma kapalı."
    }
    else {
        New-Shortcut $StartupLink $InstallExe
        Write-Info "Windows açılışında otomatik başlayacak."
    }
    if (-not $KeepSdk) { Remove-OwnSdk }
    $publishDir = Join-Path $WorkDir 'publish'
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force -ErrorAction SilentlyContinue }
    if ($Provider) {
        Set-Provider $Provider
        Write-Info "Sağlayıcı ayar dosyasına yazıldı: $Provider"
    }

    Write-Step "4/6 API anahtarı"
    if ($Provider) { $activeProvider = $Provider }
    else { $activeProvider = Get-ConfiguredProvider }
    $activeInfo = $ProviderInfo[$activeProvider]
    Write-Info "Sağlayıcı: $($activeInfo.Name)"
    $keyState = Resolve-ApiKey $activeProvider

    Write-Step "5/6 Öz-test"
    $selfTestPassed = $null
    if ($NoSelfTest) { Write-Info "Atlandı." }
    else { $selfTestPassed = Invoke-SelfTest }

    Write-Step "6/6 Başlatılıyor"
    if ($NoStart) { Write-Info "Atlandı. Başlatmak için: $InstallExe" }
    else {
        Start-Process -FilePath $InstallExe
        Start-Sleep -Seconds 2
        if (Get-Process -Name 'GlanceHUD' -ErrorAction SilentlyContinue) { Write-Info "GlanceHUD çalışıyor." }
        else { Add-Warning "GlanceHUD başlatıldı ama çalışır görünmüyor. Günlük: $DataDir\glancehud.log" }
    }

    Write-Host "`n== SONUÇ"
    Write-Host "   KURULDU: $InstallExe"
    if ($selfTestPassed -eq $true) { Write-Host "   ÖZ-TEST: geçti" }
    elseif ($selfTestPassed -eq $false) { Write-Host "   ÖZ-TEST: BAŞARISIZ (yukarıdaki satırlara bakın)" }
    Write-Host "   SAĞLAYICI: $($activeInfo.Name)"
    if ($keyState -eq 'yok') {
        Write-Host "   EKSİK: $($activeInfo.Name) API anahtarı kayıtlı değil. Uygulama anahtar olmadan yanıt veremez."
        Write-Host "          Kullanıcı kendi Komut İstemi'nde şunu çalıştırmalı (anahtarı sorar, ekranda göstermez):"
        Write-Host "          cmdkey /generic:$($activeInfo.Target) /user:$($activeInfo.User) /pass"
    }
    else { Write-Host "   API ANAHTARI: hazır" }
    foreach ($warning in $script:Warnings) { Write-Host "   UYARI: $warning" }
    Write-Host "   Kullanım: Ctrl+I ekranı yakalayıp sorar, Ctrl+, yanıtı gösterir/gizler, Ctrl+Alt+K kapatır."
    exit 0
}
catch {
    Write-Host "`n== SONUÇ"
    Write-Host "   KURULUM BAŞARISIZ: $($_.Exception.Message)"
    Write-Host "   Günlükler: $WorkDir"
    exit 1
}
