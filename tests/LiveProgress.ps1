# Windows PowerShell 5.1. Controlled browser packets to the running release.
# Only run without other active downloads. No browser profile or registry changes.
. (Join-Path $PSScriptRoot 'Desktop.ps1')
$root=Split-Path -Parent $PSScriptRoot
$hostExe=Join-Path ([IO.Path]::GetTempPath()) ("IslandDownload-" + [guid]::NewGuid().ToString('N') + ".exe")
$source=Join-Path $root "src\DownloadProgress.cs"
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /langversion:5 /platform:x64 /optimize+ /r:System.Web.Extensions.dll "/out:$hostExe" "$root\browser\NativeHost.cs" $source
if ($LASTEXITCODE) {throw 'Bridge build failed'}
$process=New-Object Diagnostics.Process
$process.StartInfo.FileName=$hostExe
$process.StartInfo.Arguments='chrome-extension://oonbkkhoilgajenobkleepnakhclonlg/'
$process.StartInfo.UseShellExecute=$false
$process.StartInfo.RedirectStandardInput=$true
$process.StartInfo.CreateNoWindow=$true
$pipe=$null
$started=$false
try {
    Set-IslandView '--home'
    Move-IslandPointer HomeDownloads
    Assert-Island ((Test-IslandVisible ActivityName) -and
        (Get-IslandElement ActivityName).Current.Name -eq '暂无下载') 'no other active download'
    $started=$process.Start()
    $pipe=New-Object IO.BinaryWriter($process.StandardInput.BaseStream)
    function Send-ProgressCase([int]$amount,[int]$total,[string]$state,[string]$expected){
        $count=if($state -eq 'active'){1}else{0}
        $json=ConvertTo-Json -InputObject @('e-123','FlowIsland-Probe.bin',$amount,$total,$count,$state) -Compress
        $packet=[Text.Encoding]::UTF8.GetBytes($json)
        $pipe.Write([int]$packet.Length)
        $pipe.Write($packet)
        $pipe.Flush()
        Wait-Island {
            (Get-IslandElement ActivityName).Current.Name -eq 'FlowIsland-Probe.bin' -and
            (Get-IslandElement ActivityText).Current.Name -match $expected
        } "download $amount / $total $state" 4
        Assert-Island ((Test-IslandVisible DownloadTotal) -eq ($total -gt 0)) 'meter matches availability of total'
    }
    Send-ProgressCase 1000 -1 active '^[^%]+$'
    Send-ProgressCase 750000 3000000 active '^25%'
    Move-IslandPointer HomeFold
    Assert-Island ((Get-IslandElement Summary).Current.Name -like '*FlowIsland-Probe.bin') 'download in compact island'
    Move-IslandPointer Summary
    Assert-Island (Test-IslandVisible HomeDownloads) 'compact download opens overview'
    Move-IslandPointer HomeDownloads
    Send-ProgressCase 2000000 3000000 active '^66%'
    Send-ProgressCase 3000000 3000000 active '^99%'
    Send-ProgressCase 3000000 3000000 complete '100%'
    $pipe.Dispose()
    $pipe=$null
    Assert-Island ($process.WaitForExit(4000) -and $process.ExitCode -eq 0) 'host exits on end of input'
    Wait-Island { (Get-IslandElement ActivityName).Current.Name -eq '暂无下载' } 'expired completion removed' 8
    Move-IslandPointer PreviewAction
    Assert-Island (Test-IslandVisible HomeDownloads) 'download page returned to overview'
} finally {
    if($pipe){ $pipe.Dispose() }
    if($started -and !$process.HasExited){ [void]$process.WaitForExit(2000) }
    $process.Dispose()
    Remove-Item -LiteralPath $hostExe -Force -ErrorAction SilentlyContinue
    Set-IslandView ''
}
