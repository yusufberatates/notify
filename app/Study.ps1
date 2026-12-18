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
    # Plus: flow (no fixed end) or exam practice, when asked for or when the cycle is flow
    $script:blockMode = ''
    if ($script:plus) {
        if ($script:nextBlockMode) { $script:blockMode = $script:nextBlockMode }
        elseif ([bool](Get-Opt $script:preset 'flow' $false)) { $script:blockMode = 'flow' }
    }
    $script:nextBlockMode = ''
    if ($script:blockMode -ne 'practice' -and $script:blockMode -ne 'review') { $script:practiceMin = 0 }
    $script:phase = 'focus'
    $script:phaseStart = $now
    $script:phaseEnd = $now.AddMinutes((Get-FocusLength))
    $script:nudgesDone = @{}
    $script:snoozesUsed = 0
    $script:blockCounted = $false
    $script:blockLostMin = 0.0
    Set-Segment 'focus' $now -Split
    if ($script:plus) { Open-BlockRecord }
    if (-not $announce) { return }
    if ($script:blockMode -eq 'practice') {
        $title = "Exam practice - {0}" -f (Format-Duration $script:practiceMin)
        if ($script:subject) { $title += " - " + $script:subject }
        $body = "No popups until {0:HH:mm}. Work like in the exam: timed, closed book, phone away.`nAfterwards: a break, and Log it to note the questions you did." -f $script:phaseEnd
        Send-Note $title $body 'focus' 20
        return
    }
    if ($script:blockMode -eq 'review') {
        $title = "Review - {0} min" -f $script:practiceMin
        if ($script:subject) { $title += " - " + $script:subject }
        Send-Note $title "Go over the lecture notes: the main ideas in your own words, and what is still unclear." 'focus' 20
        return
    }
    if ($script:blockMode -eq 'flow') { $title = 'Flow block - no fixed end' }
    else { $title = "Focus block{0} - {1} min" -f (Get-BlockPosition), $script:preset.focusMinutes }
    if ($script:subject) { $title += " - " + $script:subject }
    $body = [string]$script:study.focusMessage
    if ($script:blockMode -eq 'flow') { $body = "Stop with Take break now: the break is about 1/5 of your focus time.`n" + $body }
    $note = Get-NoteForToday
    if ($note) { $body = "Start with: $note`n" + $body }
    if (-not $script:plus) { Send-Note $title $body 'focus' 15; return }
    # Plus: a button per course, so the block counts for the right one, and one to set a goal
    $pick = Get-CoursePick
    $buttons = if ($pick) { [string[]]$pick.Buttons } else { @() }
    $buttons += 'goal|Set a goal'
    if ($pick) { Send-Note $title ($pick.Text + "`n" + $body) 'focus' 40 ([string[]]$buttons) }
    else { Send-Note $title $body 'focus' 20 ([string[]]$buttons) }
}

function Start-Break([bool]$natural) {
    $now = Get-Now
    # a block that ran to its end counts, unless "I wasn't studying" took more than half of it out
    $worked = Get-BlockWorked $now
    if (-not $script:blockCounted -and (($natural -and $script:blockLostMin -le 0) -or $worked -ge (Get-BlockCountMin))) { Add-Block }
    $mode = $script:blockMode
    $blockKey = if ($script:phaseStart) { Get-BlockKey $script:phaseStart } else { '' }
    if ($script:plus) { Close-BlockRecord $now }

    $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
    $isLong = ($mode -eq '' -and $every -gt 0 -and ($script:cycle % $every) -eq 0 -and $script:blockCounted)
    # flow: about 1/5 of the focus time; exam practice: about 1/6 of its length
    if ($mode -eq 'flow' -or $mode -eq 'review') { $len = [double][Math]::Max(5, [Math]::Min(30, [Math]::Round($worked / 5))) }
    elseif ($mode -eq 'practice') { $len = [double][Math]::Max(10, [Math]::Min(30, [Math]::Round($script:practiceMin / 6))); $script:practiceEndedAt = $now }
    elseif ($isLong) { $len = [double]$script:preset.longBreakMinutes }
    else { $len = [double]$script:preset.breakMinutes }
    $script:phase = 'break'
    $script:isLongBreak = $isLong
    $script:breakStart = $now
    $script:phaseEnd = $now.AddMinutes($len)
    Set-Segment 'break' $now

    $buttons = @()
    # Plus: rate the block, say whether its goal is done, log what you did
    $review = if ($script:plus -and $blockKey) { Get-BlockReview $blockKey } else { $null }
    if ($review) { $buttons += $review.Buttons }
    if ($natural -and $mode -eq '' -and $script:snoozesUsed -lt [int](Get-Opt $script:study 'maxSnoozes' 2)) {
        $buttons += ('snooze|Finish my thought (+{0} min)' -f (Get-Opt $script:study 'snoozeMinutes' 5))
    }
    $buttons += 'startbreak|Start break'
    $buttons += 'water|Drank a glass'
    $water = "Water today: {0} of {1} glasses." -f $script:today.WaterGlasses, (Get-WaterGoal)
    $tail = if ($review) { "`n" + $review.Text } else { '' }
    if ($mode -eq 'practice') {
        $what = if ($script:subject) { "$($script:subject) practice" } else { 'Practice' }
        $body = "{0} is over. Take a {1}-min break away from the desk.{2}" -f $what, $len, $tail
        Send-Note ("Exam practice done - {0}" -f (Format-Duration $worked)) $body 'break' 90 $buttons
    } elseif ($isLong) {
        $body = $script:study.longBreakMessage + "`n" + ("Today so far: {0} of focus. {1}" -f (Format-Duration $script:today.FocusMinutes), $water) + $tail
        Send-Note ("Long break - {0} min" -f $len) $body 'break' 90 $buttons
    } else {
        $lead = if ($mode -eq 'flow') { "{0} of flow, so the break is {1} min.`n" -f (Format-Duration $worked), $len } else { '' }
        Send-Note ("Break - {0} min" -f $len) ($lead + $script:study.breakMessage + "`n" + $water + $tail) 'break' 60 $buttons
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
    if ($script:phase -eq 'focus' -and $script:blockMode -eq 'flow') { return }   # flow has no end to move
    $script:phaseEnd = $script:phaseEnd.AddMinutes([double](Get-Opt $script:study 'snoozeMinutes' 5))
}

function Invoke-StudyTick([datetime]$now) {
    if ($script:phase -eq 'focus') {
        $elapsed = ($now - $script:phaseStart).TotalMinutes
        foreach ($m in @(Get-NudgeMinutes)) {
            if ($null -eq $m) { continue }
            $key = [string]$m
            if ($elapsed -ge [double]$m -and $now -lt $script:phaseEnd -and -not $script:nudgesDone.ContainsKey($key)) {
                $script:nudgesDone[$key] = $true
                if ($script:blockMode -eq 'flow') {
                    Send-Note ("{0} - {1} of flow" -f $script:study.nudgeTitle, (Format-Duration $elapsed)) $script:study.nudgeMessage 'nudge' 25 @('breaknow|Take my break now')
                } else { Send-Note $script:study.nudgeTitle $script:study.nudgeMessage 'nudge' 25 }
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
