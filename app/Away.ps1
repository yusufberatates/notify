# Away detection, the idle check-in, and "I wasn't studying" / "I was studying".
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- away detection ----------
# Away = screen locked (Win+L) or the PC asleep. Not touching the keyboard is NOT away by default,
# because working on paper is still studying (the idle check-in asks about long stretches instead).
function Get-IdleSeconds {
    if ($null -ne $script:fakeIdle) { return [double]$script:fakeIdle }
    return [NativeHelpers]::IdleSeconds()
}

function Test-Away {
    if ($null -ne $script:fakeAway) { return [bool]$script:fakeAway }
    if ([SessionWatcher]::IsLocked) { return $true }
    $lockState = [NativeHelpers]::SessionLockState()   # 1 locked, 0 unlocked, -1 unknown
    if ($lockState -eq 1) { return $true }
    if ($lockState -lt 0 -and (Get-Process -Name LogonUI -ErrorAction Ignore)) { return $true }
    $idleMin = [double](Get-Opt $script:cfg 'idleCountsAsAwayMinutes' 0)
    if ($idleMin -gt 0 -and (Get-IdleSeconds) -ge 60 * $idleMin) { return $true }
    return $false
}

function Test-ActiveHours([datetime]$now) {
    $ah = $script:cfg.activeHours
    if (-not $ah -or -not $ah.enabled) { return $true }
    $t = $now.TimeOfDay
    $s = $script:activeStart; $e = $script:activeEnd
    if ($null -eq $s -or $null -eq $e) { return $true }
    if ($s -le $e) { return ($t -ge $s -and $t -lt $e) }
    return ($t -ge $s -or $t -lt $e)
}

# ---------- idle check-in ----------
# A stretch of 30+ minutes without keyboard or mouse (and without Win+L or sleep) is asked about
# when you are back: paper work stays focus time, while time away from the desk can be taken out.
function Add-IdleTally([string]$what, [string]$day, [double]$n) {
    $k = "$what|$day"
    $script:idleTally[$k] = [double]$script:idleTally[$k] + $n
}

function Update-IdleStretch([datetime]$now) {
    $limit = [double](Get-Opt $script:cfg 'idleCheckInMinutes' 30)
    if ($limit -le 0) { $script:idleFrom = $null; return }
    if (Test-PracticeOn) { $script:idleFrom = $null; return }   # exam practice: working on paper is expected
    $idle = Get-IdleSeconds
    if ($idle -ge 120) {
        if (-not $script:idleFrom) {
            $script:idleFrom = $now.AddSeconds(-$idle)
            # time in an exam practice is not asked about
            if ($script:practiceEndedAt -and $script:idleFrom -lt $script:practiceEndedAt) { $script:idleFrom = $script:practiceEndedAt; $idle = ($now - $script:idleFrom).TotalSeconds }
            $script:idleTally = @{}
            $script:idleSnap = [pscustomobject]@{
                Cycle = $script:cycle; Phase = $script:phase; PhaseStart = $script:phaseStart; BlockCounted = [bool]$script:blockCounted
                BlockLost = [double]$script:blockLostMin
            }
            # the minutes since your last input were already counted as focus
            if ($script:mode -eq 'study' -and $script:phase -eq 'focus' -and -not $script:pausedUntil -and -not $script:inactive) {
                Add-IdleTally 'Focus' $script:today.Date ($idle / 60.0)
            }
        }
        return
    }
    if ($script:idleFrom) {
        $from = $script:idleFrom
        $to = $now.AddSeconds(-$idle)
        $tally = $script:idleTally
        $snap = $script:idleSnap
        $script:idleFrom = $null
        $focus = 0.0
        foreach ($k in @($tally.Keys)) { if ($k.StartsWith('Focus|')) { $focus += [double]$tally[$k] } }
        if (($to - $from).TotalMinutes -ge $limit -and $focus -ge 1) { Request-IdleCheckIn $from $to $tally $snap }
    }
}

function Request-IdleCheckIn([datetime]$from, [datetime]$to, $tally, $snap) {
    $script:idlePending = [pscustomobject]@{ From = $from; To = $to; Tally = $tally; Snap = $snap }
    $long = ($to - $from).TotalHours -ge [double](Get-Opt $script:cfg 'idleAwayAfterHours' 3)
    $span = "No keyboard or mouse from {0:HH:mm} to {1:HH:mm} ({2})." -f $from, $to, (Format-Duration ($to - $from).TotalMinutes)
    if ($long) {
        $body = $span + "`nIt will count as away unless you were studying."
        $buttons = @('idleyes|Yes, studying', 'idleno|No, I was away', '~idleno')
    } else {
        $body = $span + "`nIt stays as focus time unless you were away."
        $buttons = @('idleyes|Yes, studying', 'idleno|No, I was away', '~idleyes')
    }
    Send-Note 'Were you studying?' $body 'ask' 40 $buttons
}

