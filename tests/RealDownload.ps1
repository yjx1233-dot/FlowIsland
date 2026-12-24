# Windows PowerShell 5.1. Run in live mini view or open HomeDownloads from the live overview first.
# Observes only this run's file and visible FlowIsland download UI. No UI input.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if (-not ('IslandDownloadProbe' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public sealed class IslandDownloadProbe : IDisposable
{
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(IntPtr cls, string title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    public static string Downloads()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr path;
        int hr = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out path);
        try { Marshal.ThrowExceptionForHR(hr); return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    public static IntPtr IslandWindow()
    {
        IntPtr hwnd = FindWindow(IntPtr.Zero, "FlowIsland");
        int pid;
        if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out pid) != 0)
            using (var process = Process.GetProcessById(pid))
                if (process.ProcessName == "FlowIsland") return hwnd;
        return IntPtr.Zero;
    }

    public const int Size = 2 * 1024 * 1024;
    readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
    readonly Thread worker;
    readonly string name;
    public readonly string Url;
    public volatile int Milliseconds;
    public volatile string Failure;

    public IslandDownloadProbe(string name)
    {
        this.name = name;
        listener.Start();
        Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/" + name;
        worker = new Thread(Serve) { IsBackground = true };
        worker.Start();
    }

    void Serve()
    {
        try
        {
            // Chromium can open and close a speculative socket before the GET.
            for (int attempt = 0; attempt < 8; attempt++)
            using (var client = listener.AcceptTcpClient())
            using (var stream = client.GetStream())
            {
                stream.ReadTimeout = stream.WriteTimeout = 3000;
                var reader = new StreamReader(stream, Encoding.ASCII);
                string first;
                try { first = reader.ReadLine(); }
                catch (IOException) { continue; }
                if (first != "GET /" + name + " HTTP/1.1") continue;
                while (!String.IsNullOrEmpty(reader.ReadLine())) { }
                byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n" +
                    "Content-Disposition: attachment; filename=\"" + name + "\"\r\nContent-Length: " +
                    Size + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
                stream.Write(header, 0, header.Length);
                byte[] block = new byte[32768];
                for (int i = 0; i < block.Length; i++) block[i] = (byte)(i % 64 == 63 ? '\n' : 'A');
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < Size / block.Length; i++)
                {
                    int wait = i * 125 - (int)timer.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep(wait);
                    stream.Write(block, 0, block.Length);
                }
                Milliseconds = (int)timer.ElapsedMilliseconds;
                return;
            }
            Failure = "Expected GET not received.";
        }
        catch (Exception ex) { Failure = ex.GetBaseException().GetType().Name + " " + ex.GetBaseException().Message; }
    }

    public void Dispose() { listener.Stop(); worker.Join(3500); }
}
'@
}

function Get-IslandControlText($Root, [string]$Id) {
    $match = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $control = $Root.FindFirst([Windows.Automation.TreeScope]::Descendants, $match)
    if ($control -and !$control.Current.IsOffscreen) { return $control.Current.Name }
}

function Get-IslandDownloadStatus([string]$Name) {
    $hwnd = [IslandDownloadProbe]::IslandWindow()
    if ($hwnd -eq [IntPtr]::Zero) { return }
    $root = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $summary = Get-IslandControlText $root Summary
    if ($summary -and $summary.EndsWith($Name)) {
        return @{ View = 'Summary'; Status = $summary }
    }
    if ((Get-IslandControlText $root HomeTitle) -eq '下载' -and
        (Get-IslandControlText $root ActivityName) -eq $Name) {
        return @{ View = 'ActivityText'; Status = (Get-IslandControlText $root ActivityText) }
    }
}

# Edge on this machine uses the target name + .crdownload. A random temporary
# name cannot be safely attributed to this run by polling a shared directory.
$candidates = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
)
$exe = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (!$exe) { throw 'Edge not found.' }

