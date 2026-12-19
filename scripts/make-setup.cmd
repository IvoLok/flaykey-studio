@echo off
setlocal
rem Makes publish\KeyboardStudio-Setup.exe: one file that installs KeyGlow Studio for the current user (no admin
rem rights), with a Start menu shortcut and an entry under Settings > Apps to uninstall it. Runs the tests first.
rem The app is published self-contained and the setup runs on .NET Framework 4.8, so the PC needs nothing installed.

cd /d "%~dp0.."
set "PUB=%TEMP%\KeyboardStudio-setup-build"

where dotnet >nul 2>nul || (
    echo The .NET 8 SDK is needed: https://dotnet.microsoft.com/download/dotnet/8.0
    exit /b 1
)

echo Running the tests...
dotnet run -c Release --project tests\KeyboardStudio.Tests -v q > "%TEMP%\KeyboardStudio-tests.txt" 2>&1
if errorlevel 1 (
    type "%TEMP%\KeyboardStudio-tests.txt"
    echo.
    echo The tests failed or couldn't be built ^(see above^), so no setup was made.
    exit /b 1
)

echo Building the program...
if exist "%PUB%" rmdir /s /q "%PUB%"
rem Self-contained (the .NET runtime is inside), so the PCs it's shared to need nothing else installed.
dotnet publish src\KeyboardStudio -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "%PUB%\app" -nologo -v q
if errorlevel 1 (
    echo The build failed, so no setup was made.
    exit /b 1
)

echo Building the setup...
rem The setup itself targets .NET Framework 4.8 (in every Windows 10/11), so it is a plain build.
dotnet build src\Setup -c Release -p:DebugType=none "-p:AppExe=%PUB%\app\KeyboardStudio.exe" -o "%PUB%\setup" -nologo -v q
if errorlevel 1 (
    echo The setup build failed.
    exit /b 1
)

if not exist publish mkdir publish
copy /y "%PUB%\setup\KeyboardStudio-Setup.exe" publish\KeyboardStudio-Setup.exe >nul || exit /b 1
rmdir /s /q "%PUB%"
echo.
echo Done: %CD%\publish\KeyboardStudio-Setup.exe
