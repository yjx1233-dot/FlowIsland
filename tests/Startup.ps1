# Windows PowerShell 5.1. Only exercise a new temporary folder, never the user's Startup folder.
$ErrorActionPreference = 'Stop'
$tool = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\tools\Startup.ps1')).ProviderPath
$source = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\build\FlowIsland.exe')).ProviderPath
$root = Join-Path ([IO.Path]::GetTempPath()) ('FlowIsland-Startup-' + [guid]::NewGuid().ToString('N'))
$folder = Join-Path $root '测试 启动目录'
$first = Join-Path $root '初始 目录\FlowIsland.exe'
$second = Join-Path $root '迁移 目录\FlowIsland.exe'
$link = Join-Path $folder 'FlowIsland.lnk'
$shell = $null

function Assert-StartupLink([string]$Expected, [string]$Case) {
    $links = @(Get-ChildItem -LiteralPath $folder -Force)
    if ($Expected) {
        if ($links.Count -ne 1 -or $links[0].FullName -ne $link) {
            throw "FAILED $Case - expected exactly one FlowIsland.lnk"
        }
        $shortcut = $shell.CreateShortcut($link)
        try {
            if ($shortcut.TargetPath -ne $Expected) { throw "FAILED $Case - wrong executable target" }
            if ($shortcut.Arguments -or $shortcut.WorkingDirectory -ne (Split-Path -Parent $Expected)) {
                throw "FAILED $Case - unexpected arguments or working directory"
            }
        } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut) }
    } elseif ($links.Count -ne 0) {
        throw "FAILED $Case - expected an empty test folder"
    }
    "PASS $Case"
}

[void](New-Item -ItemType Directory -Path $root)
try {
    [void](New-Item -ItemType Directory -Path $folder)
    foreach ($path in $first,$second) {
        [void](New-Item -ItemType Directory -Path (Split-Path -Parent $path))
        Copy-Item -LiteralPath $source -Destination $path
    }
    $shell = New-Object -ComObject WScript.Shell
    # Match the double-click wrappers' -File parameter binding. Keep the actual Startup folder untouched.
    foreach ($action in 'Enable','Disable') {
        & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $tool -Action $action -StartupFolder $folder
        if ($LASTEXITCODE -ne 0) { throw "FAILED default path for $action" }
        if ($action -eq 'Enable') { Assert-StartupLink $source 'default executable relative to script' }
        else { Assert-StartupLink '' 'disable from command line' }
    }
    & $tool -Action Enable -StartupFolder $folder -Executable $first
    Assert-StartupLink $first 'enable targets EXE directly'
    & $tool -Action Enable -StartupFolder $folder -Executable $first
    Assert-StartupLink $first 'repeat enable without duplication'
    & $tool -Action Enable -StartupFolder $folder -Executable $second
    Assert-StartupLink $second 'migrate target while old EXE still exists'
    & $tool -Action Disable -StartupFolder $folder -Executable $second
    Assert-StartupLink '' 'disable'
    & $tool -Action Disable -StartupFolder $folder -Executable $second
    Assert-StartupLink '' 'repeat disable'

    # Create an unrelated shortcut under the reserved name, without launching it.
    $foreign = $shell.CreateShortcut($link)
    try {
        $foreign.TargetPath = Join-Path $env:windir 'System32\notepad.exe'
        $foreign.Description = '第三方快捷方式，必须保持原样'
        $foreign.Save()
    } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($foreign) }
    $original = [Convert]::ToBase64String([IO.File]::ReadAllBytes($link))
    foreach ($action in 'Enable','Disable') {
        $rejected = $false
        try { & $tool -Action $action -StartupFolder $folder -Executable $second }
        catch { $rejected = $true }
        if (!$rejected -or ![IO.File]::Exists($link) -or
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($link)) -cne $original) {
            throw "FAILED $action must reject and preserve the third-party link"
        }
        "PASS $action rejected conflict and preserved every byte"
    }
} finally {
    if ($null -ne $shell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
    foreach ($path in $link,$first,$second) {
        if ([IO.File]::Exists($path)) { Remove-Item -LiteralPath $path -Force }
    }
    foreach ($dir in $folder,(Split-Path -Parent $first),(Split-Path -Parent $second),$root) {
        if ([IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir, $false) }
    }
}
