@echo off
cd /d "%~dp0"
echo Stopping old QuickSnip.exe if running...
taskkill /f /im QuickSnip.exe >nul 2>&1
timeout /t 1 /nobreak >nul
echo Generating app.ico logo...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make_icon.ps1" > build_log.txt 2>&1
if %errorlevel% neq 0 (
    echo Icon generation FAILED!
    type build_log.txt
    pause
    exit /b 1
)
echo Compiling QuickSnip.exe...
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /utf8output /codepage:65001 /target:winexe /optimize+ /win32manifest:app.manifest /win32icon:app.ico /out:QuickSnip.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll QuickSnip.cs > build_log.txt 2>&1
if %errorlevel% equ 0 (
    echo Build succeeded! Launching QuickSnip.exe...
    del /q build_log.txt >nul 2>&1
    start "" "%~dp0QuickSnip.exe"
) else (
    echo Build FAILED! See error below:
    type build_log.txt
    pause
)
