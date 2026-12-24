# Use the release CRT redistributables installed by Visual Studio or Build Tools.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$AppDir,
    [switch]$Required
)
$ErrorActionPreference = 'Stop'
$AppDir = (Resolve-Path -LiteralPath $AppDir).Path
$requiredFiles = @('msvcp140.dll','concrt140.dll','vcruntime140.dll','vcruntime140_1.dll')
foreach ($file in @('ScreenRec.exe','ScreenRec.dll','ScreenRec.runtimeconfig.json','ScreenRec.deps.json','ScreenRecorderLib.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $AppDir $file) -PathType Leaf)) { throw "Incomplete publish output. Missing $file" }
}

$roots = @()
if ($env:VCToolsRedistDir) { $roots += $env:VCToolsRedistDir }
if (${env:ProgramFiles(x86)}) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        foreach ($vs in @(& $vswhere -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)) {
            $base = Join-Path $vs 'VC\Redist\MSVC'
            if (Test-Path -LiteralPath $base) {
                $roots += @(Get-ChildItem -LiteralPath $base -Directory |
                    Where-Object { $_.Name -match '^\d+(\.\d+){2,3}$' } |
                    Sort-Object { [version]$_.Name } -Descending | ForEach-Object { $_.FullName })
            }
        }
    }
}

foreach ($root in $roots) {
    $x64 = Join-Path $root 'x64'
    if (!(Test-Path -LiteralPath $x64)) { continue }
    foreach ($crt in @(Get-ChildItem -LiteralPath $x64 -Directory -Filter 'Microsoft.VC*.CRT')) {
        if ($crt.Name -notmatch '^Microsoft\.VC14\d\.CRT$') { continue }
        $dlls = @(Get-ChildItem -LiteralPath $crt.FullName -File -Filter '*.dll')
        if (@($requiredFiles | Where-Object { $_ -notin $dlls.Name }).Count -gt 0) { continue }
        foreach ($dll in $dlls) { Copy-Item -LiteralPath $dll.FullName -Destination $AppDir -Force }
        foreach ($file in $requiredFiles) {
            if (!(Test-Path -LiteralPath (Join-Path $AppDir $file) -PathType Leaf)) { throw "Could not package $file" }
        }
        Write-Host "Included x64 VC++ runtime from $($crt.FullName)"
        return
    }
}

$message = 'No complete Visual C++ x64 redistributable folder found. Install the Visual Studio C++ x64 tools, or set VCToolsRedistDir.'
if ($Required) { throw $message }
Write-Warning "$message Users of this local build need the Microsoft Visual C++ v14 Redistributable (x64)."
