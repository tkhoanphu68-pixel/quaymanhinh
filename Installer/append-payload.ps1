# Appends payload.zip to the finished installer:  [exe][zip][int64 zipLength][int64 magic]
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$Zip
)
$len = (Get-Item $Zip).Length
$fs = [System.IO.File]::Open($Exe, [System.IO.FileMode]::Append)
try {
    $in = [System.IO.File]::OpenRead($Zip)
    try { $in.CopyTo($fs) } finally { $in.Dispose() }
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([int64]$len)
    $bw.Write([int64]0x53435245435A4950)
    $bw.Flush()
} finally { $fs.Dispose() }
Write-Host "Payload appended: $len bytes"
