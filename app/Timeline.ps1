# The timeline (timeline.csv) and the running segment.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- timeline (timeline.csv: Day;Start;End;Kind[;Subject]) ----------
function ConvertTo-CleanText([string]$s) { return (([string]$s) -replace '[;\r\n\t]', ',').Trim() }

function Add-TimelineLine([string]$day, [datetime]$start, [datetime]$end, [string]$kind, [string]$subject = '') {
    try {
        if (-not (Test-Path $script:timelinePath)) { [System.IO.File]::WriteAllText($script:timelinePath, "Day;Start;End;Kind`r`n", $script:utf8) }
        $line = "{0};{1};{2};{3}" -f $day, $start.ToString('s', $script:inv), $end.ToString('s', $script:inv), $kind
        if ($subject) { $line += ';' + (ConvertTo-CleanText $subject) }
        [System.IO.File]::AppendAllText($script:timelinePath, $line + "`r`n", $script:utf8)
    } catch { Write-Log "Could not write timeline: $_" }
}

function Read-Timeline {
    Restore-OpenSegment
    Import-TimelineData
}

# A focus piece for the Courses page (all days, not only the last week).
function Add-StudySession([string]$day, [datetime]$s, [datetime]$e, [string]$subject) {
    if ($e -le $s) { return }
    $d = [datetime]::MinValue
    if (-not [datetime]::TryParseExact($day, 'yyyy-MM-dd', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$d)) { return }
    if ($null -eq $script:allSessions) { $script:allSessions = New-Object 'System.Collections.Generic.List[StudySession]' }
    $script:allSessions.Add([StudySession]::new($d, $s, $e, $subject))
}

# Per-day numbers for the dashboard: focus minutes per subject and the time you stopped (last focus or break).
function Add-SegmentStats([string]$day, [datetime]$s, [datetime]$e, [string]$kind, [string]$subject) {
    if ($kind -eq 'focus') {
        Add-StudySession $day $s $e $subject
        if (-not $script:recentSubjects.ContainsKey($day)) { $script:recentSubjects[$day] = @{} }
        $h = $script:recentSubjects[$day]
        $h[$subject] = [double]$h[$subject] + ($e - $s).TotalMinutes
    }
    if ($kind -eq 'focus' -or $kind -eq 'break') {
        if (-not $script:stopTimes.ContainsKey($day) -or $e -gt $script:stopTimes[$day]) { $script:stopTimes[$day] = $e }
    }
}

# Loads today's segments and water, subject minutes and stop times of the last 7 study days,
# and the focus pieces of all days (Courses page).
function Import-TimelineData {
    $script:todaySegments = New-Object System.Collections.Generic.List[object]
    $script:todayWater = New-Object System.Collections.Generic.List[datetime]
    $script:todayBlockTimes = New-Object System.Collections.Generic.List[datetime]
    $script:recentSubjects = @{}
    $script:stopTimes = @{}
    $script:allSessions = New-Object 'System.Collections.Generic.List[StudySession]'
    if (-not (Test-Path $script:timelinePath)) { return }
    $todayDate = [datetime]::ParseExact($script:today.Date, 'yyyy-MM-dd', $script:inv)
    $keys = @{}
    for ($i = 0; $i -le 7; $i++) { $keys[$todayDate.AddDays(-$i).ToString('yyyy-MM-dd', $script:inv)] = $true }
    try { $lines = [System.IO.File]::ReadAllLines($script:timelinePath) } catch { Write-Log "Could not read timeline: $_"; return }
    foreach ($line in $lines) {
        $f = $line.Split(';')
        if ($f.Length -lt 4) { continue }
        $recent = $keys.ContainsKey($f[0])
        if (-not $recent -and $f[3] -ne 'focus') { continue }
        try {
            $s = [datetime]::ParseExact($f[1], 's', $script:inv)
            $e = [datetime]::ParseExact($f[2], 's', $script:inv)
        } catch { continue }   # a damaged line is skipped, the rest of the day still loads
        $kind = $f[3]
        $subject = if ($f.Length -ge 5) { $f[4] } else { '' }
        if (-not $recent) { Add-StudySession $f[0] $s $e $subject; continue }
        if ($f[0] -eq $script:today.Date) {
            if ($kind -eq 'water') { $script:todayWater.Add($s) }
            elseif ($kind -eq 'unwater') { if ($script:todayWater.Count -gt 0) { $script:todayWater.RemoveAt($script:todayWater.Count - 1) } }
            elseif ($kind -eq 'block') { $script:todayBlockTimes.Add($s) }
            else { $script:todaySegments.Add([pscustomobject]@{ Start = $s; End = $e; Kind = $kind; Subject = $subject }) }
        }
        if ($kind -ne 'water' -and $kind -ne 'unwater' -and $kind -ne 'block') { Add-SegmentStats $f[0] $s $e $kind $subject }
    }
}

