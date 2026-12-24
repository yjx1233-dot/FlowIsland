# Windows PowerShell 5.1

# Reversible test on current default endpoint. No microphone, no sound generation.
. (Join-Path $PSScriptRoot 'Desktop.ps1')
$code=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\src\SystemStatus.cs'))
$code=$code.Replace('internal sealed class SystemStatus','public sealed class SystemStatus')
$code=$code.Replace('private void OpenDefaultOutput()',@'
public float ExactLevel() {
    float value;
    if(endpoint==null || endpoint.GetMasterVolumeLevelScalar(out value)<0) throw new InvalidOperationException();
    return value;
}
public bool IsMuted() {
    bool value;
    if(endpoint==null || endpoint.GetMute(out value)<0) throw new InvalidOperationException();
    return value;
}
public void Level(float value){endpoint.SetMasterVolumeLevelScalar(value,IntPtr.Zero);}
public void Mute(bool value){endpoint.SetMute(value,IntPtr.Zero);}
private void OpenDefaultOutput()
'@)
Add-Type -TypeDefinition $code
$status=New-Object Island.SystemStatus
$status.Refresh()
$orig=$status.ExactLevel()
$muted=$status.IsMuted()
if ($muted -or $orig -lt 0.04) { $status.Dispose();throw "Muted or volume too low to test safely" }
Set-IslandView ''
try {
    $status.Level($orig-0.02)
    $set=$status.ExactLevel()
    $actual=[Math]::Round(100*$set,[MidpointRounding]::AwayFromZero)
    Wait-Island { (Get-IslandElement 'Summary').Current.Name -eq "音量 $actual%" } "volume changed to $actual%" 2
} finally {
    if ([Math]::Abs($status.ExactLevel()-$set) -lt 0.0001) { $status.Level($orig) }
}
Assert-Island ([Math]::Abs($status.ExactLevel()-$orig) -lt 0.0001) 'original volume restored'
if (!$status.IsMuted()) {
    try {
        $status.Mute($true)
        Wait-Island { (Get-IslandElement 'Summary').Current.Name -eq '已静音' } 'mute alert' 2
    } finally { $status.Mute($muted) }
}
Assert-Island ($status.IsMuted() -eq $muted) 'mute state restored'
$status.Dispose()
Wait-Island { Test-IslandVisible 'CodexMini' } 'alert expires' 5
