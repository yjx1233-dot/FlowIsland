# Isolated Edge test. No registry changes, shared browser profile or HTTP server.
# Capture genuine downloads API messages instead of registering a native host,
# then replay them through the host's binary stdin to a private test channel.
$ErrorActionPreference = 'Stop'
$parent = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$tag = 'IslandBridge-' + [guid]::NewGuid().ToString('N')
$work = Join-Path $parent $tag
$root = Split-Path -Parent $PSScriptRoot
$edge = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft\Edge\Application\msedge.exe'
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$process = $null
[void](New-Item -ItemType Directory -Path $work)
try {
    $dest = New-Item -ItemType Directory -Path "$work\extension"
    $files = New-Item -ItemType Directory -Path "$work\files"
    $profile = New-Item -ItemType Directory -Path "$work\profile\Default"
    $prefs = @{download=@{default_directory=$files.FullName;prompt_for_download=$false}} | ConvertTo-Json
    [IO.File]::WriteAllText("$profile\Preferences", $prefs)
    Copy-Item -LiteralPath "$root\browser\extension\manifest.json" -Destination $dest.FullName
    $stub = @'
const observed = [];
chrome.runtime.connectNative = function (host) {
  if (host !== "io.flowisland.downloads") throw Error("Unexpected native host");
  return {
    onDisconnect: { addListener() {} }, disconnect() {},
    postMessage(row) {
      if (row[1] !== "flow-probe.txt") return;
      observed.push(row);
      if (row[5] === "complete") {
        const body = JSON.stringify([chrome.runtime.id, observed]);
        chrome.downloads.download({url:"data:text/plain," + encodeURIComponent(body), filename:"frames.txt"});
      }
    }
  };
};
setTimeout(() => chrome.downloads.download({
  url: "data:text/plain," + "A".repeat(5000000), filename: "flow-probe.txt"
}), 1200);
'@
    $worker = [IO.File]::ReadAllText("$root\browser\extension\downloads.js")
    [IO.File]::WriteAllText("$dest\downloads.js", $stub + [Environment]::NewLine + $worker)
    $options = @('--headless=new', ('--user-data-dir="' + $work + '\profile"'),
        ('--load-extension="' + $dest.FullName + '"'), '--no-default-browser-check',
        '--disable-background-networking', '--disable-sync', '--no-first-run', 'about:blank')
    $process = Start-Process -FilePath $edge -ArgumentList $options -WindowStyle Hidden -PassThru
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath "$files\frames.txt") -and $timer.ElapsedMilliseconds -lt 15000) {
        Start-Sleep -Milliseconds 100
    }
    if ((Get-Item -LiteralPath "$files\flow-probe.txt").Length -ne 5000000) { throw 'Wrong downloaded size' }
    $frames = [IO.File]::ReadAllText("$files\frames.txt") | ConvertFrom-Json
    if ($frames[0] -ne 'oonbkkhoilgajenobkleepnakhclonlg') { throw 'Unexpected extension origin' }
    $rows = $frames[1]
    $live = $null
    foreach ($row in $rows) {
        if ($row.Count -ne 6 -or $row[1] -ne 'flow-probe.txt') { throw 'Unexpected frame fields' }
        if ($row[5] -eq 'active' -and $row[3] -eq 5000000) { $live = $row }
    }
    if (!$live -or $rows[-1][5] -ne 'complete' -or $rows[-1][2] -ne 5000000) { throw 'Missing Edge progress' }
    'PASS isolated Edge extension, actual active total and completed bytes = 5000000'

    $shared = [IO.File]::ReadAllText("$root\src\DownloadProgress.cs")
    if (!$shared.Contains('"FlowIsland.Downloads.v1"')) { throw 'Cannot isolate production channel' }
    [IO.File]::WriteAllText("$work\Channel.cs", $shared.Replace('"FlowIsland.Downloads.v1"', ('"' + $tag + '"')))
    & $csc /nologo /langversion:5 /platform:x64 /warnaserror /r:System.Web.Extensions.dll "/out:$work\Host.exe" "$work\Channel.cs" "$root\browser\NativeHost.cs"
    if ($LASTEXITCODE) { throw 'Native host build failed' }
    $driver = @'
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Island;
class Replay
{
    static int Main(string[] args)
    {
        using (var channel = new DownloadChannel(DownloadChannel.DefaultName, false))
        using (var host = new Process())
        {
            host.StartInfo = new ProcessStartInfo(args[0], args[1]) {
                UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
            host.Start();
            try
            {
                using (var pipe = new BinaryWriter(host.StandardInput.BaseStream))
                {
                    for (int i = 2; i < args.Length; i++)
                    {
                        byte[] packet = File.ReadAllBytes(args[i]);
                        pipe.Write(packet.Length);
                        pipe.Write(packet);
                        pipe.Flush();
                        var sw = Stopwatch.StartNew();
                        for (;;)
                        {
                            var update = channel.Read(DateTime.UtcNow.Ticks);
                            if (update != null && update.Name == "flow-probe.txt" &&
                                update.Total == 5000000 && update.Complete == (i == 3)) break;
                            if (sw.ElapsedMilliseconds >= 3000 || host.HasExited) return 1;
                            System.Threading.Thread.Sleep(15);
                        }
                    }
                }
                return host.WaitForExit(3000) ? host.ExitCode : 2;
            }
            finally { if (!host.HasExited) host.Kill(); }
        }
    }
}
'@
    [IO.File]::WriteAllText("$work\Replay.cs", $driver)
    & $csc /nologo /langversion:5 /platform:x64 /warnaserror "/out:$work\Replay.exe" "$work\Channel.cs" "$work\Replay.cs"
    if ($LASTEXITCODE) { throw 'Replay build failed' }
    [IO.File]::WriteAllText("$work\active", (ConvertTo-Json -InputObject $live -Compress))
    [IO.File]::WriteAllText("$work\complete", (ConvertTo-Json -InputObject $rows[-1] -Compress))
    & "$work\Replay.exe" "$work\Host.exe" "chrome-extension://$($frames[0])/" "$work\active" "$work\complete"
    if ($LASTEXITCODE) { throw 'Native replay failed' }
    'PASS captured messages through native host, private shared memory, host exit on EOF'
} finally {
    if ($process) {
        if (!$process.HasExited) { $process.Kill(); [void]$process.WaitForExit(5000) }
        $process.Dispose()
    }
    for ($i = 0; $i -lt 20; ++$i) {
        if (!(Test-Path -LiteralPath $work)) { break }
        $actual = (Resolve-Path -LiteralPath $work).ProviderPath
        if ($actual -ne (Join-Path $parent $tag) -or
            ((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Unexpected test directory'
        }
        try { Remove-Item -LiteralPath $actual -Force -Recurse; break }
        catch { if ($i -eq 19) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