# Rewrites the timeline between $from and $to as one kind (split at the start of each study day).
# Block marks listed in $DropBlocks (by time), or all inside the span with -DropBlocksInRange, are taken out.
# The file is written in time order.
function Set-TimelineRange([datetime]$from, [datetime]$to, [string]$kind, [string]$subject = '', [hashtable]$DropBlocks = $null, [switch]$DropBlocksInRange) {
    if ($to -le $from) { return }
    $header = 'Day;Start;End;Kind'
    $out = New-Object System.Collections.Generic.List[string]
    if (Test-Path $script:timelinePath) {
        foreach ($line in [System.IO.File]::ReadAllLines($script:timelinePath)) {
            if (-not $line) { continue }
            $f = $line.Split(';')
            if ($f[0] -eq 'Day') { $header = $line; continue }
            if ($f.Length -ge 4 -and $f[3] -eq 'block') {
                if ($DropBlocks -and $DropBlocks.ContainsKey($f[1])) { continue }
                if ($DropBlocksInRange) {
                    $bt = [datetime]::MinValue
                    if ([datetime]::TryParseExact($f[1], 's', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$bt) -and $bt -ge $from -and $bt -le $to) { continue }
                }
                $out.Add($line); continue
            }
            $s = $null; $e = $null
            if ($f.Length -ge 4 -and $f[3] -ne 'water' -and $f[3] -ne 'unwater') {
                try { $s = [datetime]::ParseExact($f[1], 's', $script:inv); $e = [datetime]::ParseExact($f[2], 's', $script:inv) } catch { $s = $null }
            }
            if ($null -eq $s -or $e -le $from -or $s -ge $to) { $out.Add($line); continue }
            $rest = if ($f.Length -ge 5) { ';' + ($f[4..($f.Length - 1)] -join ';') } else { '' }
            if ($s -lt $from -and ($from - $s).TotalSeconds -ge 60) {
                $out.Add(("{0};{1};{2};{3}{4}" -f $f[0], $s.ToString('s', $script:inv), $from.ToString('s', $script:inv), $f[3], $rest))
            }
            if ($e -gt $to -and ($e - $to).TotalSeconds -ge 60) {
                $out.Add(("{0};{1};{2};{3}{4}" -f (Get-DayKey $to), $to.ToString('s', $script:inv), $e.ToString('s', $script:inv), $f[3], $rest))
            }
        }
    }
    $tail = if ($kind -eq 'focus' -and $subject) { ';' + (ConvertTo-CleanText $subject) } else { '' }
    $a = $from
    while ($a -lt $to) {
        $next = Get-NextDayStart $a
        $b = if ($next -lt $to) { $next } else { $to }
        if (($b - $a).TotalSeconds -ge 60) {
            $out.Add(("{0};{1};{2};{3}{4}" -f (Get-DayKey $a), $a.ToString('s', $script:inv), $b.ToString('s', $script:inv), $kind, $tail))
        }
        $a = $b
    }
    # in time order (by start; lines with the same start keep their order)
    $rows = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $out.Count; $i++) {
        $p = $out[$i].Split(';')
        $rows.Add([pscustomobject]@{ Key = $(if ($p.Length -ge 2) { $p[1] } else { '' }); Index = $i; Line = $out[$i] })
    }
    $sorted = @($rows | Sort-Object Key, Index | ForEach-Object { $_.Line })
    Write-TextAtomic $script:timelinePath ($header + "`r`n" + $(if ($sorted.Length -gt 0) { ($sorted -join "`r`n") + "`r`n" } else { '' }))
}

