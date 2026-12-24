@echo off
REM Yeu cau: .NET 8 SDK  (https://dotnet.microsoft.com/download/dotnet/8.0)
dotnet publish ScreenRec.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o publish || goto :err
powershell -NoProfile -ExecutionPolicy Bypass -File Installer\copy-runtime.ps1 -AppDir publish || goto :err
echo.
echo Xong! Chay: publish\ScreenRec.exe
pause
exit /b 0
:err
echo Build failed.
pause
exit /b 1
