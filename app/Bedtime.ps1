# Bedtime wind-down and popup buttons.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- bedtime wind-down ----------
function Test-BedtimeOn { $b = $script:cfg.bedtime; return [bool]($b -and (Get-Opt $b 'windDownEnabled' $false)) }

function Test-NightWindow([datetime]$now) {
    $wd = $script:windDown
    if ($null -eq $wd) { return $false }
    $t = $now.TimeOfDay
    if ($wd -ge $script:dayStart) { return ($t -ge $wd -or $t -lt $script:dayStart) }
    return ($t -ge $wd -and $t -lt $script:dayStart)
}

# Water reminders stop at the wind-down time, so you aren't told to drink right before bed.
function Test-WaterQuiet([datetime]$at) {
    return ((Test-BedtimeOn) -and [bool](Get-Opt $script:cfg.water 'stopAtWindDown' $true) -and (Test-NightWindow $at))
}

function Get-TodaySummary {
    return ("Today: {0} of focus, {1}, water {2}." -f (Format-Duration $script:today.FocusMinutes), (Format-Blocks $script:today.FocusBlocks), (Get-WaterText))
}

# A bedtime popup still on screen in the morning (popups wait for you) is closed when the night is over.
function Clear-NightPopup {
    if ($script:dryRun) { return }
    try { [QuietPopup]::DismissKind('night') } catch {}
}

function Invoke-BedtimeTick([datetime]$now) {
    $b = $script:cfg.bedtime
    if (-not (Test-NightWindow $now)) { Clear-NightPopup; return }
    if (-not (Test-BedtimeOn)) { return }
    if (Test-PracticeOn) { return }    # exam practice: after it ends
    if ($script:bedSilenced) { return }
    if ($script:bedNext -and $now -lt $script:bedNext) { return }
    $repeat = [double](Get-Opt $b 'repeatMinutes' 0)
    $title = if (-not $script:bedNext) { [string]$b.title } else { "Still studying? It's {0:HH:mm}" -f $now }
    $buttons = @('stopnow|Stopping now')
    if ($repeat -gt 0) { $buttons += ('bedsnooze|Remind me in {0} min' -f $repeat); $buttons += 'notonight|Not tonight' }
    $buttons += 'note|Write tomorrow''s note'
    Send-Note $title ([string]$b.message + "`n" + (Get-TodaySummary)) 'night' 120 $buttons
    if ($repeat -gt 0) { $script:bedNext = $now.AddMinutes($repeat) } else { $script:bedSilenced = $true }
}

function Stop-ForTonight {
    $script:bedSilenced = $true
    $script:pauseStart = Get-Now
    $script:pausedUntil = Get-NextDayStart (Get-Now)
    Set-Segment 'paused' (Get-Now)
    Save-Stats
    Push-Ui
    Send-Note 'Good night' ("Reminders are paused until tomorrow.`n" + (Get-TodaySummary)) 'night' 10
}

# A bedtime button clicked after the night is over (a popup left on screen until morning) changes nothing,
# so "Stopping now" at 07:30 can't pause the whole day.
function Test-BedtimeClickValid {
    if (Test-NightWindow (Get-Now)) { return $true }
    Send-Note 'That was last night''s reminder' 'Nothing was paused. Your reminders go on as usual.' 'info' 8
    return $false
}

# Buttons on popups call this. Return text to relabel the button (popup stays), or '' to close it.
# Ids starting with ~ are the default answer, sent when a popup closes without a click.
function Invoke-PopupButton([string]$id) {
    try {
        if ($id.StartsWith('course:')) { Set-Subject $id.Substring(7); Update-Menus; Push-Ui; return '' }   # Plus: focus popup
        if ($id.StartsWith('rate:') -or $id.StartsWith('done:')) { return (Invoke-BlockButton $id) }       # Plus: break popup
        if ($id.StartsWith('log:')) { Show-Dashboard -Blocks -Key $id.Substring(4); return '' }
        if ($id.StartsWith('noclass:') -or $id.StartsWith('classrev') -or $id.StartsWith('~classrev')) { return (Invoke-ClassButton $id) }   # Plus: classes
        if ($id.StartsWith('dldone:')) { Set-DeadlineDone $id.Substring(7); Push-Ui; return ("{0} Done" -f $script:chk) }
        if ($id.StartsWith('revdone:')) { Set-ReviewDone $id.Substring(8); Push-Ui; return ("{0} Reviewed" -f $script:chk) }
        if ($id -eq 'opensemester') { Show-Dashboard -Semester; return '' }
        switch ($id) {
            'water'      { Add-Water 1; return ("{0} {1} today" -f $script:chk, (Get-WaterText)) }
            'snooze'     { Invoke-Snooze; return '' }
            'startbreak' { Restart-BreakIfLate; return '' }
            'stopnow'    { if (Test-BedtimeClickValid) { Stop-ForTonight }; return '' }
            'notonight'  { if (Test-BedtimeClickValid) { $script:bedSilenced = $true; Push-Ui }; return '' }
            'note'       { Show-Dashboard; [Dashboard]::FocusNote(); return '' }
            'goal'       { Show-Dashboard -Blocks -FocusGoal; return '' }
            'allowapp'   { Approve-DistractingApp; Push-Ui; return '' }
            'breaknow'   { Invoke-BreakNow; Update-Menus; return '' }
            'idleyes'    { $script:idlePending = $null; return '' }
            '~idleyes'   { $script:idlePending = $null; return '' }
            'idleno'     { Convert-IdleToAway; return '' }
            'undoremove' { Undo-StudyRemoval; return '' }
            '~idleno'    { Convert-IdleToAway; return '' }
        }
    } catch { Write-Log ("Popup button '{0}' failed: {1}" -f $id, $_) }
    return ''   # ok, bedsnooze (the next reminder is already scheduled)
}
