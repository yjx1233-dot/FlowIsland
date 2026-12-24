# Windows PowerShell 5.1

. (Join-Path $PSScriptRoot 'MenuTools.ps1')
Set-IslandView '--home'
$file=Join-Path $env:LOCALAPPDATA 'FlowIsland\settings.xml'
function Read-IslandPref($key) {
    $prefs=[xml](Get-Content -LiteralPath $file -Raw -Encoding UTF8)
    [string]$prefs.Preferences.$key
}
function Set-IslandPref($group,$label,$key,$expected) {
    Invoke-IslandControl 'HomeSettings'
    if ($group) { Invoke-IslandMenuItem $group }
    Invoke-IslandMenuItem $label
    Assert-Island ((Read-IslandPref $key) -eq $expected) "$key=$expected"
}
$start=(Get-Content -LiteralPath $file -Raw -Encoding UTF8)
try {
    foreach ($key in 'Theme','Position') {
        $choices=if ($key -eq 'Theme') {@('极简黑','流光玻璃','霓虹青')} else {@('居中','偏左','偏右','浮动')}
        $group=if ($key -eq 'Theme') {'外观'} else {'顶部位置'}
        $original=[int](Read-IslandPref $key)
        try {
            $indices=if ($key -eq 'Theme') {0,1,2} else {0,3,1,2}
            foreach ($i in $indices) {
                Set-IslandPref $group $choices[$i] $key "$i"
                if ($key -eq 'Position' -and $i -ne 3) {
                    $rect=$window.Current.BoundingRectangle
                    $ratio=($rect.Left+$rect.Width/2)/[Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Width
                    Assert-Island ([Math]::Abs($ratio-@(0.50,0.26,0.74)[$i]) -lt 0.01) "screen anchor $ratio"
                }
            }
        } finally { Set-IslandPref $group $choices[$original] $key "$original" }
    }
    foreach ($entry in @(
        @('实时信息','媒体播放','Music'),@('实时信息','下载文件夹活动','MonitorDownloads'),
        @('实时信息','任务进度','Tasks'),@('实时信息','音量和电源变化提示','Alerts'),
        @('实时信息','Codex 和 Antigravity 额度','Quotas'),@('','全屏自动隐藏','AvoidFullscreen'),@('','弹性动画和波形','Motion')
    )){
        $group,$label,$key=$entry
        $original=Read-IslandPref $key
        try {
            $target=if ($original -eq 'true') {'false'} else {'true'}
            Set-IslandPref $group $label $key $target
            if ($target -eq 'false') {
                if ($key -eq 'Music') {Assert-Island ((Get-IslandElement TrackName).Current.Name -eq '媒体显示已关闭') 'media actually off'}
                if ($key -eq 'MonitorDownloads') {
                    Invoke-IslandControl HomeDownloads
                    try {
                        Assert-Island ((Test-IslandVisible ActivityText) -and
                            (Get-IslandElement ActivityText).Current.Name -match '^监测已关闭(?:。|$)' -and
                            (Get-IslandElement ActivityAction).Current.Name -eq '开启监测') 'downloads actually off'
                    } finally {
                        Invoke-IslandControl PreviewAction
                        Assert-Island (Test-IslandVisible HomeDownloads) 'downloads returned to overview'
                    }
                }
                if ($key -eq 'Quotas') {Assert-Island ((Get-IslandElement CodexCycle).Current.Name -eq '系统音量') 'quotas fallback'}
            }
        } finally {if ((Read-IslandPref $key) -ne $original) {Set-IslandPref $group $label $key $original}}
    }
    Move-IslandPointer 'HomeTitle' 0 0 2
    Invoke-IslandMenuItem '隐藏灵动岛'
    Wait-Island { ![FlowDesktop]::IsWindowVisible($hwnd) } 'hide via menu'
    Set-IslandView '--home'
    Assert-Island ([FlowDesktop]::IsWindowVisible($hwnd)) 'restore via second launch'
} finally {
    if ((Get-Content -LiteralPath $file -Raw -Encoding UTF8) -ne $start){throw 'Settings mismatch; check before continuing'}
    "PASS original settings restored"
}
