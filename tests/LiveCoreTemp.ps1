# Compare the running release with Core Temp's documented, read-only shared data.
# No mouse movement, temperature overrides or driver configuration.
. (Join-Path $PSScriptRoot 'Desktop.ps1')

function Get-HighestCoreTemperature {
    $map=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('CoreTempMappingObjectEx',[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
    try {
        $view=$map.CreateViewAccessor(0,2686,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
        try {
            $count=[long]$view.ReadUInt32(1536)*$view.ReadUInt32(1540)
            $fahrenheit=$view.ReadByte(2684)
            if ($count -lt 1 -or $count -gt 256 -or $fahrenheit -gt 1 -or $view.ReadByte(2685)) { throw 'Invalid source or delta mode' }
            $highest=0
            for ($index=0;$index -lt $count;$index++) {
                $value=[double]$view.ReadSingle(1544+4*$index)
                if ($fahrenheit) { $value=($value-32)/1.8 }
                if (!($value -gt 0 -and $value -le 150)) { throw 'Invalid temperature' }
                if ($value -gt $highest){ $highest=$value }
            }
            return $highest
        } finally { $view.Dispose() }
    } finally { $map.Dispose() }
}

function Test-TemperaturePage([string]$field) {
    $matchesSeen=0
    $seen=@{}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while($watch.ElapsedMilliseconds -lt 8500 -and $matchesSeen -lt 3) {
        $source=Get-HighestCoreTemperature
        $element=Get-IslandElement $field
        if ($element -and !$element.Current.IsOffscreen -and $element.Current.Name -match '([0-9]+(?:[.,][0-9]+)?)\s*\u00B0C') {
            $number=[double]($Matches[1] -replace ',','.')
            if ([Math]::Abs($source-$number) -le 0.0501 -and !$seen.ContainsKey($number)) {
                $seen[$number]=$true
                $matchesSeen++
                "$field CoreTemp=$source display=$number"
            }
        }
        Start-Sleep -Milliseconds 110
    }
    Assert-Island ($matchesSeen -ge 1) "$field matches Core Temp to 0.1 C ($matchesSeen distinct samples)"
}

$null=Get-HighestCoreTemperature
try {
    Set-IslandView '--home'
    Test-TemperaturePage OverviewCpuTemp
    Set-IslandView '--hardware'
    Test-TemperaturePage CpuTemp
} finally {
    Set-IslandView ''
    Wait-Island { @(Get-Process FlowIsland | Where-Object { $_.Path -eq $exe }).Count -eq 1 } 'sensor worker exits on fold'
}
