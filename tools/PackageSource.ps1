# Windows PowerShell 5.1. Package the tested binary with the source tree, never the build directory.
param([string]$BuildDir)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$out = if ($BuildDir) { (Resolve-Path -LiteralPath $BuildDir).Path } else { Join-Path $root 'build' }
$exe = Join-Path $out 'FlowIsland.exe'
if (![IO.File]::Exists($exe)) { throw 'Build FlowIsland.exe with build.ps1 first.' }
$entries = @(
    'build.ps1','release.ps1','打包双平台.cmd','README.md','使用说明.md','docs/FlowIsland-产品简介.pdf',
    'docs/images/mini.png','docs/images/home.png','docs/images/settings.png','换机测试说明.txt',
    '打开总览.cmd','查看硬件.cmd','查看额度.cmd','演示通知.cmd','预览双岛.cmd',
    '开启开机自启.cmd','取消开机自启.cmd','assets/FlowIsland.ico','build/FlowIsland.exe',
    'src/Baml.proj','src/Island.xaml','src/app.manifest',
    'browser/NativeHost.cs','browser/Setup.ps1','browser/README.md',
    'browser/extension/downloads.js','browser/extension/manifest.json',
    'ubuntu/README.md','ubuntu/package.py','ubuntu/flowisland/icon.svg'
)
foreach ($folder in 'ubuntu/flowisland','ubuntu/tests') {
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root $folder) -File -Filter '*.py' | Sort-Object Name) {
        if ($file.Name -match '^[a-zA-Z_]\w*\.py$') { $entries += "$folder/$($file.Name)" }
    }
}
foreach ($folder in 'src','tests','tests/fixtures','tools') {
    $extensions = if ($folder -eq 'src') { '.cs' } else { '.cs','.ps1' }
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root $folder) -File | Sort-Object Name) {
        if ($file.Extension -in $extensions) { $entries += "$folder/$($file.Name)" }
    }
}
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
