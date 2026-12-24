# Windows PowerShell 5.1

. (Join-Path $PSScriptRoot 'Desktop.ps1')
Set-IslandView '--home'
if (Test-IslandVisible 'Play') {throw 'A real session exists. Do not control it.'}
$log=Join-Path $env:TEMP ('island-player-'+[guid]::NewGuid().ToString('N')+'.log')
$script=Join-Path $PSScriptRoot 'RealPlayer.ps1'
$p=Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File ""$script"" -Seconds 65" -WindowStyle Hidden -RedirectStandardOutput $log -PassThru
try {
 Wait-Island { (Get-IslandElement TrackName).Current.Name -eq 'FlowIsland Test 1' } 'SMTC track 1 visible' 12
 $testId=(Get-Process FlowIslandTestPlayer).Id
 foreach ($step in 'Pause','Play','Next','Previous') {
   $btn=@{Pause='Play';Play='Play';Next='Next';Previous='Prev'}[$step]
   if ((Get-IslandElement TrackInfo).Current.Name -notlike "*Silent fixture $testId*" -or (Get-IslandElement TrackName).Current.Name -notmatch '^FlowIsland Test [12]$') { throw "Test session changed, abort" }
   Move-IslandPointer $btn
   Wait-Island { (Get-Content $log) -contains "BUTTON $step" } "$step received in real player" 4
   if ($step -eq 'Pause') { Wait-Island { (Get-IslandElement TrackInfo).Current.Name -match '已暂停' } 'pause reflected' }
   if ($step -eq 'Play') { Wait-Island { (Get-IslandElement TrackInfo).Current.Name -notmatch '已暂停' } 'resume reflected' }
   $number=if ($step -eq 'Next') {2} else {1}
   Wait-Island { (Get-IslandElement TrackName).Current.Name -eq "FlowIsland Test $number" } "title after $step"
   Assert-Island ((Test-IslandVisible 'HomeTitle') -and (Test-IslandVisible 'CodexLeft')) 'other tiles retained'
 }
 $taskFile=Join-Path $env:LOCALAPPDATA 'FlowIsland\progress.txt'
 if ((Test-Path $taskFile) -and (Get-Item $taskFile).LastWriteTime -gt (Get-Date).AddMinutes(-5)) { throw 'Another task is active' }
 Start-Process $exe -ArgumentList '--progress 63 "Live SMTC test"' -Wait -WindowStyle Hidden
 try {
   Wait-Island { (Get-IslandElement HomeCaption).Current.Name -like '*Live SMTC test*63%*' } 'CLI progress beside player'
   Move-IslandPointer 'TaskGlyph'
   Wait-Island { (Get-IslandElement Percent).Current.Name -eq '63%' } 'ring opens actual 63% task'
 } finally {
   Start-Process $exe -ArgumentList '--progress 100 "Live SMTC test"' -Wait -WindowStyle Hidden
 }
 Wait-Island { (Get-IslandElement Detail).Current.Name -eq '任务完成' } 'actual task completion'
} finally {
 if (!$p.HasExited) { & $script -Stop; [void]$p.WaitForExit(4000) }
 Get-Content $log
 Remove-Item -LiteralPath $log
 Set-IslandView '--home'
}
Wait-Island { !(Test-IslandVisible 'Play') } 'player shutdown clears media'
