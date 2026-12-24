@echo off
REM Build the app + the installer on your own PC. Needs the .NET 8 SDK.
dotnet publish ScreenRec.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o publish-selfcontained || goto :err
powershell -NoProfile -ExecutionPolicy Bypass -File Installer\copy-runtime.ps1 -AppDir publish-selfcontained || goto :err
powershell -NoProfile -Command "Compress-Archive -Path 'publish-selfcontained\*' -DestinationPath 'payload.zip' -Force" || goto :err
dotnet build Installer\Installer.csproj -c Release -o installer-out || goto :err
powershell -NoProfile -ExecutionPolicy Bypass -File Installer\append-payload.ps1 -Exe installer-out\ScreenRec-Setup.exe -Zip payload.zip || goto :err
echo.
echo Done! Installer: installer-out\ScreenRec-Setup.exe
pause
exit /b 0
:err
echo Build failed.
pause
exit /b 1
