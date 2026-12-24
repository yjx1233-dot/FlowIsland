# Windows PowerShell 5.1

. (Join-Path $PSScriptRoot 'Desktop.ps1')
$previous=[FlowDesktop]::GetForegroundWindow()
$f=New-Object Windows.Forms.Form
$f.Text='FlowIsland 全屏避让测试'
$f.BackColor=[Drawing.Color]::FromArgb(23,33,51)
$f.ForeColor=[Drawing.Color]::White
$f.StartPosition='Manual'
$f.ShowInTaskbar=$false
$lbl=New-Object Windows.Forms.Label
$lbl.Text='FlowIsland   ·   全屏避让测试'
$lbl.Font=New-Object Drawing.Font('Microsoft YaHei UI',17)
$lbl.Dock='Fill'
$lbl.TextAlign='MiddleCenter'
$f.Controls.Add($lbl)
function Wait-Frame {
    1..19 | ForEach-Object { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 40 }
}
try {
    $f.Bounds=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $f.TopMost=$true
    $f.Show()
    $f.Activate()
    [void][FlowDesktop]::SetForegroundWindow($f.Handle)
    Wait-Frame
    if ([FlowDesktop]::GetForegroundWindow() -ne $f.Handle) {
        [FlowDesktop]::Mouse(($f.Left+$f.Width/2),($f.Top+$f.Height/2),0,0,1,$PID)
        Wait-Frame
    }
    $f.TopMost=$false
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -eq $f.Handle) 'test foreground'
    Assert-Island ([FlowDesktop]::IsWindowVisible($hwnd)) 'visible over ordinary desktop window'
    $f.FormBorderStyle='None'
    $f.Bounds=[Windows.Forms.Screen]::PrimaryScreen.Bounds
    $f.Activate()
    Wait-Frame
    Assert-Island ([FlowDesktop]::GetForegroundWindow() -eq $f.Handle -and $f.ClientSize -eq [Windows.Forms.Screen]::PrimaryScreen.Bounds.Size) 'real borderless fullscreen'
    Assert-Island (![FlowDesktop]::IsWindowVisible($hwnd)) 'hidden in fullscreen'
    $f.Bounds=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    Wait-Frame
    Assert-Island ([FlowDesktop]::IsWindowVisible($hwnd)) 'returns at fullscreen exit'
} finally {
    $f.Close(); $f.Dispose()
    if ($previous -ne [IntPtr]::Zero) { [void][FlowDesktop]::SetForegroundWindow($previous) }
}
