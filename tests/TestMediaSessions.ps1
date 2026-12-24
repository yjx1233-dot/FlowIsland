# Windows PowerShell 5.1 x64. No UI, media keys or control of an external player.
param(
    [Alias('Exe')][string]$AssemblyPath = (Join-Path $PSScriptRoot '..\build\FlowIsland.exe'),
    [switch]$ReadOnly
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or ![Environment]::Is64BitProcess) {
    throw 'Use 64-bit Windows PowerShell 5.1 for the Windows Runtime projections.'
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $AssemblyPath).Path)
$type = $assembly.GetType('Island.Media', $true)
$media = [Activator]::CreateInstance($type)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$gateField = $type.GetField('gate', $flags)
$busyField = $type.GetField('refreshing', $flags)
$currentField = $type.GetField('current', $flags)
$log = Join-Path $env:TEMP ('FlowIslandMedia-' + [guid]::NewGuid().ToString('N') + '.log')
$launcher = $fixture = $stop = $null

function Wait-MediaCondition([scriptblock]$condition, [string]$label, [int]$seconds = 10) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $condition) { "PASS $label"; return }
        Start-Sleep -Milliseconds 100
    } while ($watch.Elapsed.TotalSeconds -lt $seconds)
    throw "FAILED $label"
}

function Wait-FixtureTrack([int]$number, [bool]$playing) {
    Wait-MediaCondition {
        if ($fixture.HasExited) { throw 'Silent player exited early.' }
        $media.Refresh()
        $media.Artist -ceq $artist -and $media.Title -ceq "FlowIsland Test $number" -and
            $media.Playing -eq $playing
    } "fixture track $number playing=$playing"
}

# The public methods capture 'current' synchronously. Hold the publisher's
# actual lock through that capture, never just check two strings before a call.
function Invoke-FixtureControl([string]$action, [int]$number, [bool]$playing) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        [Threading.Monitor]::Enter($gate)
        try {
            if (!$busyField.GetValue($media)) {
                $track = $currentField.GetValue($media)
                $session = $sessionField.GetValue($track)
                if ($fixture.HasExited -or $media.Artist -cne $artist -or
                    $media.Title -cne "FlowIsland Test $number" -or $number -notin 1,2 -or
                    $media.Playing -ne $playing -or $null -eq $session -or
                    $cloudField.GetValue($track) -ne 0 -or
                    ![object]::ReferenceEquals($session, $lockedSession)) {
                    throw 'Fixture identity or state changed. No command sent.'
                }
                switch ($action) {
                    'Next'     { $media.Next() }
                    'Previous' { $media.Previous() }
                    'Pause'    { $media.Toggle() }
                    'Play'     { $media.Toggle() }
                    default    { throw 'Unexpected test action.' }
                }
                return
            }
        } finally { [Threading.Monitor]::Exit($gate) }
        Start-Sleep -Milliseconds 40
    } while ($watch.Elapsed.TotalSeconds -lt 4)
    throw 'Could not lock the silent player session. No command sent.'
}

try {
    $scriptPath = Join-Path $PSScriptRoot 'RealPlayer.ps1'
    $launcher = Start-Process -FilePath "$PSHOME\powershell.exe" -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File ""$scriptPath"" -Seconds 60"
    Wait-MediaCondition {
        if ($launcher.HasExited) { throw 'Silent player launcher failed.' }
        (Get-Content -LiteralPath $log) -match '^PID [0-9]+$'
    } 'silent player started'
    $line = @(Get-Content -LiteralPath $log | Where-Object { $_ -cmatch '^PID [0-9]+$' })
    if ($line.Count -ne 1) { throw 'Ambiguous silent player PID.' }
    $fixture = Get-Process -Id ([int]$line[0].Substring(4))
    if ($fixture.ProcessName -cne 'FlowIslandTestPlayer' -or $fixture.StartTime -lt $launcher.StartTime) {
        throw 'Unexpected fixture process.'
    }
    $artist = "Silent fixture $($fixture.Id)"
    # Keep a handle to this instance's existing stop signal, never reopen it by name on exit.
    $stop = [Threading.EventWaitHandle]::OpenExisting('Local\FlowIsland.RealPlayer.Stop')
    Wait-FixtureTrack 1 $true

    $lockedSession = $null
    if (!$ReadOnly -and $gateField -and $busyField -and $currentField) {
        $gate = $gateField.GetValue($media)
        $sessionField = $currentField.FieldType.GetField('Session', $flags)
        $cloudField = $currentField.FieldType.GetField('DesktopPid', $flags)
        if ($gate -and $sessionField -and $cloudField) {
            [Threading.Monitor]::Enter($gate)
            try {
                $track = $currentField.GetValue($media)
                if ($media.Artist -ceq $artist -and $media.Title -ceq 'FlowIsland Test 1' -and
                    $media.Playing -and $cloudField.GetValue($track) -eq 0) {
                    $lockedSession = $sessionField.GetValue($track)
                }
            } finally { [Threading.Monitor]::Exit($gate) }
        }
    }
    if ($null -ne $lockedSession) {
        foreach ($action in 'Next','Previous','Pause','Play') {
            $before = if ($action -eq 'Previous') { 2 } else { 1 }
            $after = if ($action -eq 'Next') { 2 } else { 1 }
            Invoke-FixtureControl $action $before ($action -ne 'Play')
            Wait-MediaCondition { (Get-Content -LiteralPath $log) -ccontains "BUTTON $action" } "fixture received $action" 5
            Wait-FixtureTrack $after ($action -ne 'Pause')
        }
    } else {
        'SKIP controls (read-only mode or session lock unavailable)'
    }
    [void]$stop.Set()
    if (!$launcher.WaitForExit(6000)) { throw 'Silent fixture timeout.' }
    $launcher.WaitForExit()
    if (!$fixture.HasExited -or (Get-Content -LiteralPath $log) -cnotcontains 'CLOSED') {
        throw "Fixture did not close cleanly. Exit=$($launcher.ExitCode) last line=$(Get-Content -LiteralPath $log -Tail 1)"
    }
    Wait-MediaCondition {
        $media.Refresh()
        $media.Artist -cne $artist
    } 'closed fixture released or replaced by another source' 20
} finally {
    $media.Dispose()
    if ($stop) { [void]$stop.Set(); $stop.Dispose() }
    if ($fixture) { $fixture.Dispose() }
    if ($launcher) { [void]$launcher.WaitForExit(6000); $launcher.Dispose() }
    if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log -Force }
}
