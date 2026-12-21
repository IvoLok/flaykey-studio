@echo off
setlocal
rem Removes what install.cmd added: the installed program, its Start menu shortcut, and starting with Windows if that
rem points at the installed copy. Your settings, profiles and backups in %LOCALAPPDATA%\KeyboardStudio are kept.

if not defined KBSTUDIO_INSTALL_DIR set "KBSTUDIO_INSTALL_DIR=%LOCALAPPDATA%\Programs\KeyboardStudio"
if not defined KBSTUDIO_MENU_DIR set "KBSTUDIO_MENU_DIR=%APPDATA%\Microsoft\Windows\Start Menu\Programs"
set "EXE=%KBSTUDIO_INSTALL_DIR%\KeyGlowStudio.exe"
rem The program was KeyboardStudio.exe up to 1.0.
set "OLDEXE=%KBSTUDIO_INSTALL_DIR%\KeyboardStudio.exe"

powershell -NoProfile -Command "if (Get-Process KeyGlowStudio, KeyboardStudio -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $env:EXE -or $_.Path -eq $env:OLDEXE }) { exit 1 }"
if errorlevel 1 (
    echo KeyGlow Studio is running. Quit it from its tray icon ^(right-click, Exit^), then run this again.
    exit /b 1
)

if not defined KBSTUDIO_NO_AUTOSTART (
    powershell -NoProfile -Command "$k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; $v = (Get-ItemProperty $k -ErrorAction SilentlyContinue).KeyboardStudio; if ($v -and ($v.Contains($env:EXE) -or $v.Contains($env:OLDEXE))) { Remove-ItemProperty $k -Name KeyboardStudio; Write-Output 'KeyGlow Studio no longer starts with Windows.' }"
)
if exist "%KBSTUDIO_MENU_DIR%\KeyGlow Studio.lnk" del "%KBSTUDIO_MENU_DIR%\KeyGlow Studio.lnk"
if exist "%KBSTUDIO_MENU_DIR%\Keyboard Studio.lnk" del "%KBSTUDIO_MENU_DIR%\Keyboard Studio.lnk"
if exist "%KBSTUDIO_INSTALL_DIR%" rmdir /s /q "%KBSTUDIO_INSTALL_DIR%"

echo KeyGlow Studio was removed. Your settings are still in %LOCALAPPDATA%\KeyboardStudio; delete that folder too if you won't use it again.
