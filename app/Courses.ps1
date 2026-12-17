# Plus: course settings (weekly target, own cycle), the course buttons in the focus popup,
# and moving focus time to another course.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- course settings: config.json "courseSettings": [{ "name": ..., "weeklyHours": 7, "cycle": "deep" }] ----------
# (A list, not an object keyed by course name: config values are found by their key, and a course
#  could be called like a setting.)
function Get-CourseSettings {
    $d = New-Object 'System.Collections.Generic.Dictionary[string,object]'   # case-sensitive, like course names
    foreach ($c in @($script:cfg.courseSettings)) {
        if (-not $c -or -not ($c.PSObject.Properties.Name -contains 'name') -or -not $c.name) { continue }
        $hrs = ConvertTo-SettingNumber (Get-Opt $c 'weeklyHours' 0)
        if ($null -eq $hrs -or [double]::IsNaN($hrs) -or $hrs -lt 0 -or $hrs -gt 80) { $hrs = 0.0 }
        $cyc = [string](Get-Opt $c 'cycle' '')
        if ($cyc -and -not ($script:study.presets.PSObject.Properties.Name -contains $cyc)) { $cyc = '' }
        $d[[string]$c.name] = [pscustomobject]@{ Name = [string]$c.name; WeeklyHours = [double]$hrs; Cycle = $cyc }
    }
    return , $d
}

function Save-CourseSettings($d) {
    $items = @(); $objs = @()
    # in the order of the course list, then the others (removed courses keep their settings)
    $names = @(Get-Subjects | Where-Object { $d.ContainsKey($_) }) + @($d.Keys | Where-Object { (Get-Subjects) -cnotcontains $_ } | Sort-Object)
    foreach ($n in $names) {
        $c = $d[$n]
        if ($c.WeeklyHours -le 0 -and -not $c.Cycle) { continue }
        $parts = @('"name": ' + (ConvertTo-JsonString $c.Name))
        $o = [pscustomobject]@{ name = $c.Name }
        if ($c.WeeklyHours -gt 0) {
            $parts += '"weeklyHours": ' + ([double]$c.WeeklyHours).ToString('0.##', $script:inv)
            $o | Add-Member -NotePropertyName weeklyHours -NotePropertyValue ([double]$c.WeeklyHours)
        }
        if ($c.Cycle) {
            $parts += '"cycle": ' + (ConvertTo-JsonString $c.Cycle)
            $o | Add-Member -NotePropertyName cycle -NotePropertyValue $c.Cycle
        }
        $items += '{ ' + ($parts -join ', ') + ' }'
        $objs += $o
    }
    Set-ConfigRaw 'courseSettings' ('[' + ($items -join ', ') + ']')
    Set-Prop $script:cfg 'courseSettings' @($objs)
}

function Set-CourseSetting([string]$name, [string]$field, $value) {
    $d = Get-CourseSettings
    if (-not $d.ContainsKey($name)) { $d[$name] = [pscustomobject]@{ Name = $name; WeeklyHours = 0.0; Cycle = '' } }
    $d[$name].$field = $value
    Save-CourseSettings $d
}

# "course|hours" (0 = no weekly target)
function Set-CourseWeekly([string]$spec) {
    $i = ([string]$spec).LastIndexOf('|')
    if ($i -lt 1) { return }
    $name = $spec.Substring(0, $i)
    $h = ConvertTo-Number $spec.Substring($i + 1)
    if ((Get-Subjects) -cnotcontains $name) { return }
    Set-CourseSetting $name 'WeeklyHours' ([Math]::Max(0.0, [Math]::Min(80.0, $h)))
}

# "course|cycle" (an empty cycle = the default one). It applies from the course's next block.
function Set-CourseCycle([string]$spec) {
    $i = ([string]$spec).LastIndexOf('|')
    if ($i -lt 1) { return }
    $name = $spec.Substring(0, $i)
    $cyc = $spec.Substring($i + 1)
    if ((Get-Subjects) -cnotcontains $name) { return }
    if ($cyc -and -not ($script:study.presets.PSObject.Properties.Name -contains $cyc)) { return }
    Set-CourseSetting $name 'Cycle' $cyc
}

