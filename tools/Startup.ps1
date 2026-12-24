[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('Enable', 'Disable')]
    [string]$Action,
    [ValidateNotNullOrEmpty()]
    [string]$StartupFolder = [Environment]::GetFolderPath(
        [Environment+SpecialFolder]::Startup, [Environment+SpecialFolderOption]::DoNotVerify),
    [ValidateNotNullOrEmpty()]
    [string]$Executable
)
$ErrorActionPreference = 'Stop'
# With powershell.exe -File the script root may be empty during parameter binding.
if (!$PSBoundParameters.ContainsKey('Executable')) {
    $Executable = Join-Path (Split-Path -Parent $PSScriptRoot) 'build\FlowIsland.exe'
}
if ([string]::IsNullOrWhiteSpace($StartupFolder) -or ![IO.Path]::IsPathRooted($StartupFolder)) {
    throw '无法定位当前用户的启动文件夹。'
}
$folder = [IO.Path]::GetFullPath($StartupFolder)
$path = [IO.Path]::Combine($folder, 'FlowIsland.lnk')
$marker = 'FlowIsland - Start at sign-in (FlowIsland.Startup.v1)'
if ($Action -eq 'Enable') {
    if (![IO.File]::Exists($Executable) -or [IO.Path]::GetFileName($Executable) -ine 'FlowIsland.exe') {
        throw "找不到 FlowIsland.exe。请先完整解压文件夹，确认程序位于 $Executable"
    }
    $target = [IO.Path]::GetFullPath($Executable)
    [void][IO.Directory]::CreateDirectory($folder)
}
if ($Action -eq 'Disable' -and ![IO.File]::Exists($path)) {
    Write-Output '当前用户没有此脚本创建的启动项。'
    return
}

$shell = New-Object -ComObject WScript.Shell
$shortcut = $null
try {
    # Only update our own shortcut. Never take over a user's existing link.
    $existing = Test-Path -LiteralPath $path
    $shortcut = $shell.CreateShortcut($path)
    if ($existing -and ($shortcut.Description -cne $marker -or
        [IO.Path]::GetFileName($shortcut.TargetPath) -ine 'FlowIsland.exe' -or
        ![string]::IsNullOrEmpty($shortcut.Arguments))) {
        throw "发现同名的其他启动项，已保留原文件。请先检查 $path"
    }
    if ($Action -eq 'Disable') {
        Remove-Item -LiteralPath $path -ErrorAction Stop
        Write-Output '已取消 FlowIsland 登录自启。正在运行的程序不会退出。'
        return
    }
    $shortcut.TargetPath = $target
    $shortcut.WorkingDirectory = [IO.Path]::GetDirectoryName($target)
    $shortcut.Arguments = ''
    $shortcut.Description = $marker
    $shortcut.WindowStyle = 1
    $shortcut.IconLocation = "$target,0"
    $shortcut.Save()
    if (![IO.File]::Exists($path)) { throw '未能保存登录启动项。' }
    Write-Output "已设置当前用户登录 Windows 时启动 FlowIsland。程序路径为 $target"
    Write-Output '如移动文件夹，请从新位置再次运行开启脚本。'
} finally {
    if ($null -ne $shortcut) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut) }
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
}
