[CmdletBinding()]
param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'src\build.ps1') }
$build = Join-Path $PSScriptRoot 'build'
$exe = Join-Path $build 'NetworkAssistant.exe'
$version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid release version' }
$zip = Join-Path $build "NetworkAssistant-v$version-win.zip"
$manifest = Join-Path $build 'SHA256SUMS.txt'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream = [IO.File]::Open($zip,[IO.FileMode]::Create,[IO.FileAccess]::Write,[IO.FileShare]::None)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$exe,'NetworkAssistant.exe')
        foreach ($name in 'README.md','docs/main.png','docs/nodes.png','docs/widget.png','docs/device.png','docs/quota.png','docs/quota-warning.png') {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $PSScriptRoot $name),$name)
        }
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }
$sums = foreach ($asset in $exe,$zip) {
    $hash = Get-FileHash -Algorithm SHA256 -LiteralPath $asset
    $hash.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($asset)
}
[IO.File]::WriteAllLines($manifest,[string[]]$sums,[System.Text.UTF8Encoding]::new($false))
$sums
