# Windows PowerShell 5.1. Interactive acceptance for the running release.
# Use only with permission to enable notification access and show subsequent text.
. (Join-Path $PSScriptRoot 'Desktop.ps1')
$toast = Join-Path $PSScriptRoot 'RealToast.ps1'

function Get-PopupLabel([string]$Id) {
    $item = Get-IslandElement $Id
    if ($item -and !$item.Current.IsOffscreen) { return $item.Current.Name }
    return ''
}

function Open-NoticeSettings {
    Set-IslandView '--home'
    Move-IslandPointer HomeNotices
    Wait-Island { (Get-PopupLabel ActivityAction) -in '开启 Windows 通知','关闭通知' } 'notification settings'
}

function Set-NoticeOption([string]$Id, [string]$Target) {
    $allowed = if ($Id -eq 'PreviewAction') { '显示后续正文','隐藏正文' } else { '自动弹出 · 开','自动弹出 · 关' }
    $before = Get-PopupLabel $Id
    if ($before -notin $allowed -or $Target -notin $allowed) { throw "Unknown switch state: $Id" }
    if ($before -ne $Target) { Move-IslandPointer $Id }
    Wait-Island { (Get-PopupLabel $Id) -eq $Target } "$Id = $Target"
}

function Test-PopupVisible {
    return ((Test-IslandVisible DismissPopup) -or (Test-IslandVisible PopupTitle) -or (Test-IslandVisible PopupText))
}

function Test-CompactIsland {
    return ((Test-IslandVisible Summary) -or (Test-IslandVisible CodexMini))
}

function Fold-ForToast {
    Move-IslandPointer HomeFold
    Wait-Island { (Test-CompactIsland) -and !(Test-PopupVisible) } 'compact before toast' 8
}

function Test-NoticeExample([int]$Example, [scriptblock]$Check) {
    Fold-ForToast
    try {
        & $toast -Action Send -Example $Example | Out-Null
        & $Check
    } finally {
        & $toast -Action Cleanup -Example $Example | Out-Null
    }
}

Open-NoticeSettings
$initialListener = Get-PopupLabel ActivityAction
$initialPreview = $null
$initialPopup = Get-PopupLabel PopupAction
try {
    if ($initialListener -eq '开启 Windows 通知') { Move-IslandPointer ActivityAction }
    Wait-Island {
        (Get-PopupLabel ActivityAction) -eq '关闭通知' -and
        (Get-PopupLabel PreviewAction) -in '显示后续正文','隐藏正文' -and
        (Get-PopupLabel PopupAction) -in '自动弹出 · 开','自动弹出 · 关'
    } 'notification access and switches ready' 10
    $initialPreview = Get-PopupLabel PreviewAction
    if (!$initialPopup) { $initialPopup = Get-PopupLabel PopupAction }

    # PreviewAction describes the next action. PopupAction describes current state.
    Set-NoticeOption PreviewAction '显示后续正文'
    Set-NoticeOption PopupAction '自动弹出 · 开'
    Test-NoticeExample 1 {
        Wait-Island { (Test-IslandVisible DismissPopup) -and (Test-IslandVisible PopupTitle) } 'private popup visible' 8
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $masked = $false
        do {
            $title = Get-PopupLabel PopupTitle
            $body = Get-PopupLabel PopupText
            if ("$title $body" -match '私密提醒|此条用于检查|小岛能否隐藏正文') { throw 'Private example text leaked' }
            if ($title -eq '收到新通知' -and $body -eq '正文已隐藏') { $masked = $true }
            if ($timer.ElapsedMilliseconds -gt 7000) { throw 'Popup did not fold automatically' }
            Start-Sleep -Milliseconds 120
        } while (Test-PopupVisible)
        Assert-Island $masked 'private popup masks title and body'
        Assert-Island ($timer.ElapsedMilliseconds -ge 3800 -and $timer.ElapsedMilliseconds -le 7300) 'popup folds after about five seconds'
        Wait-Island { Test-CompactIsland } 'returns to compact island'
    }

    Open-NoticeSettings
    Set-NoticeOption PreviewAction '隐藏正文'
    Test-NoticeExample 2 {
        Wait-Island {
            (Get-PopupLabel PopupTitle) -match '演示 · 项目讨论' -and
            (Get-PopupLabel PopupText) -match '玻璃会议室'
        } 'preview title and body' 8
        Start-Sleep -Milliseconds 300
        Move-IslandPointer PopupTitle
        Wait-Island {
            (Test-IslandVisible ActivityAction) -and (Get-PopupLabel ActivityText) -match '演示 · 项目讨论.*玻璃会议室' -and
            !(Test-PopupVisible)
        } 'click opens notification details'
    }

    Set-NoticeOption PopupAction '自动弹出 · 关'
    Test-NoticeExample 3 {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        do {
            if ((Test-PopupVisible) -or (Get-PopupLabel Summary) -match '演示 · 第一条|设计稿上传完成') {
                throw 'Unexpected popup or compact banner with automatic popups off'
            }
            Start-Sleep -Milliseconds 120
        } while ($watch.ElapsedMilliseconds -lt 6500)
        Assert-Island (Test-CompactIsland) 'automatic popup disabled, island stays compact'
        Open-NoticeSettings
        Wait-Island {
            $summary = (Get-PopupLabel ActivityName) + ' ' + (Get-PopupLabel ActivityText)
            $summary -match '演示 · 第一条' -and $summary -match '设计稿上传完成' -and !(Test-PopupVisible)
        } 'notifications page receives the third example without a popup'
    }
} finally {
    Open-NoticeSettings
    try {
        if ($initialPreview) { Set-NoticeOption PreviewAction $initialPreview }
    } finally {
        try {
            if ($initialPopup) { Set-NoticeOption PopupAction $initialPopup }
        } finally {
            if ($initialListener -eq '开启 Windows 通知' -and (Get-PopupLabel ActivityAction) -eq '关闭通知') {
                Move-IslandPointer ActivityAction
            }
            Assert-Island ((Get-PopupLabel ActivityAction) -eq $initialListener) 'original listener state restored'
            Set-IslandView '--home'
        }
    }
}