# Renaming or merging a course moves its settings and its exams along.
function Rename-CourseLinks([string]$old, [string]$new) {
    $d = Get-CourseSettings
    if ($d.ContainsKey($old)) {
        $c = $d[$old]
        $null = $d.Remove($old)
        if ($new -and -not $d.ContainsKey($new)) { $c.Name = $new; $d[$new] = $c }
        Save-CourseSettings $d
    }
    # exams linked to it: by a set course, or by their name (those keep the link with the new name)
    $nowList = [string[]]@(Get-Subjects)
    $before = [string[]](@($nowList | Where-Object { $_ -cne $new }) + $old)
    $changed = $false
    $list = @(Get-Exams -All)
    foreach ($e in $list) {
        if ($e.CourseSet) { if ($e.Course -ceq $old) { $e.Course = $new; $changed = $true } }
        elseif ([Planner]::MatchCourse($e.Name, $before) -ceq $old -and [Planner]::MatchCourse($e.Name, $nowList) -cne $new) {
            $e.CourseSet = $true; $e.Course = $new; $changed = $true
        }
    }
    if ($changed) { Save-Exams $list }
}

# The cycle for a block of the current course: its own cycle, or the default one.
function Get-EffectivePreset {
    $def = [string](Get-Opt $script:cfg 'preset' 'deep')
    if (-not $script:plus -or -not $script:subject) { return $def }
    $d = Get-CourseSettings
    if ($d.ContainsKey($script:subject) -and $d[$script:subject].Cycle) { return $d[$script:subject].Cycle }
    return $def
}

# Before a block starts: the course's cycle. Returns $true if the cycle changed (a new set starts).
function Use-CoursePreset {
    $want = Get-EffectivePreset
    if ($want -eq $script:presetName -or -not ($script:study.presets.PSObject.Properties.Name -contains $want)) { return $false }
    Select-Preset $want
    Update-Menus
    return $true
}

# ---------- course buttons in the focus popup ----------
function Get-CoursePick {
    $subs = @(Get-Subjects | Where-Object { $_.IndexOf('|') -lt 0 })
    if (-not $script:plus -or $subs.Length -eq 0 -or -not [bool](Get-Opt $script:cfg 'askCourse' $true)) { return $null }
    $why = ''; $sug = ''
    try { $sug = [string][Planner]::Suggest((New-PlanState), [ref]$why) } catch { Write-Log "Could not suggest a course: $_" }
    $order = @()
    if ($script:subject -and $subs -ccontains $script:subject) { $order += $script:subject }
    if ($sug -and $subs -ccontains $sug -and $order -cnotcontains $sug) { $order += $sug }
    foreach ($s in $subs) { if ($order -cnotcontains $s) { $order += $s } }
    $buttons = @()
    foreach ($s in $order) {
        $label = if ($s -ceq $script:subject) { "$($script:chk) $s" } else { $s }
        $buttons += ('course:' + $s + '|' + $label)
    }
    $lines = @()
    if ($script:subject) { $lines += "Counting for $($script:subject). Studying something else? Click it." }
    else { $lines += 'Which course is this block for?' }
    if ($sug -and $sug -cne $script:subject) { $lines += "Suggested: $sug ($why)." }
    return [pscustomobject]@{ Buttons = $buttons; Text = ($lines -join "`n") }
}

# The first minutes of a block belong to the course you pick then (it was picked late, not switched),
# and the block takes that course's cycle.
function Test-BlockJustStarted {
    if ($script:mode -ne 'study' -or $script:phase -ne 'focus' -or -not $script:phaseStart -or $script:pausedUntil -or $script:awaySince) { return $false }
    if (((Get-Now) - $script:phaseStart).TotalMinutes -ge 3) { return $false }
    return ($script:segKind -eq 'focus' -and $script:segStart -and $script:segStart -ge $script:phaseStart.AddSeconds(-90))
}

function Switch-BlockCourse([string]$name) {
    $script:segSubject = $name
    Save-OpenSegment -Force
    if ($script:blockMode -ne 'practice' -and (Use-CoursePreset)) {
        $script:cycle = 1
        $script:blockMode = if ($script:plus -and [bool](Get-Opt $script:preset 'flow' $false)) { 'flow' } else { '' }
        $script:phaseEnd = $script:phaseStart.AddMinutes((Get-FocusLength))
        $script:nudgesDone = @{}
    }
    $r = Get-BlockRecord (Get-BlockKey $script:phaseStart)
    if ($r) {
        $r.Course = $name
        if ($script:blockMode -ne 'practice') { $r.Cycle = if ($script:blockMode) { $script:blockMode } else { [string]$script:presetName } }
        Save-Blocks $r
    }
}

