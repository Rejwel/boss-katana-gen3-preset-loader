@echo off
rem Double-click to build out\KatanaPresetLoader.exe. Nothing to install, the compiler comes with Windows.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
if errorlevel 1 (
    pause
    exit /b 1
)
