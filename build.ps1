param([switch]$Test, [string]$OutDir = (Join-Path $PSScriptRoot 'build'), [switch]$Perf)
if ($Perf) { $Test = $true }
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$dest = $OutDir
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$markup = Join-Path (Resolve-Path -LiteralPath $dest).Path "obj"
$assembly = if ($Test) { 'Tests' } else { 'FlowIsland' }
& "$fx\MSBuild.exe" /nologo /v:q /nr:false "$PSScriptRoot\src\Baml.proj" "/p:OutputPath=$markup"
if ($LASTEXITCODE -ne 0) { throw 'WPF resource compilation failed' }
$options = @(
    '/nologo','/optimize+','/platform:x64','/langversion:5','/codepage:65001','/warnaserror'
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll','/r:System.Management.dll'
    '/r:System.IO.Compression.dll'
    "/r:$env:windir\System32\WinMetadata\Windows.Data.winmd"
    "/r:$fx\System.Runtime.dll"
    "/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll"
    "/r:$env:windir\System32\WinMetadata\Windows.Foundation.winmd"
    "/r:$env:windir\System32\WinMetadata\Windows.Media.winmd"
    "/r:$env:windir\System32\WinMetadata\Windows.UI.winmd"
    "/r:$env:windir\System32\WinMetadata\Windows.ApplicationModel.winmd"
    "/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll"
    "/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll"
    "/resource:$markup\IslandView.g.resources,$assembly.g.resources"
    "/resource:$PSScriptRoot\assets\FlowIsland.ico,app.ico"
    "/win32icon:$PSScriptRoot\assets\FlowIsland.ico"
    "/win32manifest:$PSScriptRoot\src\app.manifest"
)
if ($Test) {
    $options += @('/target:exe','/define:TEST','/main:Island.Tests',"/out:$dest\Tests.exe")
    $options += (Get-ChildItem "$PSScriptRoot\tests" -Filter *.cs).FullName
} else {
    $options += @('/target:winexe',"/out:$dest\FlowIsland.exe")
}
$options += (Get-ChildItem "$PSScriptRoot\src" -Filter *.cs).FullName
& "$fx\csc.exe" @options
if ($LASTEXITCODE -ne 0) { throw "FlowIsland build failed ($LASTEXITCODE)" }
if ($Test) {
    if ($Perf) { & "$dest\Tests.exe" --perf } else { & "$dest\Tests.exe" }
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
}
