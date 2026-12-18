# What the dashboard and the floating timer show.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- dashboard state ----------
function Get-UpNext {
    $now = Get-Now
    $items = @()
    if ($script:pausedUntil) {
        if ($script:pausedUntil -le $now) { $items += 'The next block starts when you are back at the laptop' }
        elseif ($script:pausedUntil -ne [DateTime]::MaxValue) { $items += ("Reminders resume {0:HH:mm}" -f $script:pausedUntil) }
    } elseif ($script:mode -eq 'study' -and -not $script:awaySince) {
        if ($script:phase -eq 'focus') {
            $shownNudges = 0
            foreach ($m in @(Get-NudgeMinutes)) {
                if ($null -eq $m -or $script:nudgesDone.ContainsKey([string]$m)) { continue }
                $t = $script:phaseStart.AddMinutes([double]$m)
                if ($t -gt $now -and $t -lt $script:phaseEnd -and ($script:blockMode -ne 'flow' -or $shownNudges -lt 1)) { $items += ("Stand-up {0:HH:mm}" -f $t); $shownNudges++ }   # flow: only the next one
            }
            $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
            $nextIsLong = ($script:blockMode -eq '' -and $every -gt 0 -and ($script:cycle % $every) -eq 0)
            if ($script:blockMode -eq 'flow') { $items += 'Break when you stop' }
            elseif ($script:blockMode -eq 'practice') { $items += ("Practice ends {0:HH:mm}" -f $script:phaseEnd) }
            else { $items += ("{0} {1:HH:mm}" -f $(if ($nextIsLong) { 'Long break' } else { 'Break' }), $script:phaseEnd) }
            if ($script:blockMode -ne 'practice' -and $script:waterNext -and (Get-WaterReminder) -and (Get-WaterDue) -lt $script:phaseEnd -and [int]$script:today.WaterGlasses -lt (Get-WaterGoal) -and -not (Test-WaterQuiet (Get-WaterDue))) {
                $items += ("Water {0:HH:mm}" -f (Get-WaterDue))
            }
        } else {
            $items += ("Focus {0:HH:mm}" -f $script:phaseEnd)
        }
    }
    if ($script:plus) {
        # Plus: the class you are in, or the next one in the coming 3 hours
        if ($script:classOn) { $items = @(("Class ends {0:HH:mm}" -f $script:classOn.End)) }
        else {
            $nc = $null
            foreach ($c in $script:classes) { if (-not $c.Skipped -and $c.Start -gt $now -and $c.Start -lt $now.AddHours(3) -and (-not $nc -or $c.Start -lt $nc.Start)) { $nc = $c } }
            if ($nc) { $items += ("{0}lass {1:HH:mm}" -f $(if ($nc.Course) { $nc.Course + ' c' } else { 'C' }), $nc.Start) }
        }
    }
    $b = $script:cfg.bedtime
    if ((Test-BedtimeOn) -and -not $script:bedSilenced) { $items += ("Wind-down {0}" -f $b.windDownTime) }
    return ($items -join ("   {0}   " -f $script:dot))
}

