@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0fakedemo.ps1" hlae
if errorlevel 1 pause
