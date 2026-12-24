# Optional bridge, kept separate from the single-file island.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$root=Split-Path -Parent $PSScriptRoot
$target=Join-Path $root 'build'
[void](New-Item -ItemType Directory -Force -Path $target)
$file=Join-Path $target 'FlowIsland-downloads.zip'
$paths=@('browser/README.md','browser/Setup.ps1','browser/NativeHost.cs',
    'browser/extension/manifest.json','browser/extension/downloads.js',
    'src/DownloadProgress.cs','tests/BrowserDownloadProgress.ps1')
$temporary=Join-Path $target ("download-package-" + [guid]::NewGuid().ToString("N") + ".zip")
try {
    $zip=[IO.Compression.ZipFile]::Open($temporary,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($relative in $paths) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $root $relative),$relative)
        }
    } finally { $zip.Dispose() }
    Copy-Item -LiteralPath $temporary -Destination $file -Force
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
}
