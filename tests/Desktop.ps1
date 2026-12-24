# Helpers for exercising the running x64 release build on the interactive desktop.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
if (!('FlowDesktop' -as [type])) {
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Threading;
public static class FlowDesktop {
 public delegate bool Callback(IntPtr h,IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumWindows(Callback cb, IntPtr p);
 public static IntPtr[] Windows(uint proc){
    var result=new System.Collections.Generic.List<IntPtr>();
    EnumWindows((h,p)=>{if(IsWindowVisible(h)&&Pid(h)==proc)result.Add(h);return true;},IntPtr.Zero);
    return result.ToArray();
 }
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(long p);
 [DllImport("user32.dll")] static extern bool GetCursorPos(out long p);
 [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] static extern void mouse_event(int f,int dx,int dy,int data,UIntPtr extra);
 [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
 public static IntPtr App() {return FindWindow(null,"FlowIsland");}
 public static uint Pid(IntPtr h){uint p; GetWindowThreadProcessId(h,out p);return p;}
 public static void Mouse(int x,int y,int dx,int dy,int type,uint pid){
    long start;
    if (!GetCursorPos(out start) || GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0) throw new Exception("Pointer unavailable");
    try {
        if(!SetCursorPos(x,y)) throw new Exception("Cannot move pointer");
        Thread.Sleep(75);
        long pos;
        GetCursorPos(out pos);
        if ((int)pos!=x || (int)(pos>>32)!=y) throw new Exception("Pointer moved");
        if (Pid(WindowFromPoint(pos))!=pid) throw new Exception("Target obscured before button press");
        if(type==120 || type==-120){mouse_event(2048,0,0,type,UIntPtr.Zero);Thread.Sleep(120);return;}
        mouse_event(type==2?8:2,0,0,0,UIntPtr.Zero);
        try {
            Thread.Sleep(65);
            if(dx!=0 || dy!=0)for(int i=1;i<=8;i++) {
                SetCursorPos(x+dx*i/8,y+dy*i/8); Thread.Sleep(20);
            }
        } finally {mouse_event(type==2?16:4,0,0,0,UIntPtr.Zero);}
        Thread.Sleep(65);
    } finally {SetCursorPos((int)start,(int)(start>>32));}
 }
}
'@
}
$auto=[System.Windows.Automation.AutomationElement]
$exe=(Resolve-Path (Join-Path $PSScriptRoot '..\build\FlowIsland.exe')).Path
function Reset-IslandHandle {
    $script:hwnd=[FlowDesktop]::App()
    $script:islandPid=[FlowDesktop]::Pid($script:hwnd)
    if ((Get-Process -Id $script:islandPid).Path -ne $exe){throw 'Different FlowIsland instance'}
    $script:window=$auto::FromHandle($script:hwnd)
}
function Find-Element($parent,$property,$value) {
    $filter=New-Object System.Windows.Automation.PropertyCondition($property,$value)
    $parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$filter)
}
function Get-IslandElement($name) {Find-Element $window $auto::AutomationIdProperty $name}
function Test-IslandVisible($name) {
    $el=Get-IslandElement $name
    return ($null -ne $el -and !$el.Current.IsOffscreen -and $el.Current.BoundingRectangle.Width -gt 0)
}
function Invoke-IslandControl($name) {
    $el=Get-IslandElement $name
    if (!$el -or $el.Current.IsOffscreen -or !$el.Current.IsEnabled) {throw "Unavailable: $name"}
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}
function Move-IslandPointer($name,[int]$dx=0,[int]$dy=0,[int]$type=1) {
    if ($type -eq 1 -and ($dx -ne 0 -or $dy -ne 0)) {
        $settings = Join-Path $env:LOCALAPPDATA 'FlowIsland\settings.xml'
        if ((Test-Path -LiteralPath $settings) -and
            ([xml](Get-Content -LiteralPath $settings -Encoding UTF8 -Raw)).Preferences.Position -eq '3') {
            throw 'Swipe tests need a fixed anchor. Floating position left untouched.'
        }
    }
    $el=Get-IslandElement $name
    if (!$el -or $el.Current.IsOffscreen) {throw "Missing: $name"}
    $r=$el.Current.BoundingRectangle
    [FlowDesktop]::Mouse(($r.X+$r.Width/2),($r.Y+$r.Height/2),$dx,$dy,$type,$islandPid)
    Start-Sleep -Milliseconds 470
}
function Set-IslandView($mode) {
    if ($mode) { $p=Start-Process -FilePath $exe -ArgumentList $mode -WindowStyle Hidden -PassThru }
    else { $p=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru }
    if (!$p.WaitForExit(2500)) {throw "Expected a running island"}
    Start-Sleep -Milliseconds 1030
    Reset-IslandHandle
}
function Assert-Island([bool]$ok,[string]$message) {
    if (!$ok){throw "FAILED $message"}
    "PASS $message"
}
function Wait-Island([scriptblock]$condition,[string]$name,[int]$seconds=5) {
    $until=(Get-Date).AddSeconds($seconds)
    do { if (& $condition) { "PASS $name";return }; Start-Sleep -Milliseconds 180 } while ((Get-Date) -lt $until)
    throw "FAILED $name"
}
Reset-IslandHandle
