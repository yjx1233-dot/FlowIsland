param([switch]$Compare, [switch]$Load)
$ErrorActionPreference='Stop'
if ($Load) {
    Add-Type @'
using System;
using System.Diagnostics;
using System.Threading;
public static class BriefCpuLoad {
    public static void Start() {
        for (int i=0; i<3; ++i) {
            var thread=new Thread(delegate() {
                var duration=Stopwatch.StartNew();
                while (duration.ElapsedMilliseconds < 6500) Thread.SpinWait(10000);
            });
            thread.IsBackground=true;
            thread.Start();
        }
    }
}
'@
}

# Exercise the actual built-in worker from the single-file build. Synchronize
# with Core Temp's array updates, not two unrelated desktop refresh timers.
$exe=(Resolve-Path (Join-Path $PSScriptRoot '..\build\FlowIsland.exe')).Path
$token=[guid]::NewGuid().ToString('N')
$pipe=[IO.Pipes.NamedPipeServerStream]::new('FlowIsland.Thermal.'+$token,[IO.Pipes.PipeDirection]::InOut,
    1,[IO.Pipes.PipeTransmissionMode]::Byte,[IO.Pipes.PipeOptions]::Asynchronous)
function Get-Builtin {
    $pipe.WriteByte(1)
    $source=$reader.ReadByte()
    $result=$reader.ReadDouble()
    if ($source -ne 7 -or !($result -gt 0 -and $result -le 150)) { throw "Expected hottest core, got $source / $result" }
    return $result
}
function Assert-Independent {
    if (Get-Process 'Core Temp' -ErrorAction SilentlyContinue) { throw 'Exit Core Temp before independent test' }
    try {
        $mapping = [IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('CoreTempMappingObjectEx',[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
        $mapping.Dispose()
        throw 'Core Temp mapping remains'
    } catch [IO.FileNotFoundException] { }
}
$view=$map=$reader=$proc=$null
try {
    if ($Compare) {
        $map=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('CoreTempMappingObjectEx',[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
        $view=$map.CreateViewAccessor(0,2686,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
        $count=[long]$view.ReadUInt32(1536)*$view.ReadUInt32(1540)
        if ($count -lt 1 -or $count -gt 256 -or $view.ReadByte(2684) -or $view.ReadByte(2685)) { throw 'Need Celsius absolute readings' }
        $cores=New-Object 'single[]' $count
    } else { Assert-Independent }
    $wait=$pipe.WaitForConnectionAsync()
    $proc=Start-Process -FilePath $exe -Verb RunAs -ArgumentList '--thermal-worker',$token -WindowStyle Hidden -PassThru
    if (!$wait.Wait(8000)) { throw 'No worker connection' }
    $reader=[IO.BinaryReader]::new($pipe)
    $null=Get-Builtin
    $previous=''
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $started=$false
    while ($watch.ElapsedMilliseconds -lt 31000) {
        if ($Load -and !$started -and $watch.ElapsedMilliseconds -ge 11000) { [BriefCpuLoad]::Start(); $started=$true }
        if ($Compare) {
            Start-Sleep -Milliseconds 8
            if ($view.ReadArray(1544,$cores,0,[int]$count) -ne $count) {throw 'Invalid source'}
            $snapshot=$cores -join ','
            if ($snapshot -eq $previous) { continue }
            $previous=$snapshot
        } else { Assert-Independent; Start-Sleep -Milliseconds 980 }
        $t=$watch.ElapsedMilliseconds
        $value=Get-Builtin
        $ms=$watch.ElapsedMilliseconds-$t
        $reference=if ($Compare) { ($cores | Measure-Object -Maximum).Maximum }
        $phase=if (!$Load) {'idle'} elseif (!$started) {'before'} elseif ($t -lt 17500) {'load'} else {'after'}
        [pscustomobject]@{Time=(Get-Date -Format 'HH:mm:ss.fff'); Phase=$phase; Integrated=$value; CoreTemp=$reference; ReadMs=$ms}
    }
} finally {
    if ($reader) { $reader.Dispose() }
    $pipe.Dispose()
    if ($view) { $view.Dispose() }
    if ($map) { $map.Dispose() }
    if ($proc) { $proc.Dispose() }
}
