@echo off
REM Yeu cau: .NET 8 SDK  (https://dotnet.microsoft.com/download/dotnet/8.0)
dotnet publish ScreenRec.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained false -o publish
echo.
echo Xong! Chay: publish\ScreenRec.exe
pause
