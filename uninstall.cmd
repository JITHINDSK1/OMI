@echo off
setlocal enabledelayedexpansion
title OMI Uninstaller

echo =======================================================
echo               OMI Uninstallation
echo =======================================================
echo.

:: 1. Check for administrative privileges and elevate if needed
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo [i] Requesting Administrator privileges...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process cmd.exe -ArgumentList '/c \"\"%~f0\"\"' -Verb RunAs" >nul 2>&1
    if %errorLevel% neq 0 (
        echo [!] Could not automatically prompt for Administrator elevation.
        echo     Please right-click 'uninstall.cmd' and select 'Run as administrator'.
        echo.
        pause
    )
    exit /b
)

:: 2. Stop running instances
echo [1/4] Checking for running instances...
powershell -NoProfile -Command "if (Get-Process -Name OMI,Ohman -ErrorAction SilentlyContinue) { exit 1 }; exit 0"
if errorlevel 1 (
    echo Exit OMI or Ohman from the tray before continuing.
    pause
    exit /b 1
)

:: 3. Remove scheduled tasks
echo [2/4] Removing autostart tasks...
schtasks /Delete /TN "OMI" /F >nul 2>&1
schtasks /Delete /TN "Ohman" /F >nul 2>&1

:: 4. Remove shortcuts
echo [3/4] Removing shortcuts...
del /F /Q "%APPDATA%\Microsoft\Windows\Start Menu\Programs\OMI.lnk" >nul 2>&1
del /F /Q "%USERPROFILE%\Desktop\OMI.lnk" >nul 2>&1
del /F /Q "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Ohman.lnk" >nul 2>&1
del /F /Q "%USERPROFILE%\Desktop\Ohman.lnk" >nul 2>&1

:: 5. Remove program files
echo [4/4] Removing installed files...
set "INSTALL_DIR=%ProgramFiles%\OMI"
if exist "%INSTALL_DIR%" (
    rmdir /S /Q "%INSTALL_DIR%" >nul 2>&1
)
echo Settings and legacy installations are kept for rollback.
echo To delete OMI settings, use Settings - Reset before uninstalling.
echo.
echo =======================================================
echo         OMI was successfully uninstalled!
echo =======================================================
echo.
timeout /t 3 /nobreak >nul
exit /b 0