# The running segment is checkpointed (when it changes, otherwise once a minute),
# so a crash or a forced exit loses at most a minute.
function Save-OpenSegment([switch]$Force) {
    if (-not $script:segKind -or -not $script:segStart) { return }
    $now = Get-Now
    $key = "{0}|{1:s}|{2}" -f $script:segKind, $script:segStart, $script:segSubject
    if (-not $Force -and $key -eq $script:openSavedKey -and [Math]::Abs(($now - $script:openSavedAt).TotalSeconds) -lt 60) { return }
    try {
        $line = "{0};{1};{2};{3}" -f $script:segKind, $script:segStart.ToString('s', $script:inv), $now.ToString('s', $script:inv), (ConvertTo-CleanText $script:segSubject)
        [System.IO.File]::WriteAllText($script:openPath, $line, $script:utf8)
        $script:openSavedKey = $key
        $script:openSavedAt = $now
    } catch {}
}

function Restore-OpenSegment {
    $script:restoredOpenEnd = $null
    if (-not (Test-Path $script:openPath)) { return }
    try {
        $f = ([System.IO.File]::ReadAllText($script:openPath)).Trim().Split(';')
        if ($f.Length -ge 3) {
            $s = [datetime]::ParseExact($f[1], 's', $script:inv)
            $e = [datetime]::ParseExact($f[2], 's', $script:inv)
            $subject = if ($f.Length -ge 4 -and ($f[0] -eq 'focus' -or $f[0] -eq 'class')) { $f[3] } else { '' }
            if (($e - $s).TotalSeconds -ge 60) { Add-TimelineLine (Get-DayKey $s) $s $e $f[0] $subject }
            $script:restoredOpenEnd = $e
        }
        Remove-Item $script:openPath -ErrorAction SilentlyContinue
    } catch { Write-Log "Could not restore the last timeline segment: $_" }
}

function Stop-Timeline {
    Close-Segment (Get-Now)
    try { Remove-Item $script:openPath -ErrorAction SilentlyContinue } catch {}
}

function Close-Segment([datetime]$at) {
    if ($script:segKind -and $script:segStart -and ($at - $script:segStart).TotalSeconds -ge 60) {
        $day = Get-DayKey $script:segStart
        $subject = if ($script:segKind -eq 'focus' -or $script:segKind -eq 'class') { [string]$script:segSubject } else { '' }   # (a class: its course)
        Add-TimelineLine $day $script:segStart $at $script:segKind $subject
        if ($day -eq $script:today.Date) { $script:todaySegments.Add([pscustomobject]@{ Start = $script:segStart; End = $at; Kind = $script:segKind; Subject = $subject }) }
        Add-SegmentStats $day $script:segStart $at $script:segKind $subject
    }
    $script:segKind = $null
    $script:segStart = $null
    $script:segSubject = ''
}

# Starts a new timeline segment (focus, break, away, paused, off) unless that kind is already running.
function Set-Segment([string]$kind, $at = $null, [switch]$Split) {
    if (-not $at) { $at = Get-Now }
    if ($script:segKind -eq $kind -and -not $Split) { return }
    # A segment under a minute (a break snoozed right away, a short lock) leaves no mark:
    # the next segment takes over its start, so the timeline has no holes.
    $start = $at
    if ($script:segKind -and $script:segStart -and ($at - $script:segStart).TotalSeconds -lt 60) { $start = $script:segStart }
    Close-Segment $at
    $script:segKind = $kind
    $script:segStart = $start
    $script:segSubject = if ($kind -eq 'focus') { [string]$script:subject } elseif ($kind -eq 'class' -and $script:classOn) { [string]$script:classOn.Course } else { '' }
    Save-OpenSegment -Force
}

