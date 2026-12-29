# Windows PowerShell 5.1. Package the tested binary with the source tree, never the build directory.
param([string]$BuildDir)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$out = if ($BuildDir) { (Resolve-Path -LiteralPath $BuildDir).Path } else { Join-Path $root 'build' }
$exe = Join-Path $out 'FlowIsland.exe'
if (![IO.File]::Exists($exe)) { throw 'Build FlowIsland.exe with build.ps1 first.' }
$entries = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'public-files.txt') -Encoding UTF8)
$known = @{}
foreach ($item in $entries) {
    if (!$item -or $item -match '(^/|(^|/)\.\.?(/|$)|[:\\]|^build/)' -or $known.ContainsKey($item)) {
        throw "Invalid public file: $item"
    }
    $file = Get-Item -Force -LiteralPath (Join-Path $root $item)
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Not a regular public file: $item"
    }
    $known[$item] = $true
}
# Fail closed if a compiler or Ubuntu packager could include unlisted code.
foreach ($folder in 'src','tests','tests/fixtures','tools','ubuntu/flowisland','ubuntu/tests') {
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root $folder) -File) {
        if ($file.Extension -in '.cs','.py','.ps1' -and !$known.ContainsKey("$folder/$($file.Name)")) {
            throw "Review before packaging: $folder/$($file.Name) is absent from tools/public-files.txt"
        }
    }
}
$entries += 'build/FlowIsland.exe'
$target = Join-Path $out 'FlowIsland-source-win-x64.zip'
$stage = Join-Path $out ('source-' + [guid]::NewGuid().ToString('N') + '.zip')
try {
    $zip = [IO.Compression.ZipFile]::Open($stage, [IO.Compression.ZipArchiveMode]::Create, [Text.Encoding]::UTF8)
    try {
        foreach ($name in $entries) {
            $file = if ($name -eq 'build/FlowIsland.exe') { $exe } else { Join-Path $root $name }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file,"FlowIsland/$name")
        }
        # Generate the single-file package directly from the same EXE for PortableRelease.ps1.
        $stream = $zip.CreateEntry('FlowIsland/build/FlowIsland-win-x64.zip').Open()
        try {
            $portable = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
            try { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($portable,$exe,'FlowIsland.exe') }
            finally { $portable.Dispose() }
        } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
    Copy-Item -LiteralPath $stage -Destination $target -Force
} finally {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage }
}
Get-FileHash -LiteralPath $target -Algorithm SHA256
