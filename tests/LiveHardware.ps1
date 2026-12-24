# Windows PowerShell. Test only the active island and do not change any driver settings.
. (Join-Path $PSScriptRoot 'MenuTools.ps1')
Set-IslandView '--home'
function Check-Hardware {
    Wait-Island { (Get-IslandElement CpuLoad).Current.Name -match '^[0-9.,]+%' -and
        (Get-IslandElement RamLoad).Current.Name -match '^[0-9.,]+%' } 'live CPU and RAM percentages' 10
    $worker=@(Get-Process FlowIsland | Where-Object { $_.Id -ne $islandPid -and $_.Path -eq $exe })
    Assert-Island ($worker.Count -eq 1) 'one isolated worker while page is visible'
    "Open WS MiB  UI={0:N1} reader={1:N1}" -f ((Get-Process -Id $islandPid).WorkingSet64 / 1MB),($worker[0].WorkingSet64 / 1MB)
    foreach ($name in 'CpuName','CpuLoad','CpuTemp','RamBytes','RamLoad','GpuName','GpuLoad','GpuTemp','GpuBytes') {
        "$name = $((Get-IslandElement $name).Current.Name)"
    }
}
try {
    Wait-Island { (Get-IslandElement OverviewCpuLoad).Current.Name -match '%' -and
        (Get-IslandElement OverviewRamLoad).Current.Name -match '%' } 'overview CPU and RAM live' 10
    Assert-Island ((Test-IslandVisible OverviewGpuBytes) -and (Test-IslandVisible OverviewGpuLoad) -and
        (Test-IslandVisible HomeDownloads) -and (Test-IslandVisible HomeNotices) -and
        !(Test-IslandVisible ActivityName)) 'hardware on overview, two navigation buttons'
    foreach($name in 'OverviewCpuName','OverviewCpuTemp','OverviewCpuLoad','OverviewRamBytes','OverviewRamLoad','OverviewGpuName','OverviewGpuTemp','OverviewGpuLoad','OverviewGpuBytes'){
        "$name = $((Get-IslandElement $name).Current.Name)"
    }
    if ((Get-IslandElement OverviewSwapGpu).Current.IsEnabled) {
        $first=(Get-IslandElement OverviewGpuName).Current.Name
        Invoke-IslandControl OverviewSwapGpu
        Assert-Island ((Get-IslandElement OverviewGpuName).Current.Name -ne $first) 'switch GPU on overview'
        Invoke-IslandControl OverviewSwapGpu
    }
    Move-IslandPointer OverviewRamBytes
    Check-Hardware
    if (Test-IslandVisible SwapGpu) {
        $first=(Get-IslandElement GpuName).Current.Name
        Move-IslandPointer SwapGpu
        Assert-Island ((Get-IslandElement GpuName).Current.Name -ne $first) 'switch graphics adapter'
        Check-Hardware
    }
    Move-IslandPointer HomeHardware
    Assert-Island (Test-IslandVisible OverviewRamBytes) 'back from hardware'
    Invoke-IslandControl HomeDownloads
    Wait-Island { @(Get-Process FlowIsland | Where-Object { $_.Path -eq $exe }).Count -eq 1 } 'worker exits on download page'
    Invoke-IslandControl HomeHardware
    Move-IslandPointer HomeTitle 80 0
    Wait-Island { (Test-IslandVisible CpuName) -or (Test-IslandVisible TitleLine) } 'swipe previous'
    if (Test-IslandVisible TitleLine) { Move-IslandPointer TitleLine 80 0 }
    Wait-Island { Test-IslandVisible CpuName } 'swipe reaches hardware'
    Invoke-IslandControl HomeSettings
    Invoke-IslandMenuItem '打开总览'
    Invoke-IslandControl HomeSettings
    Invoke-IslandMenuItem '硬件监控'
    Check-Hardware
    Invoke-IslandControl HomeFold
    Set-IslandView '--hardware'
    Check-Hardware
} finally {
    Set-IslandView ''
    Wait-Island { @(Get-Process FlowIsland | Where-Object { $_.Path -eq $exe }).Count -eq 1 } 'worker exits on fold'
}
