# Build a second copy while FlowIsland is running. Progress corresponds to completed stages.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root 'build\FlowIsland.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Run build.ps1 first.' }
function Publish-IslandProgress([int]$Percent, [string]$Stage) {
    $report = Start-Process -FilePath $exe -ArgumentList @('--progress', $Percent, ('"' + $Stage + '"')) -PassThru -Wait -WindowStyle Hidden
    if ($report.ExitCode -ne 0) { throw "Report failed ($($report.ExitCode))" }
}
try {
    Publish-IslandProgress 0 'FlowIsland - Resources'
    [xml]$xaml = Get-Content -LiteralPath (Join-Path $root 'src\Island.xaml') -Raw -Encoding UTF8
    if (!$xaml.Window) { throw 'Missing Window element' }
    Publish-IslandProgress 33 'FlowIsland - Compile'
    & (Join-Path $root 'build.ps1') -OutDir (Join-Path $root 'build\staging')
    Publish-IslandProgress 67 'FlowIsland - Package'
    Compress-Archive -LiteralPath (Join-Path $root 'build\staging\FlowIsland.exe') -DestinationPath (Join-Path $root 'build\FlowIsland-win-x64.zip') -Force
    Publish-IslandProgress 100 'FlowIsland - Package'
} catch {
    Publish-IslandProgress -1 'FlowIsland - Build'
    throw
}