function Get-PhaseKind {
    if ($script:classOn -and $script:pausedUntil) { return 'class' }
    if ($script:pausedUntil) { return 'paused' }
    if ($script:inactive) { return 'off' }
    if ($script:mode -eq 'study' -and $script:phase -eq 'break') { return 'break' }
    return 'focus'
}

function Update-Day([datetime]$now) {
    $key = Get-DayKey $now
    if ($key -eq $script:today.Date) { return }
    $boundary = (Get-StudyDate $now) + $script:dayStart
    $kind = $script:segKind
    $subject = $script:segSubject
    if ($kind -and $script:segStart -and $script:segStart -lt $boundary) { Close-Segment $boundary }
    Save-Stats
    New-TodayRow $key
    $script:todaySegments = New-Object System.Collections.Generic.List[object]
    $script:todayWater = New-Object System.Collections.Generic.List[datetime]
    if ($kind -and -not $script:segKind) { $script:segKind = $kind; $script:segStart = $boundary; $script:segSubject = $subject }
    # forget per-day numbers older than a week
    $oldest = (Get-StudyDate $now).AddDays(-8).ToString('yyyy-MM-dd', $script:inv)
    foreach ($k in @($script:recentSubjects.Keys)) { if ($k -lt $oldest) { $script:recentSubjects.Remove($k) } }
    foreach ($k in @($script:stopTimes.Keys)) { if ($k -lt $oldest) { $script:stopTimes.Remove($k) } }
    $script:bedNext = $null
    $script:bedSilenced = $false
}

function Add-Water([int]$n) {
    if ($n -lt 0 -and [int]$script:today.WaterGlasses -le 0) { return }
    $now = Get-Now
    if ($n -gt 0) {
        for ($i = 0; $i -lt $n; $i++) { $script:todayWater.Add($now); Add-TimelineLine $script:today.Date $now $now 'water' }
        Reset-WaterReminder $now
    } else {
        for ($i = 0; $i -lt -$n; $i++) {
            if ($script:todayWater.Count -gt 0) { $script:todayWater.RemoveAt($script:todayWater.Count - 1) }
            Add-TimelineLine $script:today.Date $now $now 'unwater'
        }
    }
    $script:today.WaterGlasses = [Math]::Max(0, [int]$script:today.WaterGlasses + $n)
    Save-Stats
    Push-Ui
}

function Set-Water([int]$count) {
    $count = [Math]::Max(0, [Math]::Min(60, $count))
    $delta = $count - [int]$script:today.WaterGlasses
    if ($delta -ne 0) { Add-Water $delta }
}

# The timeline gets a "block" mark at the moment a block counts, so "I wasn't studying"
# can later take out exactly the blocks that counted (not every break).
function Add-Block($at = $null) {
    $t = if ($at) { [datetime]$at } else { Get-Now }
    $script:today.FocusBlocks = [int]$script:today.FocusBlocks + 1
    $script:blockCounted = $true
    if ($script:idleFrom) { Add-IdleTally 'Blocks' $script:today.Date 1 }
    $script:todayBlockTimes.Add($t)
    Add-TimelineLine $script:today.Date $t $t 'block'
    Save-Stats
}

# Minutes of the running block that were really worked (minus time taken out with "I wasn't studying").
function Get-BlockWorked([datetime]$until) {
    if (-not $script:phaseStart) { return 0.0 }
    return (($until - $script:phaseStart).TotalMinutes - [double]$script:blockLostMin)
}

# A block counts once half of it or more is done (used when it ends early: Win+L, a restart, a new cycle).
function Complete-Block([datetime]$workedUntil) {
    if ($script:plus -and $script:mode -eq 'study' -and $script:phase -eq 'focus' -and -not $script:pausedUntil -and -not $script:inactive) { Close-BlockRecord $workedUntil }
    if ($script:mode -ne 'study' -or $script:phase -ne 'focus' -or $script:blockCounted -or -not $script:phaseStart) { return }
    if ($script:pausedUntil -or $script:inactive) { return }   # nothing was running
    if ((Get-BlockWorked $workedUntil) -ge (Get-BlockCountMin)) { Add-Block $workedUntil }
}

# Signing out, shutting down or Exit: a block that was at least half done counts, like one you leave with Win+L.
# (Not used when an update takes over: then the block simply goes on.)
function Complete-BlockOnClose {
    if ($script:mode -ne 'study') { return }
    $until = if ($script:awaySince) { [datetime]$script:awaySince } else { Get-Now }
    Complete-Block $until
}
