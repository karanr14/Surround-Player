@echo off
set "ROOT=D:\projects\dotnet"
set "DOTNET_ROOT=%ROOT%"
set "PATH=%ROOT%;%PATH%"
set "DOTNET_CLI_HOME=%ROOT%\home"
set "NUGET_PACKAGES=%ROOT%\nuget\packages"
set "NUGET_HTTP_CACHE_PATH=%ROOT%\nuget\http"
set "NUGET_PLUGINS_CACHE_PATH=%ROOT%\nuget\plugins"
set "NUGET_SCRATCH=%ROOT%\nuget\scratch"
set "TEMP=%ROOT%\temp"
set "TMP=%ROOT%\temp"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
if not exist "%TEMP%" mkdir "%TEMP%"

if not exist "%ROOT%\sdk\10.*" (
  echo Downloading .NET 10 SDK to %ROOT% ...
  powershell -NoProfile -ExecutionPolicy Bypass -Command "iwr -UseBasicParsing https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\di.ps1; & $env:TEMP\di.ps1 -Channel 10.0 -InstallDir $env:ROOT"
)

cd /d "%~dp0"
"%ROOT%\dotnet.exe" publish SurroundPlayer.csproj -c Release --self-contained -o dist
if errorlevel 1 (echo BUILD FAILED - send a screenshot of the errors) else (echo DONE - opening dist folder & start "" "%~dp0dist")
pause
