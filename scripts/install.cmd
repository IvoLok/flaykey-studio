@echo off
setlocal
rem Builds FlayKey Studio from this folder and installs it for the current user (no admin rights needed):
rem   - %LOCALAPPDATA%\Programs\KeyboardStudio\FlayKeyStudio.exe
rem   - a "FlayKey Studio" Start menu shortcut
rem   - if FlayKey Studio already starts with Windows, that now starts the installed copy
rem Settings stay where they are (%LOCALAPPDATA%\KeyboardStudio). Run this again to update; uninstall.cmd removes it.
rem Needs the .NET 8 SDK to build; the installed app needs the .NET 8 Desktop Runtime (part of the SDK).

cd /d "%~dp0.."
if not defined KBSTUDIO_INSTALL_DIR set "KBSTUDIO_INSTALL_DIR=%LOCALAPPDATA%\Programs\KeyboardStudio"
if not defined KBSTUDIO_MENU_DIR set "KBSTUDIO_MENU_DIR=%APPDATA%\Microsoft\Windows\Start Menu\Programs"
set "EXE=%KBSTUDIO_INSTALL_DIR%\FlayKeyStudio.exe"
rem The program was KeyboardStudio.exe up to 1.0, and KeyGlowStudio.exe up to 1.2.
set "OLDEXE=%KBSTUDIO_INSTALL_DIR%\KeyboardStudio.exe"
set "OLDEXE2=%KBSTUDIO_INSTALL_DIR%\KeyGlowStudio.exe"
set "PUB=%TEMP%\KeyboardStudio-publish"

where dotnet >nul 2>nul || (
    echo The .NET 8 SDK is needed to build FlayKey Studio: https://dotnet.microsoft.com/download/dotnet/8.0
    exit /b 1
)

powershell -NoProfile -Command "if (Get-Process FlayKeyStudio, KeyGlowStudio, KeyboardStudio -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $env:EXE -or $_.Path -eq $env:OLDEXE -or $_.Path -eq $env:OLDEXE2 }) { exit 1 }"
if errorlevel 1 (
    echo The installed FlayKey Studio is running. Quit it from its tray icon ^(right-click, Exit^), then run this again.
    exit /b 1
)

echo Running the tests...
dotnet run -c Release --project tests\KeyboardStudio.Tests -v q > "%TEMP%\KeyboardStudio-tests.txt" 2>&1
if errorlevel 1 (
    type "%TEMP%\KeyboardStudio-tests.txt"
    echo.
    echo The tests failed or couldn't be built ^(see above^), so nothing was installed.
    exit /b 1
)

echo Building...
if exist "%PUB%" rmdir /s /q "%PUB%"
dotnet publish src\KeyboardStudio -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o "%PUB%" -nologo -v q
if errorlevel 1 (
    echo The build failed, so nothing was installed.
    exit /b 1
)

echo Installing to %KBSTUDIO_INSTALL_DIR%...
if not exist "%KBSTUDIO_INSTALL_DIR%" mkdir "%KBSTUDIO_INSTALL_DIR%"
copy /y "%PUB%\FlayKeyStudio.exe" "%EXE%" >nul || (
    echo Couldn't copy the program. Is the installed copy still running?
    exit /b 1
)
rem An app from before a rename restarts its old name after updating: that copy gets the new build too,
rem hands over to FlayKeyStudio.exe when it starts, and FlayKeyStudio.exe deletes it.
if exist "%OLDEXE%" copy /y "%EXE%" "%OLDEXE%" >nul
if exist "%OLDEXE2%" copy /y "%EXE%" "%OLDEXE2%" >nul
rmdir /s /q "%PUB%"
(echo %CD%)> "%KBSTUDIO_INSTALL_DIR%\source.txt"

rem The shortcut was called "Keyboard Studio", then "KeyGlow Studio", before the renames.
if exist "%KBSTUDIO_MENU_DIR%\Keyboard Studio.lnk" del "%KBSTUDIO_MENU_DIR%\Keyboard Studio.lnk"
if exist "%KBSTUDIO_MENU_DIR%\KeyGlow Studio.lnk" del "%KBSTUDIO_MENU_DIR%\KeyGlow Studio.lnk"
powershell -NoProfile -Command "$s = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $env:KBSTUDIO_MENU_DIR 'FlayKey Studio.lnk')); $s.TargetPath = $env:EXE; $s.WorkingDirectory = $env:KBSTUDIO_INSTALL_DIR; $s.Description = 'FlayKey Studio'; $s.Save()"

if not defined KBSTUDIO_NO_AUTOSTART (
    reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v KeyboardStudio >nul 2>nul && (
        reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v KeyboardStudio /t REG_SZ /d "\"%EXE%\" --minimized" /f >nul
        echo Starting with Windows now starts the installed copy.
    )
)

echo.
echo Done. Start "FlayKey Studio" from the Start menu.
echo If another copy is open ^(for example from Visual Studio^), quit that one first; only one runs at a time.
