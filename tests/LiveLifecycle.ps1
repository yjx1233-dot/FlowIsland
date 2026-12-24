# Windows PowerShell 5.1

. (Join-Path $PSScriptRoot 'MenuTools.ps1')
Set-IslandView '--home'
$settings=Join-Path $env:LOCALAPPDATA 'FlowIsland\settings.xml'
$prior=Get-Content -LiteralPath $settings -Raw -Encoding UTF8
Invoke-IslandControl 'HomeSettings'
Invoke-IslandMenuItem '体验双岛演示'
Wait-Island { Test-IslandVisible TaskGlyph } 'demo double island'
$bar=$auto::FromHandle([FlowDesktop]::FindWindow([NullString]::Value,'FlowIsland 演示'))
function Select-Scene($key) {
    $el=Find-Element $bar $auto::NameProperty $key
    if (!$el){throw "Missing scene $key"}
    $r=$el.Current.BoundingRectangle
    [FlowDesktop]::Mouse(($r.X+$r.Width/2),($r.Y+$r.Height/2),0,0,1,$islandPid)
    Start-Sleep -Milliseconds 580
}
Select-Scene '空闲'
Assert-Island ((Get-IslandElement Summary).Current.Name -match '^\d\d:\d\d$') 'idle clock'
Select-Scene '全屏'
Assert-Island (![FlowDesktop]::IsWindowVisible($hwnd)) 'demo fullscreen'
Select-Scene '音乐 + 编译'
Assert-Island ((Test-IslandVisible TaskGlyph) -and [FlowDesktop]::IsWindowVisible($hwnd)) 'demo restored'
Select-Scene '返回实时'
Wait-Island { Test-IslandVisible CodexMini } 'return live'
Set-IslandView '--home'
Invoke-IslandControl HomeSettings
Invoke-IslandMenuItem '退出 FlowIsland'
Wait-Island { !(Get-Process -Id $islandPid -ErrorAction SilentlyContinue) } 'exit previous instance'
$p=Start-Process -FilePath $exe -ArgumentList '--home' -PassThru
Start-Sleep -Milliseconds 1800
Reset-IslandHandle
Assert-Island ($islandPid -eq $p.Id -and (Test-IslandVisible 'HomeTitle')) 'restart published exe'
Assert-Island ($prior -eq (Get-Content -LiteralPath $settings -Raw -Encoding UTF8)) 'settings identical after restart'
