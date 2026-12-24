# Manual, current-user registration for one explicitly chosen browser.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Install','Remove')][string]$Action,
    [Parameter(Mandatory)][ValidateSet('Edge','Chrome')][string]$Browser
)
$ErrorActionPreference = 'Stop'
$hostName = 'io.flowisland.downloads'
$extensionId = 'oonbkkhoilgajenobkleepnakhclonlg'
$vendor = if ($Browser -eq 'Edge') { 'Microsoft\Edge' } else { 'Google\Chrome' }
$key = "HKCU:\Software\$vendor\NativeMessagingHosts\$hostName"
$folder = Join-Path $env:LOCALAPPDATA "FlowIsland\DownloadBridge\$Browser"
$binary = Join-Path $folder 'DownloadHost.exe'
$manifest = Join-Path $folder 'host.json'
$extension = Join-Path $folder 'extension'
$existing = if (Test-Path -LiteralPath $key) { (Get-Item -LiteralPath $key).GetValue('') }
if ($existing -and $existing -ne $manifest) { throw 'Different host registration exists.' }
if ($Action -eq 'Remove') {
    if ($existing -eq $manifest) {
        $entry = Get-Item -LiteralPath $key
        if ($entry.SubKeyCount -or $entry.ValueCount -ne 1) { throw 'Unexpected registration contents.' }
        Remove-Item -LiteralPath $key
    }
    foreach ($path in $manifest,$binary,"$extension\manifest.json","$extension\downloads.js") {
        if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path }
    }
    foreach ($path in $extension,$folder) {
        if ([IO.Directory]::Exists($path) -and ![IO.Directory]::GetFileSystemEntries($path).Length) {
            [IO.Directory]::Delete($path)
        }
    }
    return
}

$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$source = Join-Path $PSScriptRoot '..\src\DownloadProgress.cs'
[void](New-Item -ItemType Directory -Force -Path $extension)
& $csc /nologo /optimize+ /langversion:5 /platform:x64 /r:System.Web.Extensions.dll "/out:$binary" "$PSScriptRoot\NativeHost.cs" $source
if ($LASTEXITCODE) { throw 'Native host build failed.' }
foreach ($file in 'manifest.json','downloads.js') {
    Copy-Item -LiteralPath "$PSScriptRoot\extension\$file" -Destination $extension -Force
}
$json = @{
    name = $hostName
    description = 'FlowIsland download byte counts'
    path = $binary
    type = 'stdio'
    allowed_origins = @("chrome-extension://$extensionId/")
} | ConvertTo-Json
[IO.File]::WriteAllText($manifest, $json)
if (!(Test-Path -LiteralPath $key)) { [void](New-Item -Path $key -Force) }
Set-Item -LiteralPath $key -Value $manifest
Write-Output "Load unpacked in $Browser from $extension"