# "No, I was away": takes the focus time and blocks counted during the stretch out again,
# shows the stretch as away in the timeline, and starts a fresh block.
function Convert-IdleToAway {
    $p = $script:idlePending
    $script:idlePending = $null
    if (-not $p) { return }
    $now = Get-Now
    foreach ($k in @($p.Tally.Keys)) {
        $parts = $k.Split('|')
        $n = [double]$p.Tally[$k]
        $row = if ($parts[1] -eq $script:today.Date) { $script:today } else { $script:history[$parts[1]] }
        if (-not $row) { continue }
        if ($parts[0] -eq 'Focus') { $row.FocusMinutes = [Math]::Max(0.0, [double]$row.FocusMinutes - $n) }
        else { $row.FocusBlocks = [Math]::Max(0, [int]$row.FocusBlocks - [int]$n) }
    }
    Close-Segment $now
    try { Set-TimelineRange $p.From $p.To 'away' -DropBlocksInRange } catch { Write-Log "Could not rewrite the timeline: $_" }
    Import-TimelineData
    if ($script:mode -eq 'study' -and -not $script:pausedUntil -and -not $script:inactive -and $p.Snap) {
        $script:cycle = $p.Snap.Cycle
        $script:phase = $p.Snap.Phase
        $script:phaseStart = $p.Snap.PhaseStart
        $script:blockCounted = $p.Snap.BlockCounted
        $script:blockLostMin = [double]$p.Snap.BlockLost
        Complete-Block $p.From
        if (($p.To - $p.From).TotalMinutes -ge [double]$script:preset.longBreakMinutes) { $script:cycle = 0 }
        Start-Focus $true
    } else {
        Set-Segment (Get-PhaseKind) $now
    }
    Save-Stats
    Push-Ui
}

# ---------- "I wasn't studying": remove a span of today ----------
# Today's segments, including the one that is running now.
function Get-SegmentsToday {
    $list = @($script:todaySegments | ForEach-Object { $_ })
    if ($script:segKind -and $script:segStart) {
        $list += [pscustomobject]@{ Start = $script:segStart; End = (Get-Now); Kind = $script:segKind; Subject = $script:segSubject }
    }
    return $list
}

# Minutes of focus between $a and $b in a list of segments.
function Get-FocusMinutesIn($segs, [datetime]$a, [datetime]$b) {
    $m = 0.0
    if ($b -le $a) { return $m }
    foreach ($sg in $segs) {
        if ($sg.Kind -ne 'focus') { continue }
        $s = if ($sg.Start -gt $a) { $sg.Start } else { $a }
        $e = if ($sg.End -lt $b) { $sg.End } else { $b }
        if ($e -gt $s) { $m += ($e - $s).TotalMinutes }
    }
    return $m
}

# When each of today's counted blocks counted: the block marks in the timeline. Before the marks
# existed (older versions of the app), a break that came after half a block or more of focus is used.
function Get-BlockMarks($segs) {
    $real = @($script:todayBlockTimes | Sort-Object)
    $firstReal = if ($real.Length -gt 0) { $real[0] } else { [datetime]::MaxValue }
    $half = 0.5 * [double]$script:preset.focusMinutes
    $sorted = @($segs | Sort-Object Start)
    $guess = New-Object System.Collections.Generic.List[datetime]
    for ($i = 0; $i -lt $sorted.Length; $i++) {
        $sg = $sorted[$i]
        if ($sg.Kind -ne 'break' -or $sg.Start -ge $firstReal) { continue }
        $run = 0.0; $t = $sg.Start   # focus right before this break
        for ($j = $i - 1; $j -ge 0; $j--) {
            $q = $sorted[$j]
            if ($q.Kind -ne 'focus' -or ($t - $q.End).TotalSeconds -gt 90) { break }
            $run += ($q.End - $q.Start).TotalMinutes
            $t = $q.Start
        }
        if ($run -ge $half) { $guess.Add($sg.Start) }
    }
    while ($guess.Count -gt 0 -and $real.Length + $guess.Count -gt [int]$script:today.FocusBlocks) { $guess.RemoveAt(0) }
    $marks = @()
    foreach ($t in $real) { $marks += [pscustomobject]@{ At = $t; Real = $true } }
    foreach ($t in $guess) { $marks += [pscustomobject]@{ At = $t; Real = $false } }
    return @($marks | Sort-Object At)
}

# The counted blocks that taking out $from-$to leaves with less than half a block of focus
# (a block is the focus before its mark, back to the previous block). Same rule as when a block counts.
function Get-RemovedBlocks($segs, [datetime]$from, [datetime]$to) {
    $len = [double]$script:preset.focusMinutes
    $prev = (Get-StudyDate (Get-Now)) + $script:dayStart
    $out = @()
    foreach ($mk in @(Get-BlockMarks $segs)) {
        $w0 = $mk.At.AddMinutes(-$len)
        if ($w0 -lt $prev) { $w0 = $prev }
        $a = if ($from -gt $w0) { $from } else { $w0 }
        $b = if ($to -lt $mk.At) { $to } else { $mk.At }
        $cut = Get-FocusMinutesIn $segs $a $b
        if ($cut -gt 0.01 -and ((Get-FocusMinutesIn $segs $w0 $mk.At) - $cut) -lt 0.5 * $len) { $out += $mk }
        $prev = $mk.At
    }
    return $out
}

