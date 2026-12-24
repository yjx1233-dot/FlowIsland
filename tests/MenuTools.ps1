. (Join-Path $PSScriptRoot 'Desktop.ps1')
if (!('FlowMenu' -as [type])) {
Add-Type -ReferencedAssemblies Accessibility -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using Accessibility;
public class FlowMenu {
 [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr h,uint obj,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IAccessible acc);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int length);
 public static IAccessible Get(IntPtr h){Guid g=typeof(IAccessible).GUID; IAccessible acc; return AccessibleObjectFromWindow(h,0xFFFFFFFC,ref g,out acc)==0 ? acc : null;}
 public static string ClassName(IntPtr h){var name=new StringBuilder(256); return GetClassName(h,name,name.Capacity)>0 ? name.ToString() : "";}
}
'@
}

function Get-IslandMenuWindows {
 foreach ($h in [FlowDesktop]::Windows($islandPid)) {
    if ([FlowMenu]::ClassName($h) -like 'WindowsForms*') { $h }
 }
}

function Get-IslandMenuItem([string]$label) {
 foreach ($h in Get-IslandMenuWindows) {
    $acc=$null
    try { $acc=[FlowMenu]::Get($h) } catch { continue }
    if ($null -eq $acc) { continue }
    $count=0
    try { $count=[int]$acc.accChildCount } catch { continue }
    for ($i=1;$i -le $count;$i++) {
        try {
            $item=$acc.accChild($i)
            if ($null -eq $item -or $item -is [int]) { continue }
            if ($item.accName(0) -eq $label){return ,$item}
        } catch { continue }
    }
 }
 return $null
}

function Wait-IslandMenuItem([string]$label,[int]$TimeoutMs=2000,[ref]$ElapsedMs) {
 $watch=[Diagnostics.Stopwatch]::StartNew()
 do {
    $item=Get-IslandMenuItem $label
    if ($null -ne $item) {
        if ($null -ne $ElapsedMs) { $ElapsedMs.Value=[int]$watch.ElapsedMilliseconds }
        return ,$item
    }
    Start-Sleep -Milliseconds 40
 } while ($watch.ElapsedMilliseconds -lt $TimeoutMs)
 if ($null -ne $ElapsedMs) { $ElapsedMs.Value=[int]$watch.ElapsedMilliseconds }
 return $null
}

function Wait-IslandMenuClosed([int]$TimeoutMs=2000) {
 $watch=[Diagnostics.Stopwatch]::StartNew()
 do {
    if (@(Get-IslandMenuWindows).Count -eq 0) { return $true }
    Start-Sleep -Milliseconds 40
 } while ($watch.ElapsedMilliseconds -lt $TimeoutMs)
 return $false
}

function Invoke-IslandMenuItem([string]$label,[int]$TimeoutMs=1500) {
 $item=Wait-IslandMenuItem $label $TimeoutMs
 if ($null -eq $item){throw "Missing menu item: $label"}
 $item.accDoDefaultAction(0)
 Start-Sleep -Milliseconds 360
}
