@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo Install the .NET 10 SDK first: https://dotnet.microsoft.com/download/dotnet/10.0 & pause & exit /b 1)
dotnet publish SurroundPlayer.csproj -c Release --self-contained -o dist
if errorlevel 1 (echo BUILD FAILED) else (echo DONE - the app is dist\SurroundPlayer.exe)
pause
