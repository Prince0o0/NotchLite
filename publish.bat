@echo off
rem Build a single double-clickable NotchLite.exe into the "app" folder.
rem Needs the .NET 10 SDK (you already have it). Run: double-click this file.
cd /d "%~dp0"

echo Closing any running NotchLite so the exe can be replaced...
rem Ask it to close politely first so the tray icon is removed, then force it if it is still running.
tasklist /fi "imagename eq NotchLite.exe" 2>nul | find /i "NotchLite.exe" >nul
if not errorlevel 1 (
    taskkill /im NotchLite.exe >nul 2>&1
    timeout /t 2 /nobreak >nul
    taskkill /f /im NotchLite.exe >nul 2>&1
)

echo Building NotchLite.exe ...
dotnet publish NotchLite.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o "%~dp0app"
if errorlevel 1 (
    echo.
    echo BUILD FAILED - read the messages above.
    pause
    exit /b 1
)

echo.
echo Done: %~dp0app\NotchLite.exe
echo Double-click it to run. Turn on "Open with Windows" in Settings (tray icon ^> Settings) to start it automatically.
pause
