# Exercise the unpacked single-file release without launching the desktop UI.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$base=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\build')).Path
$zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $base 'FlowIsland-win-x64.zip'))
$folder=Join-Path ([IO.Path]::GetTempPath()) ('Flow Island '+[guid]::NewGuid().ToString('N'))
$exe=Join-Path $folder 'FlowIsland.exe'
try {
    if ($zip.Entries.Count -ne 1 -or $zip.Entries[0].FullName -ne 'FlowIsland.exe') { throw 'Unexpected files in archive' }
    [IO.Directory]::CreateDirectory($folder) | Out-Null
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.Entries[0],$exe)
    if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath (Join-Path $base 'FlowIsland.exe')).Hash) { throw 'EXE mismatch' }
    'PASS single-file ZIP matches release'
    $start=New-Object Diagnostics.ProcessStartInfo
    $start.FileName=$exe
    $start.WorkingDirectory=$folder
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true
    $start.RedirectStandardInput=$true
    $start.Arguments='--sensor-worker'
    $start.EnvironmentVariables['PATH']="$env:windir\System32;$env:windir"
    $proc=[Diagnostics.Process]::Start($start)
    try {
        # Send both commands, then EOF. The reader only writes a small binary response.
        $proc.StandardInput.WriteLine('read')
        $proc.StandardInput.Flush()
        Start-Sleep -Milliseconds 350
        $proc.StandardInput.WriteLine('read')
        $proc.StandardInput.Close()
        $output=New-Object IO.MemoryStream
        $drain=$proc.StandardOutput.BaseStream.CopyToAsync($output)
        if (!$proc.WaitForExit(15000) -or $proc.ExitCode -ne 0 -or !$drain.Wait(1000)) { throw 'Portable worker failed' }
        $output.Position=0
        $reader=New-Object IO.BinaryReader($output)
        try {
            foreach($sample in 1,2) {
                $cpu=$reader.ReadString()
                $load=$reader.ReadDouble()
                $temp=$reader.ReadDouble()
                $used=$reader.ReadInt64()
                $total=$reader.ReadInt64()
                $cards=$reader.ReadInt32()
                if (!$cpu -or $total -le 0 -or $used -lt 0 -or $used -gt $total -or $cards -lt 0 -or $cards -gt 128) {throw 'Invalid portable sample'}
                if($sample -eq 2 -and !($load -ge 0 -and $load -le 100)){throw 'CPU unavailable'}
                for($i=0;$i -lt $cards;$i++) {
                    $null=$reader.ReadString()
                    if ($reader.ReadBytes(32).Length -ne 32) { throw 'Incomplete GPU metrics' }
                }
                $source=$reader.ReadByte()
                "PASS portable sample $sample CPU=$load RAM=$used/$total GPUs=$cards temperature=$temp source=$source"
            }
            if ($output.Position -ne $output.Length) { throw 'Trailing data' }
        } finally { $reader.Dispose() }
    } finally {
        if (!$proc.HasExited) { $proc.Kill(); $proc.WaitForExit(3000) | Out-Null }
        $proc.Dispose()
    }
} finally {
    $zip.Dispose()
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
    if (Test-Path -LiteralPath $folder) { [IO.Directory]::Delete($folder,$false) }
}
