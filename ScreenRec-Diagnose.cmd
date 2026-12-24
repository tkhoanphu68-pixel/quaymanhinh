@echo off
setlocal EnableExtensions DisableDelayedExpansion
title ScreenRec diagnostics
set "APPDIR=%~dp0"
set "LOGDIR=%APPDATA%\ScreenRec"
set "TEST=1"
if not exist "%APPDIR%ScreenRec.exe" (
    rem Also allow a read-only check of an older installed version from the source ZIP.
    set "TEST=0"
    for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenRec" /v InstallLocation 2^>nul') do if /i "%%A"=="REG_SZ" set "APPDIR=%%B\"
)
if not exist "%APPDIR%ScreenRec.exe" (
    echo ScreenRec.exe not found. Run this file from the ScreenRec installation folder.
    pause
    exit /b 1
)
if not exist "%LOGDIR%" mkdir "%LOGDIR%"
if not exist "%LOGDIR%" (
    echo Could not create the diagnostic folder.
    pause
    exit /b 1
)
set "SYSTEMDIR=%SystemRoot%\System32"
if exist "%SystemRoot%\Sysnative\kernel32.dll" set "SYSTEMDIR=%SystemRoot%\Sysnative"
set "REPORT=%LOGDIR%\diagnose.txt"
> "%REPORT%" echo ScreenRec diagnostics
>> "%REPORT%" ver
>> "%REPORT%" echo OS architecture %PROCESSOR_ARCHITECTURE% %PROCESSOR_ARCHITEW6432%
for %%F in (ScreenRec.exe ScreenRec.dll ScreenRec.runtimeconfig.json ScreenRec.deps.json ScreenRecorderLib.dll hostfxr.dll coreclr.dll System.Windows.Forms.dll) do (
    if exist "%APPDIR%%%F" (>> "%REPORT%" echo OK %%F) else (>> "%REPORT%" echo MISSING %%F - reinstall ScreenRec)
)
for %%F in (msvcp140.dll concrt140.dll vcruntime140.dll vcruntime140_1.dll) do (
    if exist "%APPDIR%%%F" (>> "%REPORT%" echo Local %%F) else if exist "%SYSTEMDIR%\%%F" (>> "%REPORT%" echo System %%F) else (>> "%REPORT%" echo MISSING %%F - install Microsoft Visual C++ v14 x64)
)
for %%F in (mf.dll mfplat.dll mfreadwrite.dll) do (
    if exist "%SYSTEMDIR%\%%F" (>> "%REPORT%" echo System %%F) else (>> "%REPORT%" echo MISSING %%F - check Media Feature Pack on Windows N)
)
if "%TEST%"=="0" goto finish
echo Testing the main window. No recording will be started.
set "COREHOST_TRACE=1"
set "COREHOST_TRACEFILE=%LOGDIR%\host-trace.txt"
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $p=Start-Process -FilePath (Join-Path $env:APPDIR 'ScreenRec.exe') -WorkingDirectory $env:APPDIR -ArgumentList '--smoke-test' -PassThru; if (!$p.WaitForExit(30000)) {exit 124}; exit $p.ExitCode"
set "RC=%ERRORLEVEL%"
>> "%REPORT%" echo Window startup exit code = %RC% (0 means success, 124 means timeout)
:finish
type "%REPORT%"
echo.
echo Report saved to "%REPORT%"
echo Only share the summary above. Detailed logs can contain private folder names.
pause
endlocal
