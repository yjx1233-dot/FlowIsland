param([ValidateRange(3,600)][int]$Seconds = 120, [switch]$Stop)
$ErrorActionPreference = 'Stop'
if ($Stop) {
    $signal = [Threading.EventWaitHandle]::OpenExisting('Local\FlowIsland.RealPlayer.Stop')
    try { [void]$signal.Set() } finally { $signal.Dispose() }
    return
}
$fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$md = Join-Path $env:windir 'System32\WinMetadata'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('FlowIslandPlayer-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
try {
    $exe = Join-Path $dir 'FlowIslandTestPlayer.exe'
    $options = @(
        '/nologo','/platform:x64','/langversion:5','/utf8output','/warnaserror'
        "/r:$fx\System.Runtime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll"
        "/r:$md\Windows.Foundation.winmd","/r:$md\Windows.Media.winmd","/r:$md\Windows.Storage.winmd"
        "/out:$exe","$PSScriptRoot\fixtures\RealPlayer.cs"
    )
    & "$fx\csc.exe" @options
    if ($LASTEXITCODE -ne 0) { throw 'Test player build failed' }
    & $exe $Seconds
    if ($LASTEXITCODE -ne 0) { throw 'Test player failed' }
} finally {
    foreach ($file in 'FlowIslandTestPlayer.exe','silence.wav') {
        $path = Join-Path $dir $file
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    Remove-Item -LiteralPath $dir
}