$tag = 'FI-' + [guid]::NewGuid().ToString('N')
$name = $tag + '.txt'
$folder = [IslandDownloadProbe]::Downloads()
if (![IO.Directory]::Exists($folder)) { throw 'Downloads folder unavailable.' }
$final = Join-Path $folder $name
$partial = "$final.crdownload"
if ([IO.File]::Exists($final) -or [IO.File]::Exists($partial)) { throw 'Test file already exists.' }
$temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$profileDir = Join-Path $temp $tag
$server = $process = $null
$sawPartial = $grew = $started = $speed = $completed = $saved = $false
$previous = 0
[void](New-Item -Path $profileDir -ItemType Directory)
try {
    $default = New-Item -Path (Join-Path $profileDir Default) -ItemType Directory
    $prefs = @{download=@{default_directory=$folder;prompt_for_download=$false}} | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $default.FullName Preferences), $prefs)
    $server = [IslandDownloadProbe]::new($name)
    $arguments = @('--headless=new', ('--user-data-dir="' + $profileDir + '"'),
        '--no-first-run','--no-default-browser-check','--disable-background-networking',
        '--disable-sync','--no-proxy-server',$server.Url)
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -PassThru -WindowStyle Hidden
    Write-Output ("Launched {0} with isolated profile, loopback HTTP, 2 MiB" -f $process.ProcessName)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 25) {
        if ($server.Failure) { throw "Loopback HTTP transfer failed. $($server.Failure)" }
        $file = [IO.FileInfo]::new($partial)
        if ($file.Exists) {
            if ($sawPartial -and $file.Length -gt $previous) { $grew = $true }
            $previous = $file.Length
            $sawPartial = $true
        }
        $file = [IO.FileInfo]::new($final)
        $saved = $file.Exists -and $file.Length -eq [IslandDownloadProbe]::Size
        $ui = Get-IslandDownloadStatus $name
        if ($ui -and $ui.Status) {
            if (!$saved -and $sawPartial -and !$started) {
                $started = $true
                Write-Output "UIA $($ui.View) started"
            }
            if (!$saved -and !$speed -and $ui.Status -match '([1-9]\d*(?:[.,]\d+)? [KMG]?B/s)') {
                $speed = $true
                Write-Output "UIA $($ui.View) speed $($Matches[1])"
            }
            if ($saved -and $ui.Status -match '\u4e0b\u8f7d\u5b8c\u6210') {
                $completed = $true
                Write-Output "UIA $($ui.View) completed"
                break
            }
        }
        Start-Sleep -Milliseconds 220
    }
    Write-Output "HTTP $($server.Milliseconds) ms, .crdownload=$sawPartial growth=$grew saved=$saved"
    if (!$grew -or !$saved -or $server.Milliseconds -lt 6000 -or $server.Milliseconds -gt 9000) {
        throw 'Native download not verified.'
    }
    if (!$started -or !$speed -or !$completed) {
        throw "Incomplete UIA verification (start=$started speed=$speed complete=$completed). Check live mini or downloads page."
    }
}
finally {
    if ($process) {
        if (!$process.HasExited) { $process.Kill(); [void]$process.WaitForExit(5000) }
        $process.Dispose()
    }
    if ($server) { $server.Dispose() }
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        try {
            foreach ($path in $partial,$final) {
                if ([IO.File]::Exists($path)) { Remove-Item -LiteralPath $path -Force }
            }
            if (Test-Path -LiteralPath $profileDir) {
                $actual = (Resolve-Path -LiteralPath $profileDir).ProviderPath
                if ($actual -ne (Join-Path $temp $tag) -or
                    ((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                    throw 'Refusing unexpected profile path.'
                }
                Remove-Item -LiteralPath $actual -Force -Recurse
            }
            break
        } catch {
            if ($attempt -eq 19) { throw }
            Start-Sleep -Milliseconds 250
        }
    }
}
Write-Output 'PASS native download, FlowIsland UIA and cleanup'
