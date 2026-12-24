# Single harmless, silent, offline Windows local Toast helper for FlowIsland acceptance.
# Uses Windows PowerShell's own existing AUMID and removes ONLY its own (Tag, Group, AppId) toast.
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\RealToast.ps1                 # Send once
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\RealToast.ps1 -HoldSeconds 8  # Send, wait 8s, then remove self
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\RealToast.ps1 -Action Cleanup # Remove only this script's toast
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\RealToast.ps1 -Action DryRun  # Validate XML/WinRT without sending
[CmdletBinding()]
param(
    [ValidateSet('Send', 'Cleanup', 'DryRun')]
    [string]$Action = 'Send',

    [ValidateRange(0, 120)]
    [int]$HoldSeconds = 0,
    [ValidateRange(0,4)]
    [int]$Example = 0
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Fixed Windows PowerShell own AUMID (x64 vs x86). Never spoofs third-party apps.
$AppId = if ([Environment]::Is64BitProcess) {
    '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
} else {
    '{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}\WindowsPowerShell\v1.0\powershell.exe'
}

# Fixed tag/group (<=16 ASCII chars) so Cleanup removes ONLY this exact test notification.
$Tag   = 'FlowIslandTest1'
$Group = 'FlowIslandTest'

# Fixed harmless Chinese title/body via Unicode escapes (immune to PS 5.1 UTF-8 BOM/codepage issues).
# Title: "FlowIsland 本地测试通知"
# Body : "仅用于本地验收，静音无联网，稍后将精确清理。"
$Title = [regex]::Unescape('FlowIsland \u672c\u5730\u6d4b\u8bd5\u901a\u77e5')
$Body  = [regex]::Unescape('\u4ec5\u7528\u4e8e\u672c\u5730\u9a8c\u6536\uff0c\u9759\u97f3\u65e0\u8054\u7f51\uff0c\u7a0d\u540e\u5c06\u7cbe\u786e\u6e05\u7406\u3002')
if ($Example -gt 0) {
    $Tag="FlowDemo$Example"
    $Title=@('','演示 · 私密提醒','演示 · 项目讨论','演示 · 第一条','演示 · 第二条')[$Example]
    $Body=@('','此条用于检查小岛能否隐藏正文。',
        '明天上午十点的设计评审改到下午两点半，地点换到三楼玻璃会议室。请带上最新版原型，先演示下载提醒，再讨论通知记录如何保留。',
        '设计稿上传完成。','评审意见已收到。')[$Example]
}

[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
[Windows.UI.Notifications.ToastNotification, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null

function Remove-SelfToast {
    # Removes strictly the single toast identified by ($Tag, $Group, $AppId); never clears or reads other notifications.
    [Windows.UI.Notifications.ToastNotificationManager]::History.Remove($Tag, $Group, $AppId)
}

function New-SelfToast {
    $safeTitle = [System.Security.SecurityElement]::Escape($Title)
    $safeBody  = [System.Security.SecurityElement]::Escape($Body)
    $xmlText = @"
<toast>
  <visual>
    <binding template="ToastGeneric">
      <text>$safeTitle</text>
      <text>$safeBody</text>
    </binding>
  </visual>
  <audio silent="true"/>
</toast>
"@
    $doc = New-Object Windows.Data.Xml.Dom.XmlDocument
    $doc.LoadXml($xmlText)

    $toast = New-Object Windows.UI.Notifications.ToastNotification $doc
    $toast.Tag = $Tag
    $toast.Group = $Group
    $toast.ExpirationTime = [DateTimeOffset]::Now.AddMinutes(5)
    return $toast
}

if ($Action -eq 'DryRun') {
    $toast = New-SelfToast
    [PSCustomObject]@{
        Action = 'DryRun'
        AppId  = $AppId
        Tag    = $toast.Tag
        Group  = $toast.Group
        Title  = $Title
        Body   = $Body
        Xml    = $toast.Content.GetXml()
    } | Format-List
    return
}

if ($Action -eq 'Cleanup') {
    Remove-SelfToast
    Write-Output ("Cleaned up self toast only: Tag={0} Group={1} AppId={2}" -f $Tag, $Group, $AppId)
    return
}

$toast = New-SelfToast
$notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($AppId)
$notifier.Show($toast)
Write-Output ("Sent single silent local toast: Tag={0} Group={1} AppId={2}" -f $Tag, $Group, $AppId)

if ($HoldSeconds -gt 0) {
    try {
        Start-Sleep -Seconds $HoldSeconds
    } finally {
        Remove-SelfToast
        Write-Output ("Auto-cleaned up self toast only: Tag={0} Group={1}" -f $Tag, $Group)
    }
} else {
    Write-Output 'To remove only this test toast: powershell -NoProfile -ExecutionPolicy Bypass -File tests\RealToast.ps1 -Action Cleanup'
}