function New-DashState([switch]$Full) {
    $now = Get-Now
    $st = New-Object DashState
    $st.Now = $now
    $st.LiveClock = ($null -eq $script:fakeNow)
    $st.DayStart = (Get-StudyDate $now) + $script:dayStart
    $st.DateText = (Get-StudyDate $now).ToString('dddd d MMMM', $script:inv)
    $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)

    if ($script:pausedUntil) {
        $st.Phase = 'paused'
        if ($script:pausedUntil -eq [DateTime]::MaxValue) {
            $st.PhaseStart = $now; $st.PhaseEnd = $now; $st.Title = 'Paused'; $st.SubText = 'until you resume'
        } else {
            $st.PhaseStart = if ($script:pauseStart) { $script:pauseStart } else { $now }
            $st.PhaseEnd = $script:pausedUntil
            if ($script:pausedUntil -le $now) { $st.Title = 'Pause is over'; $st.SubText = 'resumes when you are back' }
            elseif ($script:bedSilenced -and $script:pausedUntil -eq (Get-NextDayStart $now)) { $st.Title = 'Paused for the night'; $st.SubText = 'good night' }
            else { $st.Title = 'Paused'; $st.SubText = "until {0:HH:mm}" -f $script:pausedUntil }
        }
        if ($script:classOn) {
            $st.Title = if ($script:classOn.Course) { "In class - $($script:classOn.Course)" } else { 'In class' }
            $st.SubText = "until {0:HH:mm} {1} counted apart" -f $script:classOn.End, $script:dot
        } elseif ($script:classHold -and $script:pausedUntil -eq [DateTime]::MaxValue) {
            $st.Title = 'Class over'; $st.SubText = 'review now, or go on'
        }
    } elseif ($script:awaySince) {
        $st.Phase = 'away'; $st.PhaseStart = $script:awaySince; $st.PhaseEnd = $now
        $st.Title = 'Away'; $st.SubText = 'counts as a break'
    } elseif ($script:inactive) {
        $st.Phase = 'off'; $st.PhaseStart = $now; $st.PhaseEnd = $now
        $st.Title = 'Outside active hours'; $st.SubText = ''
    } elseif ($script:mode -eq 'study') {
        $st.BlocksPerSet = $every
        $st.BlockIndex = if ($every -gt 0) { (($script:cycle - 1) % $every) + 1 } else { 0 }
        $st.CanExtend = $true
        if ($script:phase -eq 'focus') {
            $st.Phase = 'focus'; $st.PhaseStart = $script:phaseStart; $st.PhaseEnd = $script:phaseEnd
            $st.Title = "Focus block{0}" -f (Get-BlockPosition)
            $nextIsLong = ($every -gt 0 -and ($script:cycle % $every) -eq 0)
            $st.SubText = "left {0} {1} at {2:HH:mm}" -f $script:dot, $(if ($nextIsLong) { 'long break' } else { 'break' }), $script:phaseEnd
            if ($script:blockMode -eq 'flow') {
                $st.Title = 'Flow block'; $st.SubText = "so far {0} break when you stop" -f $script:dot; $st.CanExtend = $false
                $st.BlocksPerSet = 0
            } elseif ($script:blockMode -eq 'practice') {
                $st.Title = 'Exam practice'; $st.SubText = "left {0} ends at {1:HH:mm}" -f $script:dot, $script:phaseEnd
                $st.BlocksPerSet = 0
            } elseif ($script:blockMode -eq 'review') {
                $st.Title = 'Lecture review'; $st.SubText = "left {0} break at {1:HH:mm}" -f $script:dot, $script:phaseEnd
                $st.BlocksPerSet = 0
            }
            if ($script:subject) { $st.Title += " - " + $script:subject }
        } else {
            $st.Phase = if ($script:isLongBreak) { 'longbreak' } else { 'break' }
            $st.PhaseStart = $script:breakStart; $st.PhaseEnd = $script:phaseEnd
            $st.Title = if ($script:isLongBreak) { 'Long break - away from screens' } else { "Break after block {0}" -f $st.BlockIndex }
            $st.SubText = "left {0} focus at {1:HH:mm}" -f $script:dot, $script:phaseEnd
        }
    } else {
        $st.Phase = 'intervals'
        $next = $script:reminders | Sort-Object { $script:due[$_.id] } | Select-Object -First 1
        if ($next) {
            $st.PhaseEnd = $script:due[$next.id]; $st.PhaseStart = $st.PhaseEnd.AddMinutes(-[double]$next.everyMinutes)
            $st.Title = 'Next: ' + $next.title; $st.SubText = "at {0:HH:mm}" -f $st.PhaseEnd
        } else { $st.PhaseStart = $now; $st.PhaseEnd = $now; $st.Title = 'No reminders enabled' }
    }

    $keys = @($script:study.presets.PSObject.Properties.Name)
    $st.PresetKey = $script:presetName
    $st.PresetKeys = [string[]]$keys
    $st.PresetShorts = [string[]]@($keys | ForEach-Object { Get-PresetShort $_ })
    $st.PresetShort = Get-PresetShort $script:presetName
    $st.FocusMinutesPerBlock = [int]$script:preset.focusMinutes
    $st.TodayFocusMin = [double]$script:today.FocusMinutes
    $st.TodayBlocks = [int]$script:today.FocusBlocks
    $st.Water = [int]$script:today.WaterGlasses
    $st.WaterGoal = Get-WaterGoal
    $st.GlassMl = [int](Get-Opt $script:cfg.water 'glassMl' 250)
    $st.FocusGoalMin = [double](Get-Opt $script:cfg 'focusGoalMinutes' 300)
    $st.WeeklyGoalMin = [double](Get-Opt $script:cfg 'weeklyGoalMinutes' 1500)
    $b = $script:cfg.bedtime
    $st.BedtimeOn = Test-BedtimeOn
    $st.BedtimeTime = [string](Get-Opt $b 'windDownTime' '22:30')
    $st.BedRepeatMin = [int](Get-Opt $b 'repeatMinutes' 30)
    $st.AwayBreakMin = [int](Get-Opt $script:cfg 'awayBreakMinutes' 5)
    $st.ThemeMode = [string](Get-Opt $script:cfg 'theme' 'auto')
    $st.MiniShow = [bool](Get-Opt $script:cfg 'miniTimerShow' $true)
    $st.UpNext = Get-UpNext
    $st.Subjects = [string[]]@(Get-Subjects)
    $st.OldSubjects = [string[]]@(Get-OldSubjects)
    $st.Subject = [string]$script:subject
    $exams = @(Get-Exams)
    $st.ExamNames = [string[]]@($exams | ForEach-Object { $_.Name })
    $st.ExamDates = [datetime[]]@($exams | ForEach-Object { $_.Date })
    $st.NoteText = [string]$script:noteText
    if ($script:plus) { Add-BlockFields $st ([bool]$Full); Add-SemesterFields $st }

    if ($Full) {
        $st.Full = $true
        if ($script:plus) { Add-PlanFields $st }   # (the floating timer doesn't need them)
        foreach ($sg in $script:todaySegments) { $st.Segments.Add([Segment]::new([datetime]$sg.Start, [datetime]$sg.End, [string]$sg.Kind, [string]$sg.Subject)) }
        $live = ($script:segKind -and $script:segStart -and $now -gt $script:segStart)
        if ($live) { $st.Segments.Add([Segment]::new($script:segStart, $now, [string]$script:segKind, [string]$script:segSubject)) }
        foreach ($t in $script:todayWater) { $st.WaterTimes.Add($t) }
        if ($script:allSessions) { $st.Sessions.AddRange($script:allSessions) }
        if ($live -and $script:segKind -eq 'focus') { $st.Sessions.Add([StudySession]::new((Get-StudyDate $script:segStart), $script:segStart, $now, [string]$script:segSubject)) }
        $todayDate = [datetime]::ParseExact($script:today.Date, 'yyyy-MM-dd', $script:inv)
        for ($i = 111; $i -ge 0; $i--) {
            $d = $todayDate.AddDays(-$i)
            $key = $d.ToString('yyyy-MM-dd', $script:inv)
            $row = if ($i -eq 0) { $script:today } else { $script:history[$key] }
            if ($row) { $ds = [DayStat]::new($d, [double]$row.FocusMinutes, [int]$row.FocusBlocks, [int]$row.WaterGlasses) }
            else { $ds = [DayStat]::new($d, 0.0, 0, 0) }
            if ($i -le 6) {
                if ($i -ge 1 -and $script:stopTimes.ContainsKey($key)) { $ds.StoppedAt = [datetime]$script:stopTimes[$key] }
                $h = @{}
                if ($script:recentSubjects.ContainsKey($key)) { foreach ($k in @($script:recentSubjects[$key].Keys)) { $h[$k] = [double]$script:recentSubjects[$key][$k] } }
                if ($i -eq 0 -and $live -and $script:segKind -eq 'focus') { $h[[string]$script:segSubject] = [double]$h[[string]$script:segSubject] + ($now - $script:segStart).TotalMinutes }
                $names = @($h.Keys)
                if ($names.Length -gt 0) {
                    $ds.SubjectNames = [string[]]$names
                    $ds.SubjectMinutes = [double[]]@($names | ForEach-Object { [double]$h[$_] })
                }
            }
            $st.History.Add($ds)
        }
    }
    return $st
}

# Refreshes everything you can see: tray icon and tooltip, dashboard, floating timer.
function Push-Ui {
    Update-Tray
    Set-NextTick
    Save-AppState
    if ($script:dryRun) { return }
    $dash = [Dashboard]::IsOpen
    $mini = [MiniTimer]::IsOpen
    if (-not ($dash -or $mini)) { return }
    $st = New-DashState -Full:$dash
    if ($dash) { [Dashboard]::Push($st) }
    if ($mini) { [MiniTimer]::Push($st) }
}

function Show-Dashboard([switch]$Settings, [switch]$Courses, [switch]$Plan, [switch]$Blocks, [switch]$FocusGoal, [string]$Key = '', [switch]$Semester) {
    $st = New-DashState -Full
    if ($Settings) { [Dashboard]::OpenSettings($st) }
    elseif ($Courses) { [Dashboard]::OpenCourses($st) }
    elseif ($Plan -and $script:plus) { [Dashboard]::OpenPlan($st) }
    elseif ($Blocks -and $script:plus) { [Dashboard]::OpenBlocks($st, $Key, [bool]$FocusGoal) }
    elseif ($Semester -and $script:plus) { [Dashboard]::OpenSemester($st) }
    else { [Dashboard]::Open($st) }
}
