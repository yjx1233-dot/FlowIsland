# Two Windows toasts in one burst. No output of any real notification text.
. (Join-Path $PSScriptRoot 'Desktop.ps1')
$toast=Join-Path $PSScriptRoot 'RealToast.ps1'
Set-IslandView '--home'
Move-IslandPointer HomeNotices
Assert-Island (Test-IslandVisible ActivityAction) 'notifications page opened'
Assert-Island ((Get-IslandElement ActivityAction).Current.Name -eq '开启 Windows 通知') 'listener initially off'
$popup=(Get-IslandElement PopupAction).Current.Name
try {
    Move-IslandPointer ActivityAction
    Wait-Island { (Get-IslandElement PreviewAction).Current.Name -eq '显示后续正文' } 'Windows notification access' 8
    Move-IslandPointer PreviewAction
    if ($popup -eq '自动弹出 · 关') { Invoke-IslandControl PopupAction }
    Invoke-IslandControl HomeFold
    & $toast -Example 3 | Out-Null
    Start-Sleep -Milliseconds 80
    & $toast -Example 4 | Out-Null
    Wait-Island { (Get-IslandElement PopupTitle).Current.Name -match '演示 · 第一条' } 'first toast' 6
    $start=[Diagnostics.Stopwatch]::StartNew()
    Wait-Island { (Get-IslandElement PopupQueue).Current.Name -eq '还有 1 条' } 'pending count' 4
    Assert-Island ((Get-IslandElement PopupTitle).Current.Name -match '演示 · 第一条') 'no overwrite'
    Wait-Island { (Get-IslandElement PopupTitle).Current.Name -match '演示 · 第二条' } 'second toast' 7
    Assert-Island ($start.ElapsedMilliseconds -gt 3800) 'first had its own reading interval'
    Wait-Island { !(Test-IslandVisible PopupTitle) } 'queue drained' 7
    Assert-Island ($start.ElapsedMilliseconds -gt 8500) 'second had its own reading interval'
    "elapsed=$($start.Elapsed.TotalSeconds)"
} finally {
    foreach ($n in 3,4) { & $toast -Example $n -Action Cleanup | Out-Null }
    Set-IslandView '--home'
    Move-IslandPointer HomeNotices
    if ((Get-IslandElement ActivityAction).Current.Name -eq '关闭通知') { Invoke-IslandControl ActivityAction }
    if ((Get-IslandElement PopupAction).Current.Name -ne $popup) { Invoke-IslandControl PopupAction }
    Assert-Island ((Get-IslandElement ActivityAction).Current.Name -eq '开启 Windows 通知') 'listener restored'
    Invoke-IslandControl HomeFold
}
