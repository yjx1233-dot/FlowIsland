# Build one tested Windows and Ubuntu release without touching the live install.
[CmdletBinding()]
param(
    [ValidateLength(1,60)]
    [ValidatePattern('^[0-9][0-9A-Za-z.+~]*(?:-[0-9A-Za-z.+~]+)?\z')]
    [string]$Version = (Get-Date -Format 'yyyy.MM.dd.HHmm'),
    [ValidateNotNullOrEmpty()]
    [string]$OutputRoot,
    [switch]$RequireQt,
    [switch]$LocalOnly,
    [switch]$RetryPublish
)

$ErrorActionPreference = 'Stop'
if (!$PSBoundParameters.ContainsKey('OutputRoot')) { $OutputRoot = Join-Path $PSScriptRoot '发布包' }
if ($Version.EndsWith('.')) { throw 'Version cannot end in a dot on Windows.' }
$releaseName = "FlowIsland-$Version"
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$destination = Join-Path $outputPath $releaseName
$autoPublish = !$LocalOnly -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot '.flowisland-publish.json') -PathType Leaf)
if ($RetryPublish -and (!$autoPublish -or !$PSBoundParameters.ContainsKey('Version'))) {
    throw 'RetryPublish requires a configured checkout and an explicit -Version. Do not use -LocalOnly.'
}
if ($autoPublish) {
    $RequireQt = $true
    if ($Version.Contains('~') -or $Version.Contains('..')) { throw 'Invalid GitHub tag version.' }
}
if (!$RetryPublish -and (Test-Path -LiteralPath $destination)) { throw "Release already exists: $destination" }

$id = [guid]::NewGuid().ToString('N')
$work = Join-Path $PSScriptRoot "build\release-$Version-$id"
$windows = Join-Path $work 'windows'
$ubuntu = Join-Path $PSScriptRoot 'ubuntu'
$python = (Get-Command -Name 'python.exe' -CommandType Application | Select-Object -First 1).Source
$savedPythonPath = $env:PYTHONPATH
$savedPlatform = $env:QT_QPA_PLATFORM
$savedBytecode = $env:PYTHONDONTWRITEBYTECODE

function Invoke-ReleasePython([string[]]$Arguments) {
    & $python -B @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Python failed with exit code $LASTEXITCODE." }
}