# ---------- move focus time to another course ----------
# Rewrites the focus lines between $from and $to (any day) to $course. The parts of a line outside
# the span stay with their course (a part under a minute moves along). Returns the minutes moved.
function Set-FocusCourse([datetime]$from, [datetime]$to, [string]$course) {
    $out = New-Object System.Collections.Generic.List[string]
    $moved = 0.0
    $tag = ConvertTo-CleanText $course
    foreach ($line in [System.IO.File]::ReadAllLines($script:timelinePath)) {
        if (-not $line) { continue }
        $f = $line.Split(';')
        if ($f.Length -lt 4 -or $f[3] -ne 'focus') { $out.Add($line); continue }
        $s = $null; $e = $null
        try { $s = [datetime]::ParseExact($f[1], 's', $script:inv); $e = [datetime]::ParseExact($f[2], 's', $script:inv) } catch { $out.Add($line); continue }
        $subj = if ($f.Length -ge 5) { $f[4] } else { '' }
        if ($e -le $from -or $s -ge $to -or $subj -ceq $tag) { $out.Add($line); continue }
        $extra = if ($f.Length -ge 6) { ';' + ($f[5..($f.Length - 1)] -join ';') } else { '' }
        $a = if ($s -gt $from) { $s } else { $from }
        $b = if ($e -lt $to) { $e } else { $to }
        if (($a - $s).TotalSeconds -lt 60) { $a = $s }
        if (($e - $b).TotalSeconds -lt 60) { $b = $e }
        $fmt = { param($x, $y, $c) $t = "{0};{1};{2};focus" -f $f[0], $x.ToString('s', $script:inv), $y.ToString('s', $script:inv); if ($c -or $extra) { $t += ';' + $c }; $t + $extra }
        if ($a -gt $s) { $out.Add((& $fmt $s $a $subj)) }
        $out.Add((& $fmt $a $b $tag))
        if ($b -lt $e) { $out.Add((& $fmt $b $e $subj)) }
        $moved += ($b - $a).TotalMinutes
    }
    if ($moved -gt 0) { Write-TextAtomic $script:timelinePath (($out -join "`r`n") + "`r`n") }
    return $moved
}

# "from|to|course" (yyyy-MM-ddTHH:mm:ss). Breaks and away time in the span stay as they are.
# If the span reaches now, the block goes on with that course. A popup offers Undo.
function Move-StudyTime([string]$spec) {
    $p = ([string]$spec).Split('|')
    if ($p.Length -lt 3) { return }
    $course = $p[2]
    if ($course -and (Get-Subjects) -cnotcontains $course) { return }
    try {
        $from = [datetime]::ParseExact($p[0], 's', $script:inv)
        $to = [datetime]::ParseExact($p[1], 's', $script:inv)
    } catch { return }
    if ($to -lt $from) { $x = $from; $from = $to; $to = $x }
    $now = Get-Now
    if ($to -gt $now) { $to = $now }
    if (($to - $from).TotalSeconds -lt 60) { return }
    $toNow = (($now - $to).TotalMinutes -lt 1)
    $running = ($script:segKind -and $script:segStart -and $script:segStart -lt $to)
    if ($running) { Close-Segment $now }
    if (-not (Test-Path $script:timelinePath)) { if ($running) { Set-Segment (Get-PhaseKind) $now }; return }
    $before = [System.IO.File]::ReadAllText($script:timelinePath)
    $moved = 0.0
    try { $moved = Set-FocusCourse $from $to $course } catch { Write-Log "Could not move study time: $_" }
    $name = if ($course) { $course } else { 'no subject' }
    $oldSubject = $script:subject
    if ($moved -ge 0.5) {
        $script:lastRemoval = New-UndoRecord $before 0 0 ('moved {0} to {1}' -f (Format-Duration $moved), $name)
        $script:lastRemoval | Add-Member -NotePropertyName Subject -NotePropertyValue $oldSubject
    }
    if ($toNow -and $script:subject -cne $course) {
        # the time up to now was this course, so the block goes on with it
        Save-Setting 'subject' (ConvertTo-JsonString $course) $script:cfg 'subject' $course
        $script:subject = $course
    }
    if ($running) { Set-Segment (Get-PhaseKind) $now }
    Import-TimelineData
    Update-Menus
    Push-Ui
    if ($moved -lt 0.5) { Send-Note 'Nothing to move' 'There is no focus time of another course in that span.' 'info' 8; return }
    $span = if ((Get-DayKey $from) -eq $script:today.Date) { "{0:HH:mm} - {1:HH:mm}" -f $from, $to } else { "{0:ddd d MMM HH:mm} - {1:HH:mm}" -f $from, $to }
    $more = if ($toNow -and $course) { "`nYou go on with $course." } else { '' }
    Send-Note ("Moved {0} to {1}" -f (Format-Duration $moved), $name) ("The focus time {0} now counts for {1}.{2}" -f $span, $name, $more) 'info' 20 @('undoremove|Undo')
}
