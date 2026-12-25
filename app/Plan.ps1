# Plus: exams linked to courses with a study target, and what the Plan page shows.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# The course an exam counts: the course set for it ("course" in config.json, "" = none), or else a course
# whose name matches the exam's ("PHYS 210" is PHYS210, "PHYS 331 midterm" is PHYS331).
function Get-ExamCourse($exam) {
    $subs = [string[]]@(Get-Subjects)
    if ($exam.CourseSet) { if ($subs -ccontains $exam.Course) { return $exam.Course }; return '' }
    return [string][Planner]::MatchCourse($exam.Name, $subs)
}

function Get-ExamDefaultHours {
    $h = ConvertTo-SettingNumber (Get-Opt $script:cfg 'examTargetHours' 15)
    if ($null -eq $h -or $h -lt 1 -or $h -gt 500) { $h = 15.0 }
    return [double]$h
}

# Plan fields of the dashboard state: course settings, exams (also those of the last 60 days, which
# end the study window of the next exam of the same course) and planning settings.
function Add-PlanFields($st) {
    $subs = @(Get-Subjects)
    $cs = Get-CourseSettings
    $st.CourseWeeklyMin = [double[]]@($subs | ForEach-Object { if ($cs.ContainsKey($_)) { 60.0 * $cs[$_].WeeklyHours } else { 0.0 } })
    $st.CoursePresets = [string[]]@($subs | ForEach-Object { if ($cs.ContainsKey($_)) { [string]$cs[$_].Cycle } else { '' } })
    $st.DefaultPreset = [string](Get-Opt $script:cfg 'preset' 'deep')
    $st.AskCourse = [bool](Get-Opt $script:cfg 'askCourse' $true)
    $st.HasImportSource = [bool](Get-ImportSource)
    $st.ExamDefaultMin = 60.0 * (Get-ExamDefaultHours)
    $cut = (Get-StudyDate (Get-Now)).AddDays(-60)
    $ex = @(Get-Exams -All | Where-Object { $_.Date -ge $cut })
    $st.PlanExamNames = [string[]]@($ex | ForEach-Object { $_.Name })
    $st.PlanExamDates = [datetime[]]@($ex | ForEach-Object { $_.Date })
    $st.PlanExamCourses = [string[]]@($ex | ForEach-Object { Get-ExamCourse $_ })
    $st.PlanExamCourseSet = [bool[]]@($ex | ForEach-Object { [bool]$_.CourseSet })
    $st.PlanExamTargetMin = [double[]]@($ex | ForEach-Object { 60.0 * [double]$_.Hours })
    $st.PlanExamTargetSet = [bool[]]@($ex | ForEach-Object { [double]$_.Hours -gt 0 })
}

# A small state for the planner (the course suggestion in the focus popup).
function New-PlanState {
    $now = Get-Now
    $st = New-Object DashState
    $st.Now = $now
    $st.LiveClock = ($null -eq $script:fakeNow)
    $st.DayStart = (Get-StudyDate $now) + $script:dayStart
    $st.Subjects = [string[]]@(Get-Subjects)
    if ($script:allSessions) { $st.Sessions.AddRange($script:allSessions) }
    if ($script:segKind -eq 'focus' -and $script:segStart -and $now -gt $script:segStart) {
        $st.Sessions.Add([StudySession]::new((Get-StudyDate $script:segStart), $script:segStart, $now, [string]$script:segSubject))
    }
    Add-PlanFields $st
    return $st
}

# Changes one exam ("name|yyyy-MM-dd|value"): $change gets the exam and the value.
function Update-Exam([string]$spec, [scriptblock]$change) {
    $p = ([string]$spec).Split('|')
    if ($p.Length -lt 3) { return }
    $list = @(Get-Exams -All)
    $hit = $false
    foreach ($e in $list) {
        if (-not $hit -and $e.Name -ceq $p[0] -and $e.Date.ToString('yyyy-MM-dd', $script:inv) -eq $p[1]) { & $change $e ($p[2..($p.Length - 1)] -join '|'); $hit = $true }
    }
    if ($hit) { Save-Exams $list }
}

# "name|date|hours": hours to study for it (0 = the default target).
function Set-ExamTarget([string]$spec) {
    Update-Exam $spec { param($e, $v) $e.Hours = [Math]::Max(0.0, [Math]::Min(500.0, (ConvertTo-Number $v))) }
}

# "name|date|course": the course it counts ("*" = find it by the exam's name, "" = none).
function Set-ExamCourse([string]$spec) {
    Update-Exam $spec {
        param($e, $v)
        if ($v -eq '*') { $e.CourseSet = $false; $e.Course = '' }
        elseif (-not $v -or (Get-Subjects) -ccontains $v) { $e.CourseSet = $true; $e.Course = $v }
    }
}
