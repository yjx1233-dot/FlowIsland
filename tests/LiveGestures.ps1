. (Join-Path $PSScriptRoot 'Desktop.ps1')
Set-IslandView '--home'
$old=[FlowDesktop]::GetForegroundWindow()
Move-IslandPointer 'HomeTitle' -88 1
Assert-Island (Test-IslandVisible 'QuotaStamp') 'swipe left to quota'
Move-IslandPointer 'QuotaStamp' 89 1
Assert-Island (Test-IslandVisible 'HomeTitle') 'right returns to overview'
foreach ($metric in 'OverviewCpuLoad','OverviewRamLoad','OverviewGpuLoad') {
    Assert-Island (Test-IslandVisible $metric) "overview shows $metric"
}
Move-IslandPointer 'HomeDownloads'
Assert-Island ((Test-IslandVisible 'ActivityAction') -and !(Test-IslandVisible 'HomeDownloads') -and
    (Get-IslandElement 'HomeTitle').Current.Name -eq '下载') 'click downloads button'
Move-IslandPointer 'ActivityName' 2 63
Assert-Island (Test-IslandVisible 'HomeDownloads') 'drag detail down to overview'
Move-IslandPointer 'HomeNotices'
Assert-Island ((Test-IslandVisible 'ActivityAction') -and !(Test-IslandVisible 'HomeDownloads') -and
    (Get-IslandElement 'HomeTitle').Current.Name -eq 'Windows 通知') 'click notifications'
Move-IslandPointer 'ActivityName' 2 -70
$compact=if (Test-IslandVisible 'CodexMini') { 'CodexMini' } else { 'Summary' }
Assert-Island (Test-IslandVisible $compact) 'swipe up to compact'
Move-IslandPointer $compact 1 88
Assert-Island (Test-IslandVisible 'HomeTitle') 'pull beyond compact capsule'
Move-IslandPointer 'HomeTime' 0 0 -120
Assert-Island (Test-IslandVisible 'QuotaRefresh') 'scroll wheel to quota'
Move-IslandPointer 'QuotaStamp' 0 0 120
Assert-Island (Test-IslandVisible 'HomeTitle') 'reverse scroll'
Move-IslandPointer 'HomeTime' 42 42
Assert-Island (Test-IslandVisible 'HomeTitle') 'diagonal no accidental switch'
Move-IslandPointer 'HomeFold'
$compact=if (Test-IslandVisible 'CodexMini') { 'CodexMini' } else { 'Summary' }
Assert-Island (Test-IslandVisible $compact) 'fold via real mouse'
Move-IslandPointer $compact
Assert-Island (Test-IslandVisible 'HomeDownloads') 'click compact island opens overview'
Move-IslandPointer 'CodexLeft'
Assert-Island (Test-IslandVisible 'QuotaStamp') 'click overview quota tile opens details'
Move-IslandPointer 'BackToMain'
Assert-Island (Test-IslandVisible 'HomeTitle') 'return to dashboard'
Assert-Island ($old -eq [FlowDesktop]::GetForegroundWindow()) 'kept foreground window'
Move-IslandPointer 'HomeFold'
Wait-Island { (Test-IslandVisible 'CodexMini') -or (Test-IslandVisible 'Summary') } 'compact before process check'
Wait-Island {
    $instances = @(Get-Process -Name FlowIsland -ErrorAction SilentlyContinue)
    $instances.Count -eq 1 -and $instances[0].Id -eq $islandPid
} 'single original process after collector exits' 10
