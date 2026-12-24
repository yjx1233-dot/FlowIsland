# Windows PowerShell 5.1

# Run only when testing Windows notification access. The listener must be off initially.
. (Join-Path $PSScriptRoot 'Desktop.ps1')
$toast=Join-Path $PSScriptRoot 'RealToast.ps1'
function Open-Notifications {
 Set-IslandView '--home'
 Move-IslandPointer 'HomeNotices'
 Assert-Island (Test-IslandVisible ActivityAction) 'notifications page opened'
}
Open-Notifications
Assert-Island ((Get-IslandElement ActivityAction).Current.Name -eq '开启 Windows 通知') 'listener initially off'
try {
 Move-IslandPointer ActivityAction
 Wait-Island { (Get-IslandElement PreviewAction).Current.Name -eq '显示后续正文' } 'Windows permission' 8
 foreach ($visible in $false,$true) {
   if ($visible) { Move-IslandPointer PreviewAction }
   Move-IslandPointer HomeFold
   try {
     & $toast | Out-Null
     if ($visible) {
       Wait-Island { (Get-IslandElement PopupTitle).Current.Name -match 'FlowIsland 本地测试通知' } 'test toast title'
       Move-IslandPointer PopupTitle
       Assert-Island ((Get-IslandElement ActivityText).Current.Name -match '仅用于本地验收') 'test toast body'
     } else {
       Wait-Island { (Get-IslandElement PopupTitle).Current.Name -match '收到新通知' } 'private toast popup'
       Assert-Island ((Get-IslandElement PopupTitle).Current.Name -notmatch 'FlowIsland 本地测试通知') 'title hidden'
       Move-IslandPointer PopupTitle
       Assert-Island ((Get-IslandElement ActivityText).Current.Name -match '已隐藏') 'masked details'
     }
   } finally { & $toast -Action Cleanup | Out-Null }
 }
} finally {
 if (!(Test-IslandVisible ActivityAction)) { Open-Notifications }
 if ((Get-IslandElement ActivityAction).Current.Name -eq '关闭通知') { Move-IslandPointer ActivityAction }
 Assert-Island ((Get-IslandElement ActivityName).Current.Name -eq '通知未开启') 'listener disabled'
 Set-IslandView '--home'
}