function Get-ReleaseHash([string]$FileName) {
    (Get-FileHash -LiteralPath $FileName -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Invoke-FlowIslandPublish {
    $script = Join-Path $PSScriptRoot 'tools\publish_github.py'
    Write-Host "Syncing source and release v$Version to GitHub..."
    & $python -I -B -X utf8 $script $destination $Version
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Local package retained: $destination"
        Write-Host "Retry without rebuilding: .\打包双平台.cmd -RetryPublish -Version $Version -OutputRoot `"$outputPath`""
        throw 'GitHub publication was not verified. See the error above.'
    }
}

if ($RetryPublish) {
    Invoke-FlowIslandPublish
    return
}

Push-Location -LiteralPath $PSScriptRoot
try {
    # Limit Python imports to this project, explicitly staged Qt, and the interpreter's site packages.
    $env:PYTHONPATH = $ubuntu
    $qt = Join-Path $PSScriptRoot 'build\qt-test-deps'
    if (Test-Path -LiteralPath $qt -PathType Container) {
        $env:PYTHONPATH += [IO.Path]::PathSeparator + $qt
    }
    $env:QT_QPA_PLATFORM = 'offscreen'
    $env:PYTHONDONTWRITEBYTECODE = '1'
    Invoke-ReleasePython @('-c', 'import sys; sys.exit(0 if sys.version_info >= (3,10) else 1)')
    if ($RequireQt) {
        Invoke-ReleasePython @('-c', 'from PyQt6 import QtCore, QtGui, QtWidgets')
    }
    foreach ($required in 'ubuntu\package.py','ubuntu\README.md','ubuntu\flowisland\icon.svg',
                          'ubuntu\flowisland\__main__.py','ubuntu\flowisland\ui.py') {
        if (!(Test-Path -LiteralPath $required -PathType Leaf)) { throw "Missing source: $required" }
    }
    Write-Host 'Testing release workflow offline'
    & $python -B -m unittest discover -s tests -p test_publish_github.py -q
    if ($LASTEXITCODE -ne 0) { throw 'Release workflow tests failed.' }
    Write-Host "Testing Ubuntu $Version"
    Invoke-ReleasePython @('-m','unittest','discover','-s','ubuntu/tests','-v')
    if ($RequireQt) { Invoke-ReleasePython @('-m','flowisland','--smoke-test') }

    Write-Host "Testing Windows $Version"
    [void][IO.Directory]::CreateDirectory($work)
    & (Join-Path $PSScriptRoot 'build.ps1') -Test -OutDir (Join-Path $work 'tests')
    & (Join-Path $PSScriptRoot 'build.ps1') -OutDir $windows
    & (Join-Path $PSScriptRoot 'tools\PackageSource.ps1') -BuildDir $windows | Out-Null

    $source = Join-Path $windows 'FlowIsland-source-win-x64.zip'
    $unpacked = Join-Path $work 'unpacked'
    [IO.Compression.ZipFile]::ExtractToDirectory($source, $unpacked, [Text.Encoding]::UTF8)
    $snapshot = Join-Path $unpacked 'FlowIsland'
    $single = Join-Path $snapshot 'build\FlowIsland-win-x64.zip'
    # The external Windows ZIP is exactly the archive validated inside the source ZIP.
    foreach ($file in Get-ChildItem -LiteralPath $snapshot -File -Recurse) {
        $relative = $file.FullName.Substring($snapshot.Length + 1)
        if ($relative -eq 'build\FlowIsland-win-x64.zip') { continue }
        if ($relative -eq 'build\FlowIsland.exe') {
            $original = Join-Path $windows 'FlowIsland.exe'
        } else {
            $original = Join-Path $PSScriptRoot $relative
        }
        if ((Get-ReleaseHash $file.FullName) -ne (Get-ReleaseHash $original)) {
            throw "Source ZIP mismatch: $relative"
        }
    }
    & (Join-Path $snapshot 'tests\PortableRelease.ps1')
    Write-Host "Packaging Ubuntu $Version"
    $linuxArgs = @('--version', $Version, '--out', $work)
    Invoke-ReleasePython (@('ubuntu/package.py') + $linuxArgs)
    Invoke-ReleasePython (@((Join-Path $snapshot 'ubuntu\package.py')) + $linuxArgs + '--verify-only')
} finally {
    $env:PYTHONPATH = $savedPythonPath
    $env:QT_QPA_PLATFORM = $savedPlatform
    $env:PYTHONDONTWRITEBYTECODE = $savedBytecode
    Pop-Location
}

# A private sibling permits atomic publication, including to a different volume.
$artifacts = [ordered]@{
    "$releaseName-windows-x64.zip" = $single
    "$releaseName-source.zip" = $source
    "flowisland_${Version}_all.deb" = Join-Path $work "flowisland_${Version}_all.deb"
    "$releaseName-ubuntu.tar.gz" = Join-Path $work "$releaseName-ubuntu.tar.gz"
}
$parent = [IO.Directory]::CreateDirectory($outputPath).FullName
$stage = Join-Path $parent ".flowisland-$id.partial"
$destination = Join-Path $parent $releaseName
if ((Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $destination)) {
    throw "Release already exists: $destination"
}
[void][IO.Directory]::CreateDirectory($stage)
try {
    $checks = foreach ($name in $artifacts.Keys) {
        $original = $artifacts[$name]
        $digest = Get-ReleaseHash $original
        $copy = Join-Path $stage $name
        [IO.File]::Copy($original, $copy, $false)
        if ((Get-ReleaseHash $copy) -ne $digest) { throw "Publication copy mismatch: $name" }
        "$digest  $name"
    }
    [IO.File]::WriteAllText((Join-Path $stage 'SHA256SUMS.txt'), ($checks -join "`n") + "`n", [Text.Encoding]::ASCII)
    if ($autoPublish) {
        & $python -I -B -X utf8 (Join-Path $PSScriptRoot 'tools\publish_github.py') $stage $Version --validate-only
        if ($LASTEXITCODE -ne 0) { throw 'Public release verification failed.' }
    }
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if ($resolved -ne $stage -or [IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::GetDirectoryName($destination) -or
        [IO.Path]::GetFileName($destination) -ne $releaseName) {
        throw 'Unexpected release path.'
    }
    [IO.Directory]::Move($resolved, $destination)
} finally {
    if (Test-Path -LiteralPath $stage -PathType Container) {
        # Clean up only the files we staged, never an existing release or build.
        foreach ($name in (@($artifacts.Keys) + 'SHA256SUMS.txt')) {
            $copy = Join-Path $stage $name
            if (Test-Path -LiteralPath $copy -PathType Leaf) { Remove-Item -LiteralPath $copy }
        }
        [IO.Directory]::Delete($stage, $false)
    }
}
Write-Host "Local package ready: $destination"
$checks
if ($autoPublish) { Invoke-FlowIslandPublish }
else { Write-Host 'Local build only. No GitHub upload.' }
