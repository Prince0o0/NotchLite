@echo off
rem Build a copy to give to friends: ONE NotchLite.exe that already contains the .NET runtime,
rem so it runs on a PC that has no .NET installed. Output: share\NotchLite-win-x64.zip
rem (Bigger file than publish.bat because the runtime is inside. publish.bat is still the quick one for yourself.)
cd /d "%~dp0"

echo Closing any running NotchLite ...
tasklist /fi "imagename eq NotchLite.exe" 2>nul | find /i "NotchLite.exe" >nul
if not errorlevel 1 (
    taskkill /im NotchLite.exe >nul 2>&1
    timeout /t 2 /nobreak >nul
    taskkill /f /im NotchLite.exe >nul 2>&1
)

if exist "%~dp0share" rmdir /s /q "%~dp0share"
echo Building self-contained NotchLite.exe (takes a minute) ...
dotnet publish NotchLite.csproj -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o "%~dp0share\NotchLite"
if errorlevel 1 (
    echo.
    echo BUILD FAILED - read the messages above.
    pause
    exit /b 1
)

copy /y "%~dp0LICENSE" "%~dp0share\NotchLite\LICENSE.txt" >nul
copy /y "%~dp0README.md" "%~dp0share\NotchLite\README.md" >nul

echo Zipping ...
powershell -NoProfile -Command "Compress-Archive -Path '%~dp0share\NotchLite' -DestinationPath '%~dp0share\NotchLite-win-x64.zip' -Force"
if errorlevel 1 (
    echo ZIP FAILED
    pause
    exit /b 1
)

echo.
echo Done: %~dp0share\NotchLite-win-x64.zip
echo Send that zip to your friend. They unzip it and double-click NotchLite.exe (no .NET needed).
pause
