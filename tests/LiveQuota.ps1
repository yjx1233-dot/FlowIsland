# Windows PowerShell 5.1
. (Join-Path $PSScriptRoot 'Desktop.ps1')
function Read-Stamp {
 $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { if(!$_.Current.IsOffscreen -and $_.Current.Name -match '^\d{2}:\d{2} 更新$'){ $_.Current.Name } }
}

Set-IslandView '--quota'
Wait-Island { @(Read-Stamp).Count -eq 2 -and (Get-IslandElement QuotaRefresh).Current.IsEnabled } 'two quota sources loaded' 30
$timer=[Diagnostics.Stopwatch]::StartNew()
Move-IslandPointer 'QuotaRefresh'
Assert-Island (!(Get-IslandElement QuotaRefresh).Current.IsEnabled) 'refresh cannot overlap'
Wait-Island { (Get-IslandElement QuotaRefresh).Current.IsEnabled } 'refresh finishes' 30
Assert-Island ((Get-IslandElement QuotaStamp).Current.Name -match '每 5 分钟更新') 'refresh result fresh'
$all=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
$values=@($all | Where-Object { !$_.Current.IsOffscreen -and $_.Current.Name -match '^<?\d+%$' })
$dates=@($all | Where-Object { !$_.Current.IsOffscreen -and $_.Current.Name -match '^\d\d/\d\d \d\d:\d\d$' })
Assert-Island ($values.Count -ge 2 -and $dates.Count -ge 1) "$($values.Count) quota percentages, $($dates.Count) reset dates"
"Refresh duration including UI check $($timer.Elapsed.TotalSeconds) s"
Invoke-IslandControl BackToMain
