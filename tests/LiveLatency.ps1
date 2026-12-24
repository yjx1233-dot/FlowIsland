# Measure first non-placeholder values on the running release with UI Automation.
param([int]$Runs=3)
. (Join-Path $PSScriptRoot 'Desktop.ps1')
for ($i=1;$i -le $Runs;$i++){
    Set-IslandView ''
    Wait-Island { @(Get-Process FlowIsland).Count -eq 1 } 'reader inactive before open'
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $launch=Start-Process -FilePath $exe -ArgumentList '--home' -WindowStyle Hidden -PassThru
    if (!$launch.WaitForExit(2400)) {throw 'Failed to signal app'}
    $open=$null
    $times=@{}
    $probes=@('OverviewCpuLoad','OverviewRamLoad','OverviewGpuLoad','OverviewGpuTemp')
    while ($watch.ElapsedMilliseconds -lt 6000 -and $times.Count -lt $probes.Count) {
        if ($null -eq $open -and (Test-IslandVisible HomeDownloads)) { $open=$watch.ElapsedMilliseconds }
        if ($null -ne $open) {
            foreach ($id in $probes) {
                if ($times.ContainsKey($id)) {continue}
                $value=Get-IslandElement $id
                if ($value -and !$value.Current.IsOffscreen -and $value.Current.Name -match '[0-9]') {
                    $times[$id]=$watch.ElapsedMilliseconds-$open
                }
            }
        }
        Start-Sleep -Milliseconds 15
    }
    if (!$times.ContainsKey('OverviewCpuLoad') -or !$times.ContainsKey('OverviewRamLoad')) { throw 'No live CPU or RAM' }
    "open=$open ms -> CPU=$($times.OverviewCpuLoad) RAM=$($times.OverviewRamLoad) GPU=$($times.OverviewGpuLoad) GPU-T=$($times.OverviewGpuTemp) ms"
    Invoke-IslandControl HomeFold
}
