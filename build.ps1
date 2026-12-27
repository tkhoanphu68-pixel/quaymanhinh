[CmdletBinding()]
param([string]$Version='4.0.0',[switch]$Installer,[switch]$CI)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (-not [Environment]::Is64BitProcess) { throw 'Use x64 PowerShell.' }
function Confirm-BuildStep([string]$label) {
    if ($LASTEXITCODE -ne 0) { throw "$label failed with code $LASTEXITCODE" }
}
$vswhere="${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$tools=& $vswhere -latest -products '*' -version '[17.0,18.0)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$tools) { throw 'Install VS 2022 C++ desktop tools, v143 C++/CLI, C++ ATL, Windows SDK and .NET 4.8 targeting pack.' }
$msbuild=Join-Path $tools 'MSBuild\Current\Bin\MSBuild.exe'
$build=Join-Path $PSScriptRoot 'obj\native4'
cmake -S native -B $build -G 'Visual Studio 17 2022' -A x64
Confirm-BuildStep 'CMake'
cmake --build $build --config Release --target Visuals FeaturePage UpdateAgent AudioTests --parallel 3
Confirm-BuildStep 'Native modules'
& "$build\Release\AudioTests.exe"
Confirm-BuildStep 'Audio tests'
$sources=Join-Path $build 'rec'
$vendor=Join-Path $PSScriptRoot 'native\vendor\rec-6.6.0.zip'
if ((Get-FileHash $vendor -Algorithm SHA256).Hash -ne "60f01fe9241adb726b066f7e9f1d4832fa088813c31384090cd5f1214192a204") {throw 'Invalid ScreenRecorderLib archive'}
Expand-Archive -LiteralPath $vendor -DestinationPath $sources -Force
Copy-Item -Path 'native\rec\*' -Destination $sources -Recurse -Force
& $msbuild "$sources\ScreenRecorderLib\ScreenRecorderLib.vcxproj" /m:2 /v:minimal /p:Configuration=Release /p:Platform=x64 /p:PlatformTarget=x64 /p:BuildProjectReferences=true
Confirm-BuildStep 'ScreenRecorderLib'
$lib=(Resolve-Path "$sources\ScreenRecorderLib\bin\x64\Release\ScreenRecorderLib.dll").Path
dotnet run --project tests/Checks.csproj -c Release
Confirm-BuildStep 'Regression tests'
if (Test-Path app) { throw 'Output directory app already exists. Move it before building.' }
dotnet publish ScreenRec.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true "-p:Version=$Version" "-p:RecorderPath=$lib" -o app
Confirm-BuildStep 'Publish'
if ((Get-FileHash $lib).Hash -ne (Get-FileHash app/ScreenRecorderLib.dll).Hash) {throw 'Unexpected capture engine in app.'}
foreach($name in 'FeaturePage.dll','UpdateAgent.exe','Visuals.dll') {Copy-Item "$build\Release\$name" app}
Copy-Item Assets/AppLogo.png app/Notification.png
Copy-Item licenses app/licenses -Recurse
& ./Installer/copy-runtime.ps1 -AppDir app -Required
if ($Installer -or $CI) {
    dotnet build Installer/Installer.csproj -c Release "-p:Version=$Version" -o setup
    Confirm-BuildStep 'Installer'
    if (!$CI) {
        Copy-Item setup/ScreenRec-Setup.exe app/Uninstall.exe -Force
        Compress-Archive -Path 'app\*' -DestinationPath payload.zip -Force
        & ./Installer/append-payload.ps1 -Exe setup/ScreenRec-Setup.exe -Zip payload.zip
    }
}
