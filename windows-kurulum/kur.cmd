@echo off
rem GlanceHUD kurulumu: kur.ps1 betigini calistirir. Cift tiklayarak acilabilir.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0kur.ps1" %*
echo.
pause
