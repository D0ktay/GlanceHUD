# Runs the GlanceCore tests, then publishes a self-contained single-file GlanceHUD.exe (win-x64) into
# windows\build\. Quiet on success; full logs go to windows\build\logs\.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
New-Item -ItemType Directory -Force -Path 'build\logs' | Out-Null

dotnet test tests\GlanceCore.Tests -c Release *> build\logs\test.log
if ($LASTEXITCODE -ne 0) {
    Select-String -Path build\logs\test.log -Pattern 'Failed |error|Passed!|Failed!' | Select-Object -Last 40 | ForEach-Object { $_.Line }
    Write-Host 'Tests failed. Full log: windows\build\logs\test.log'
    exit 1
}
Select-String -Path build\logs\test.log -Pattern 'Passed!|Failed!' | Select-Object -Last 1 | ForEach-Object { $_.Line }

dotnet publish src\GlanceHUD -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o build *> build\logs\publish.log
if ($LASTEXITCODE -ne 0) {
    Select-String -Path build\logs\publish.log -Pattern 'error' | Select-Object -First 40 | ForEach-Object { $_.Line }
    Write-Host 'Publish failed. Full log: windows\build\logs\publish.log'
    exit 1
}
$size = [math]::Round((Get-Item build\GlanceHUD.exe).Length / 1MB, 1)
Write-Host "Built windows\build\GlanceHUD.exe ($size MB)"