# "start|end" (yyyy-MM-ddTHH:mm:ss), kept inside today and before now; $null if under a minute.
function ConvertFrom-RangeSpec([string]$spec) {
    $p = ([string]$spec).Split('|')
    if ($p.Length -ne 2) { return $null }
    try {
        $from = [datetime]::ParseExact($p[0], 's', $script:inv)
        $to = [datetime]::ParseExact($p[1], 's', $script:inv)
    } catch { return $null }
    if ($to -lt $from) { $x = $from; $from = $to; $to = $x }
    $now = Get-Now
    $dayStart = (Get-StudyDate $now) + $script:dayStart
    if ($from -lt $dayStart) { $from = $dayStart }
    if ($to -gt $now) { $to = $now }
    if (($to - $from).TotalMinutes -lt 1) { return $null }
    return [pscustomobject]@{ From = $from; To = $to; ToNow = (($now - $to).TotalMinutes -lt 1) }
}

function New-UndoRecord([string]$before, [double]$focus, [int]$blocks, [string]$label) {
    return [pscustomobject]@{
        Day = $script:today.Date; Timeline = $before; Focus = $focus; Blocks = $blocks; Label = $label
        AfterCount = @([System.IO.File]::ReadAllLines($script:timelinePath)).Length
        Cycle = $script:cycle; Phase = $script:phase; PhaseStart = $script:phaseStart; PhaseEnd = $script:phaseEnd
        BlockCounted = [bool]$script:blockCounted; BlockLost = [double]$script:blockLostMin; Restarted = $false
    }
}

# $spec is "start|end". The span becomes "away" in the timeline. Its focus minutes come out of today's
# stats, and so do the blocks it leaves with less than half a block of focus. A popup offers Undo.
function Remove-StudyTime([string]$spec) {
    $r = ConvertFrom-RangeSpec $spec
    if (-not $r) { return }
    $from = $r.From; $to = $r.To; $now = Get-Now
    $segs = @(Get-SegmentsToday)
    $focus = [Math]::Min((Get-FocusMinutesIn $segs $from $to), [double]$script:today.FocusMinutes)
    $gone = @(Get-RemovedBlocks $segs $from $to)
    $blocks = [Math]::Min($gone.Length, [int]$script:today.FocusBlocks)
    $drop = @{}
    foreach ($g in $gone) { if ($g.Real) { $drop[$g.At.ToString('s', $script:inv)] = $true } }
    # the block that keeps running loses the minutes taken out of it (it counts only if half is real)
    $lost = 0.0
    if (-not $r.ToNow -and $script:mode -eq 'study' -and $script:phase -eq 'focus' -and $script:phaseStart -and -not $script:blockCounted -and -not $script:pausedUntil) {
        $a = if ($from -gt $script:phaseStart) { $from } else { $script:phaseStart }
        $lost = Get-FocusMinutesIn $segs $a $to
    }

    Close-Segment $now
    $before = if (Test-Path $script:timelinePath) { [System.IO.File]::ReadAllText($script:timelinePath) } else { '' }
    try { Set-TimelineRange $from $to 'away' -DropBlocks $drop } catch { Write-Log "Could not rewrite the timeline: $_"; Set-Segment (Get-PhaseKind) $now; return }
    $what = if ($focus -ge 1) { "Removed {0} of focus" -f (Format-Duration $focus) } else { 'Marked as not studying' }
    if ($blocks -gt 0) { $what += " and " + (Format-Blocks $blocks) }
    $script:lastRemoval = New-UndoRecord $before $focus $blocks ($what.Substring(0, 1).ToLowerInvariant() + $what.Substring(1))
    $script:today.FocusMinutes = [Math]::Max(0.0, [double]$script:today.FocusMinutes - $focus)
    $script:today.FocusBlocks = [Math]::Max(0, [int]$script:today.FocusBlocks - $blocks)
    $script:blockLostMin = [double]$script:blockLostMin + $lost
    if ($script:idleFrom -and $script:idleFrom -lt $to) { $script:idleFrom = $null }   # already handled
    # a "Were you studying?" question about this time is answered by this
    if ($script:idlePending -and $script:idlePending.From -lt $to -and $script:idlePending.To -gt $from) { $script:idlePending = $null }
    Import-TimelineData

    $extra = ''
    if ($r.ToNow -and $script:mode -eq 'study' -and $script:phase -eq 'focus' -and -not $script:pausedUntil -and -not $script:inactive -and -not $script:awaySince) {
        # the block that was running is not real: start a fresh one now
        if (($to - $from).TotalMinutes -ge [double]$script:preset.longBreakMinutes) { $script:cycle = 0 }
        $script:blockCounted = $false
        Start-Focus $false
        $script:lastRemoval.Restarted = $true
        $extra = "`nA new focus block starts now."
    } else {
        Set-Segment (Get-PhaseKind) $now
    }
    Save-Stats
    Update-Menus
    Push-Ui
    Send-Note $what ("{0:HH:mm} - {1:HH:mm} now shows as away.{2}" -f $from, $to, $extra) 'info' 20 @('undoremove|Undo')
}

