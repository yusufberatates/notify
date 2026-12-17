# Focus/break cycle and interval mode.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- study mode: focus / break cycle ----------
function Get-BlockPosition {
    $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
    if ($every -le 0) { return '' }
    return (" {0} of {1}" -f ((($script:cycle - 1) % $every) + 1), $every)
}

function Start-Focus([bool]$announce) {
    $now = Get-Now
    # Plus: the block takes the course's own cycle (another cycle starts a new set)
    if ($script:plus -and (Use-CoursePreset)) { $script:cycle = 0 }
    # The set moves on only after a block that counted (finished, or half done before an early end).
    if ($script:cycle -le 0 -or $script:blockCounted) { $script:cycle++ }
    $script:phase = 'focus'
    $script:phaseStart = $now
    $script:phaseEnd = $now.AddMinutes([double]$script:preset.focusMinutes)
    $script:nudgesDone = @{}
    $script:snoozesUsed = 0
    $script:blockCounted = $false
    $script:blockLostMin = 0.0
    Set-Segment 'focus' $now -Split
    if ($announce) {
        $title = "Focus block{0} - {1} min" -f (Get-BlockPosition), $script:preset.focusMinutes
        if ($script:subject) { $title += " - " + $script:subject }
        $body = [string]$script:study.focusMessage
        $note = Get-NoteForToday
        if ($note) { $body = "Start with: $note`n" + $body }
        # Plus: a button per course, so the block counts for the right one
        $pick = if ($script:plus) { Get-CoursePick } else { $null }
        if ($pick) { Send-Note $title ($pick.Text + "`n" + $body) 'focus' 40 ([string[]]$pick.Buttons) }
        else { Send-Note $title $body 'focus' 15 }
    }
}

function Start-Break([bool]$natural) {
    $now = Get-Now
    # a block that ran to its end counts, unless "I wasn't studying" took more than half of it out
    $worked = Get-BlockWorked $now
    if (-not $script:blockCounted -and (($natural -and $script:blockLostMin -le 0) -or $worked -ge 0.5 * [double]$script:preset.focusMinutes)) { Add-Block }

    $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
    $isLong = ($every -gt 0 -and ($script:cycle % $every) -eq 0 -and $script:blockCounted)
    $len = if ($isLong) { [double]$script:preset.longBreakMinutes } else { [double]$script:preset.breakMinutes }
    $script:phase = 'break'
    $script:isLongBreak = $isLong
    $script:breakStart = $now
    $script:phaseEnd = $now.AddMinutes($len)
    Set-Segment 'break' $now

    $buttons = @()
    if ($natural -and $script:snoozesUsed -lt [int](Get-Opt $script:study 'maxSnoozes' 2)) {
        $buttons += ('snooze|Finish my thought (+{0} min)' -f (Get-Opt $script:study 'snoozeMinutes' 5))
    }
    $buttons += 'startbreak|Start break'
    $buttons += 'water|Drank a glass'
    $water = "Water today: {0} of {1} glasses." -f $script:today.WaterGlasses, (Get-WaterGoal)
    if ($isLong) {
        $body = $script:study.longBreakMessage + "`n" + ("Today so far: {0} of focus. {1}" -f (Format-Duration $script:today.FocusMinutes), $water)
        Send-Note ("Long break - {0} min" -f $len) $body 'break' 90 $buttons
    } else {
        Send-Note ("Break - {0} min" -f $len) ($script:study.breakMessage + "`n" + $water) 'break' 60 $buttons
    }
}

# "Start break" clicked a minute or more after the break began: you were still working,
# so the break starts now (full length) and the minutes in between count as focus.
function Restart-BreakIfLate {
    if ($script:mode -ne 'study' -or $script:phase -ne 'break' -or -not $script:breakStart -or $script:pausedUntil) { return }
    $now = Get-Now
    $late = ($now - $script:breakStart).TotalMinutes
    if ($late -lt 1 -or $now -ge $script:phaseEnd -or $script:segKind -ne 'break') { return }
    $len = $script:phaseEnd - $script:breakStart
    $script:segKind = 'focus'
    $script:segSubject = $script:subject
    Set-Segment 'break' $now
    $script:today.FocusMinutes = [double]$script:today.FocusMinutes + $late
    $script:statsDirty = $true
    $script:breakStart = $now
    $script:phaseEnd = $now + $len
    Push-Ui
}

