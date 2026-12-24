# Windows PowerShell 5.1. Exercise the running release without clicking user windows.
. (Join-Path $PSScriptRoot 'Desktop.ps1')

if (!('IslandOutsideTarget' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing,System.Windows.Forms -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public sealed class IslandOutsideTarget : Form
{
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    protected override bool ShowWithoutActivation { get { return true; } }
    public int LeftClicks, RightClicks;

    public IslandOutsideTarget()
    {
        Text = "FlowIsland 外部点击测试";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(300, 150);
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(23, 33, 51);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) LeftClicks++;
        if (e.Button == MouseButtons.Right) RightClicks++;
        base.OnMouseClick(e);
    }

    public Point ClickPoint()
    {
        var point = PointToScreen(new Point(ClientSize.Width / 2, ClientSize.Height / 2));
        if (!Visible || WindowFromPoint(point) != Handle)
            throw new InvalidOperationException("Test target obscured");
        return point;
    }
}
'@
}

function Wait-OutsideFrames([int]$Milliseconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 15
    } while ($watch.ElapsedMilliseconds -lt $Milliseconds)
}

function Confirm-OutsideClick([int]$Button, [string]$Case) {
    Assert-Island ((Test-IslandVisible 'HomeDownloads') -and (Test-IslandVisible 'HomeNotices')) "$Case starts on home"
    $left = $target.LeftClicks
    $right = $target.RightClicks
    $point = $target.ClickPoint()
    # Pump activation, down and up on the UI thread while Desktop.ps1 moves the mouse.
    $pending = $mouse.BeginInvoke($point.X, $point.Y, 0, 0, $Button, $PID, $null, $null)
    try {
        while (!$pending.IsCompleted) { Wait-OutsideFrames 15 }
    } finally {
        $mouse.EndInvoke($pending)
    }
    Wait-OutsideFrames 150
    if ($Button -eq 2) { $right++ } else { $left++ }
    Assert-Island ($target.LeftClicks -eq $left -and $target.RightClicks -eq $right) "$Case delivered exactly once"
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -eq $target.Handle) "$Case receiver has focus"
    Wait-Island {
        [Windows.Forms.Application]::DoEvents()
        [FlowDesktop]::IsWindowVisible($hwnd) -and !(Test-IslandVisible 'HomeTitle') -and
            ((Test-IslandVisible 'CodexMini') -or (Test-IslandVisible 'Summary'))
    } "$Case island collapsed and still visible" 3
}

$previous = [FlowDesktop]::GetForegroundWindow()
$previousPid = [FlowDesktop]::Pid($previous)
$mouse = [Delegate]::CreateDelegate([Action[int,int,int,int,int,uint32]], [FlowDesktop].GetMethod('Mouse'))
$target = New-Object IslandOutsideTarget
try {
    Set-IslandView '--home'
    $area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $island = $window.Current.BoundingRectangle
    $placed = $false
    foreach ($x in @(($area.Right - 320), ($area.Left + 20))) {
        $box = [Drawing.Rectangle]::new($x, ($area.Bottom - 170), 300, 150)
        if ($area.Contains($box) -and ($box.Top -ge $island.Bottom -or
            $box.Right -le $island.Left -or $box.Left -ge $island.Right)) {
            $target.Bounds = $box
            $placed = $true
            break
        }
    }
    if (!$placed) { throw 'No safe space for test receiver' }
    $target.Show()
    Wait-OutsideFrames 250
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -ne $target.Handle) 'receiver initially inactive'
    Confirm-OutsideClick 1 'activating left click'

    Set-IslandView '--home'
    Wait-OutsideFrames 120
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -eq $target.Handle) 'home preserves receiver foreground'
    Move-IslandPointer 'HomeNext'
    Wait-OutsideFrames 350
    if (Test-IslandVisible 'QuotaFold') {
        Assert-Island (Test-IslandVisible 'BackToMain') 'inside button opened quota'
        Move-IslandPointer 'BackToMain'
    } else {
        Assert-Island (Test-IslandVisible 'ActivityAction') 'inside button opened transfers'
        Move-IslandPointer 'HomePrev'
    }
    Wait-OutsideFrames 350
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -eq $target.Handle) 'inside buttons preserved foreground'
    Confirm-OutsideClick 1 'same foreground left click'

    Set-IslandView '--home'
    Wait-OutsideFrames 120
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -eq $target.Handle) 'same foreground before right click'
    Confirm-OutsideClick 2 'same foreground right click'
} finally {
    $target.Close()
    $target.Dispose()
    [Windows.Forms.Application]::DoEvents()
    if ($previous -ne [IntPtr]::Zero -and [FlowDesktop]::Pid($previous) -eq $previousPid) {
        [void][FlowDesktop]::SetForegroundWindow($previous)
    }
}
