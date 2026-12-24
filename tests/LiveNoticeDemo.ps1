# Windows PowerShell 5.1

. (Join-Path $PSScriptRoot 'Desktop.ps1')
Set-IslandView '--notice-demo'
$bar=$auto::FromHandle([FlowDesktop]::FindWindow([NullString]::Value,'FlowIsland 演示'))
function Select-Example($name) {
    $item=Find-Element $bar $auto::NameProperty $name
    $rect=$item.Current.BoundingRectangle
    [FlowDesktop]::Mouse(($rect.X+$rect.Width/2),($rect.Y+$rect.Height/2),0,0,1,$islandPid)
    Start-Sleep -Milliseconds 530
}
try {
    Assert-Island ((Get-IslandElement PopupTitle).Current.Name -match '设计评审') 'long example'
    Move-IslandPointer DismissPopup
    Assert-Island (!(Test-IslandVisible PopupTitle)) 'dismiss with X'
    Select-Example '隐藏正文'
    Assert-Island ((Get-IslandElement PopupText).Current.Name -eq '正文已隐藏') 'private sample'
    Select-Example '连续两条'
    Assert-Island ((Get-IslandElement PopupTitle).Current.Name -match '第一条') 'burst first'
    Wait-Island { (Get-IslandElement PopupQueue).Current.Name -match '还有 1 条' } 'burst pending'
    Assert-Island ((Get-IslandElement PopupTitle).Current.Name -match '第一条') 'burst first still visible'
    Wait-Island { (Get-IslandElement PopupTitle).Current.Name -match '第二条' } 'burst second' 7
    Move-IslandPointer PopupTitle
    Assert-Island ((Get-IslandElement ActivityText).Current.Name -match '评审意见') 'example details'
    Select-Example '返回实时'
    Wait-Island { Test-IslandVisible CodexMini } 'live restored'
} finally {
    if ([FlowDesktop]::IsWindowVisible([FlowDesktop]::FindWindow([NullString]::Value,'FlowIsland 演示'))) {Set-IslandView ''}
}