function Invoke-Snooze {
    if ($script:phase -ne 'break') { return }
    $script:snoozesUsed++
    $script:phase = 'focus'
    $script:phaseEnd = (Get-Now).AddMinutes([double](Get-Opt $script:study 'snoozeMinutes' 5))
    Set-Segment 'focus' (Get-Now)
    Push-Ui
}

# "+5 min" in the dashboard or floating timer: makes the current block or break 5 minutes longer.
function Invoke-Extend {
    if ($script:mode -ne 'study' -or $script:pausedUntil -or $script:awaySince -or $script:inactive) { return }
    $script:phaseEnd = $script:phaseEnd.AddMinutes([double](Get-Opt $script:study 'snoozeMinutes' 5))
}

function Invoke-StudyTick([datetime]$now) {
    if ($script:phase -eq 'focus') {
        $elapsed = ($now - $script:phaseStart).TotalMinutes
        foreach ($m in @($script:preset.nudgeAtMinutes)) {
            if ($null -eq $m) { continue }
            $key = [string]$m
            if ($elapsed -ge [double]$m -and $now -lt $script:phaseEnd -and -not $script:nudgesDone.ContainsKey($key)) {
                $script:nudgesDone[$key] = $true
                Send-Note $script:study.nudgeTitle $script:study.nudgeMessage 'nudge' 25
            }
        }
        if ($now -ge $script:phaseEnd) { Start-Break $true }
    } elseif ($now -ge $script:phaseEnd) {
        Start-Focus $true
    }
}

# Back after 5+ minutes locked or asleep: that time counted as a break.
function Invoke-Return([double]$awayMin, $leftAt) {
    $now = Get-Now
    if ($script:mode -ne 'study') {
        foreach ($r in $script:reminders) { if ($r.resetOnIdle) { $script:due[$r.id] = $now.AddMinutes([double]$r.everyMinutes) } }
        return
    }
    if ($script:phase -eq 'break' -and $now -lt $script:phaseEnd) { return }   # break is still running
    if ($leftAt) { Complete-Block $leftAt }
    if ($awayMin -ge [double]$script:preset.longBreakMinutes) { $script:cycle = 0 }
    Start-Focus $true
}

function Restart-Schedule([bool]$announce) {
    if ($script:mode -eq 'study') { $script:cycle = 0; Start-Focus $announce; Reset-WaterReminder (Get-Now) }
    else { Reset-IntervalTimers; Set-Segment 'focus' (Get-Now) }
}

# ---------- interval mode (independent timers) ----------
function Reset-IntervalTimers {
    $now = Get-Now
    $script:due = @{}
    foreach ($r in $script:reminders) { $script:due[$r.id] = $now.AddMinutes([double]$r.everyMinutes) }
}

function Invoke-IntervalTick([datetime]$now) {
    $dueNow = @($script:reminders | Where-Object { $now -ge $script:due[$_.id] })
    if ($dueNow.Count -eq 0) { return }
    if ($dueNow.Count -eq 1) { $title = $dueNow[0].title; $body = $dueNow[0].message }
    else {
        $title = ($dueNow | ForEach-Object { $_.title }) -join '  +  '
        $body  = ($dueNow | ForEach-Object { '- ' + $_.message }) -join "`n"
    }
    $buttons = @()
    if (@($dueNow | Where-Object { $_.id -eq 'water' }).Count -gt 0) { $buttons = @('ok|OK', 'water|Drank a glass') }
    Send-Note $title $body 'break' 0 $buttons
    foreach ($r in $dueNow) { $script:due[$r.id] = $now.AddMinutes([double]$r.everyMinutes) }
}
