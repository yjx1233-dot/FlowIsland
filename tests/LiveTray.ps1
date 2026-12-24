# Windows PowerShell 5.1
. (Join-Path $PSScriptRoot 'MenuTools.ps1')

$bar = [FlowDesktop]::FindWindow('Shell_TrayWnd', $null)
if ($bar -eq [IntPtr]::Zero) { throw 'Missing Shell_TrayWnd' }

function Get-OverflowWindow {
    [FlowDesktop]::FindWindow('NotifyIconOverflowWindow', $null)
}

function Get-TrayChevron {
    $root = $auto::FromHandle($bar)
    $btn = Find-Element $root $auto::AutomationIdProperty '1502'
    if ($null -eq $btn) { $btn = Find-Element $root $auto::ClassNameProperty 'Button' }
    if ($null -eq $btn) { throw 'Missing tray overflow chevron button' }
    return $btn
}

function Set-TrayOverflowVisible([bool]$open) {
    $over = Get-OverflowWindow
    $visible = ($over -ne [IntPtr]::Zero -and [FlowDesktop]::IsWindowVisible($over))
    if ($visible -eq $open) { return }
    $btn = Get-TrayChevron
    $r = $btn.Current.BoundingRectangle
    [FlowDesktop]::Mouse([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), 0, 0, 1, [FlowDesktop]::Pid($bar))
    $until = (Get-Date).AddMilliseconds(1500)
    do {
        Start-Sleep -Milliseconds 50
        $over = Get-OverflowWindow
        $visible = ($over -ne [IntPtr]::Zero -and [FlowDesktop]::IsWindowVisible($over))
        if ($visible -eq $open) {
            # Explorer still animates the overflow panel after IsWindowVisible becomes true.
            if ($open) { Start-Sleep -Milliseconds 300 }
            return
        }
    } while ((Get-Date) -lt $until)
    throw "Tray overflow window did not become visible=$open"
}

function Read-TrayToolbar([IntPtr]$hostHwnd, [string]$area) {
    if ($hostHwnd -eq [IntPtr]::Zero -or ![FlowDesktop]::IsWindowVisible($hostHwnd)) { return }
    $tbEl = $null
    try { $tbEl = Find-Element ($auto::FromHandle($hostHwnd)) $auto::ClassNameProperty 'ToolbarWindow32' } catch { return }
    if ($null -eq $tbEl) { return }
    $tb = [IntPtr]$tbEl.Current.NativeWindowHandle
    if ($tb -eq [IntPtr]::Zero) { return }
    $a = [FlowMenu]::Get($tb)
    if ($null -eq $a) { return }
    $count = 0
    try { $count = [int]$a.accChildCount } catch { return }
    $targetPid = [FlowDesktop]::Pid($hostHwnd)
    for ($i = 1; $i -le $count; $i++) {
        try {
            if ($a.accName($i) -like '*FlowIsland*') {
                $x = $y = $w = $h = 0
                $a.accLocation([ref]$x, [ref]$y, [ref]$w, [ref]$h, $i)
                if ($w -gt 0 -and $h -gt 0) {
                    [PSCustomObject]@{
                        Point     = [Drawing.Point]::new([int]($x + $w / 2), [int]($y + $h / 2))
                        TargetPid = $targetPid
                        Area      = $area
                    }
                }
            }
        } catch { continue }
    }
}

function Get-TrayTarget {
    $icons = @(Read-TrayToolbar $bar 'taskbar')
    if ($icons.Count -eq 1) { return $icons[0] }

    Set-TrayOverflowVisible $true
    $over = Get-OverflowWindow
    $icons = @(Read-TrayToolbar $over 'overflow')
    if ($icons.Count -gt 1) {
        $prev = [Windows.Forms.Cursor]::Position
        try {
            foreach ($entry in $icons) {
                [Windows.Forms.Cursor]::Position = $entry.Point
                Start-Sleep -Milliseconds 220
            }
        } finally { [Windows.Forms.Cursor]::Position = $prev }
        $icons = @(Read-TrayToolbar $over 'overflow')
    }
    if ($icons.Count -ne 1) { throw "Expected one active FlowIsland icon, got $($icons.Count)" }
    return $icons[0]
}

function Invoke-TrayClick([int]$button) {
    for ($attempt=0; $attempt -lt 3; $attempt++) {
        $target = Get-TrayTarget
        try {
            [FlowDesktop]::Mouse($target.Point.X, $target.Point.Y, 0, 0, $button, $target.TargetPid)
            return $target
        } catch {
            if ($_.Exception.GetBaseException().Message -ne 'Target obscured before button press' -or $attempt -eq 2) { throw }
            Write-Warning 'Explorer icon not yet clickable. Rechecking location before issuing any click.'
            Start-Sleep -Milliseconds 450
        }
    }
}

function Open-TrayMenu([string]$expectedItem, [string]$caseName) {
    $target = Invoke-TrayClick 2
    $latency = 0
    $item = Wait-IslandMenuItem $expectedItem 2500 ([ref]$latency)
    Assert-Island ($null -ne $item) "$caseName menu available ($($target.Area) $($target.Point.X),$($target.Point.Y) ${latency}ms)"
}

try {
    Set-IslandView $null
    Wait-Island { [FlowDesktop]::IsWindowVisible($hwnd) } 'tray starts visible'

    [void](Invoke-TrayClick 1)
    Wait-Island { ![FlowDesktop]::IsWindowVisible($hwnd) } 'tray left-click hide'

    Open-TrayMenu '显示灵动岛' 'tray hidden right-click'
    Invoke-IslandMenuItem '显示灵动岛'
    Wait-Island { [FlowDesktop]::IsWindowVisible($hwnd) } 'tray hidden menu restores island'
    Assert-Island (Wait-IslandMenuClosed 2000) 'tray hidden menu released'

    [void](Invoke-TrayClick 1)
    Wait-Island { ![FlowDesktop]::IsWindowVisible($hwnd) } 'tray hide before restore'
    Start-Sleep -Milliseconds 400
    [void](Invoke-TrayClick 1)
    Wait-Island { [FlowDesktop]::IsWindowVisible($hwnd) } 'tray left-click restore'

    Open-TrayMenu '打开总览' 'tray mini right-click'
    Invoke-IslandMenuItem '打开总览'
    Wait-Island { Test-IslandVisible 'HomeTitle' } 'tray opens overview'
    Assert-Island (Wait-IslandMenuClosed 2000) 'tray mini menu released'

    for ($round = 1; $round -le 3; $round++) {
        Assert-Island (Test-IslandVisible 'HomeTitle') "tray repeat #$round starts expanded"
        Open-TrayMenu '打开总览' "tray expanded repeat #$round"
        Invoke-IslandMenuItem '打开总览'
        Wait-Island { Test-IslandVisible 'HomeTitle' } "tray repeat #$round keeps overview"
        Assert-Island (Wait-IslandMenuClosed 2000) "tray repeat #$round menu released"
    }
} finally {
    try { Set-TrayOverflowVisible $false } catch {}
    try {
        Set-IslandView $null
        [void](Wait-IslandMenuClosed 1500)
    } catch {}
}
