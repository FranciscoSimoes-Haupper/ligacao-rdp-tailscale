@echo off
setlocal
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Configurar-Tailscale-RDP.ps1" %*
set "config_result=%errorlevel%"
echo.
pause
exit /b %config_result%