# "I was studying": the span counts as focus (reading away from the laptop, a break you worked through).
# Only the minutes that were not focus yet are added. No blocks are added. A popup offers Undo.
# "start|end" counts for the current subject; Plus can add "|course".
function Add-StudyTime([string]$spec) {
    $course = $script:subject
    $parts = ([string]$spec).Split('|')
    if ($parts.Length -ge 3) {
        $course = $parts[2]
        if ($course -and (Get-Subjects) -cnotcontains $course) { return }
        $spec = $parts[0] + '|' + $parts[1]
    }
    $r = ConvertFrom-RangeSpec $spec
    if (-not $r) { return }
    $from = $r.From; $to = $r.To; $now = Get-Now
    $added = ($to - $from).TotalMinutes - (Get-FocusMinutesIn @(Get-SegmentsToday) $from $to)
    if ($added -lt 1) { return }
    Close-Segment $now
    $before = if (Test-Path $script:timelinePath) { [System.IO.File]::ReadAllText($script:timelinePath) } else { '' }
    try { Set-TimelineRange $from $to 'focus' $course } catch { Write-Log "Could not rewrite the timeline: $_"; Set-Segment (Get-PhaseKind) $now; return }
    $what = "Added {0} of focus" -f (Format-Duration $added)
    $script:lastRemoval = New-UndoRecord $before (-$added) 0 ('added {0} of focus' -f (Format-Duration $added))
    $script:today.FocusMinutes = [double]$script:today.FocusMinutes + $added
    if ($script:idlePending -and $script:idlePending.From -lt $to -and $script:idlePending.To -gt $from) { $script:idlePending = $null }
    Import-TimelineData
    Set-Segment (Get-PhaseKind) $now
    Save-Stats
    Update-Menus
    Push-Ui
    $subj = if ($course) { " ($course)" } else { '' }
    Send-Note $what ("{0:HH:mm} - {1:HH:mm} now counts as study time{2}." -f $from, $to, $subj) 'info' 20 @('undoremove|Undo')
}

function Undo-StudyRemoval {
    $u = $script:lastRemoval
    $script:lastRemoval = $null
    if (-not $u -or $u.Day -ne $script:today.Date) { Update-Menus; return }
    $now = Get-Now
    Close-Segment $now
    # put the old timeline back, plus anything written since
    $lines = @([System.IO.File]::ReadAllLines($script:timelinePath))
    $since = if ($lines.Length -gt $u.AfterCount) { ($lines[$u.AfterCount..($lines.Length - 1)] -join "`r`n") + "`r`n" } else { '' }
    $old = $u.Timeline
    if ($old -and -not $old.EndsWith("`n")) { $old += "`r`n" }
    Write-TextAtomic $script:timelinePath ($old + $since)
    $script:today.FocusMinutes = [Math]::Max(0.0, [double]$script:today.FocusMinutes + $u.Focus)
    $script:today.FocusBlocks = [int]$script:today.FocusBlocks + $u.Blocks
    $script:blockLostMin = [double]$u.BlockLost
    if ($u.Restarted) {
        $script:cycle = $u.Cycle; $script:phase = $u.Phase; $script:phaseStart = $u.PhaseStart
        $script:phaseEnd = $u.PhaseEnd; $script:blockCounted = $u.BlockCounted
    }
    # moving time up to now also switched the course (Plus)
    if ($u.PSObject.Properties.Name -contains 'Subject' -and $u.Subject -cne $script:subject -and (-not $u.Subject -or (Get-Subjects) -ccontains $u.Subject)) {
        Save-Setting 'subject' (ConvertTo-JsonString $u.Subject) $script:cfg 'subject' $u.Subject
        $script:subject = $u.Subject
    }
    Set-Segment (Get-PhaseKind) $now
    Import-TimelineData
    Save-Stats
    Update-Menus
    Push-Ui
}
