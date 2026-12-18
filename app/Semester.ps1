# Plus: the semester (and archived courses), deadlines, spaced review, and classes from an .ics file
# you downloaded (class time is counted apart from focus; a review prompt comes after each class).
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

$script:deadlines = New-Object 'System.Collections.Generic.List[DeadlineInfo]'
$script:reviews = New-Object 'System.Collections.Generic.List[ReviewInfo]'
$script:classes = New-Object 'System.Collections.Generic.List[ClassInfo]'
$script:classOn = $null          # the class you are in now (ClassInfo)
$script:classAsked = @{}         # classes whose review prompt was shown (by id)
$script:classLeft = @{}          # classes you resumed or paused yourself in (no class mode again)
$script:classHold = $false       # after a class, the next block waits for the review prompt's answer
$script:classReviewAt = $null    # "Later today": when to ask again, and for which class
$script:reviewShownDay = ''      # the study day the due reviews were shown
$script:deadlineHeader = 'Id;Course;Title;Due;Done;Reminded'
$script:reviewHeader = 'Id;Course;Topic;Studied;Done'
$script:classHeader = 'Id;Day;Start;End;Course;Title;Where;Skipped'

function Get-DataFile([string]$name) { return (Join-Path (Get-DataDir) $name) }

# A data file in the app's usual format: UTF-8 with a BOM, CRLF, ';' between fields.
function Read-DataLines([string]$name) {
    $path = Get-DataFile $name
    if (-not (Test-Path $path)) { return @() }
    try { return @([System.IO.File]::ReadAllLines($path, [System.Text.Encoding]::UTF8) | Select-Object -Skip 1 | Where-Object { $_ }) }
    catch { Write-Log "Could not read ${name}: $_"; return @() }
}

function Write-DataLines([string]$name, [string]$header, $lines) {
    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append($header).Append("`r`n")
    foreach ($l in @($lines)) { $null = $sb.Append($l).Append("`r`n") }
    try { Write-TextAtomic (Get-DataFile $name) $sb.ToString() $true } catch { Write-Log "Could not save ${name}: $_" }
}

function ConvertFrom-IsoDay([string]$s) {
    $d = [datetime]::MinValue
    if ([datetime]::TryParseExact($s, 'yyyy-MM-dd', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$d)) { return $d }
    return $null
}

function New-ItemId { return (Get-Now).ToString('yyyyMMddHHmmssfff', $script:inv) }

# ---------- the semester ----------
# The usual semesters: Fall (mid-September to January), Spring (mid-February to June), Summer.
function Get-DefaultSemester([datetime]$day) {
    $y = $day.Year
    if ($day.Month -ge 9) { return [pscustomobject]@{ Name = "Fall $y"; Start = [datetime]::new($y, 9, 15); End = [datetime]::new($y + 1, 1, 31) } }
    if ($day.Month -eq 1) { return [pscustomobject]@{ Name = "Fall $($y - 1)"; Start = [datetime]::new($y - 1, 9, 15); End = [datetime]::new($y, 1, 31) } }
    if ($day.Month -le 6) { return [pscustomobject]@{ Name = "Spring $y"; Start = [datetime]::new($y, 2, 15); End = [datetime]::new($y, 6, 30) } }
    return [pscustomobject]@{ Name = "Summer $y"; Start = [datetime]::new($y, 7, 1); End = [datetime]::new($y, 8, 31) }
}

# config.json: semesterName, semesterStart, semesterEnd (each falls back to the usual semester).
function Get-Semester {
    $def = Get-DefaultSemester (Get-StudyDate (Get-Now))
    $name = [string](Get-Opt $script:cfg 'semesterName' '')
    $s = ConvertFrom-IsoDay ([string](Get-Opt $script:cfg 'semesterStart' ''))
    $e = ConvertFrom-IsoDay ([string](Get-Opt $script:cfg 'semesterEnd' ''))
    if (-not $s -or -not $e -or $e -le $s) { $s = $def.Start; $e = $def.End }
    if (-not $name) { $name = $def.Name }
    return [pscustomobject]@{ Name = $name; Start = $s; End = $e }
}

# "name|yyyy-MM-dd|yyyy-MM-dd" (the dashboard checks the dates).
function Set-Semester([string]$spec) {
    $p = $spec.Split('|')
    if ($p.Length -ne 3) { return }
    $name = (ConvertTo-CleanText $p[0])
    if ($name.Length -gt 30) { $name = $name.Substring(0, 30).Trim() }
    $s = ConvertFrom-IsoDay $p[1]; $e = ConvertFrom-IsoDay $p[2]
    if (-not $s -or -not $e -or $e -le $s) { return }
    if (-not $name) { $name = (Get-DefaultSemester $s).Name }
    Save-Setting 'semesterName' (ConvertTo-JsonString $name) $script:cfg 'semesterName' $name
    Save-Setting 'semesterStart' ('"' + $p[1] + '"') $script:cfg 'semesterStart' $p[1]
    Save-Setting 'semesterEnd' ('"' + $p[2] + '"') $script:cfg 'semesterEnd' $p[2]
}

# archivedCourses: [{ "name": "PHYS101", "term": "Spring 2026" }]. Archived courses leave your list
# (and the limit of 8); their time stays in the history.
function Get-ArchivedCourses {
    $list = @()
    foreach ($a in @(Get-Opt $script:cfg 'archivedCourses' @())) {
        if (-not $a -or -not $a.name) { continue }
        $list += [pscustomobject]@{ Name = [string]$a.name; Term = [string](Get-Opt $a 'term' '') }
    }
    return $list
}

function Save-ArchivedCourses($list) {
    $items = @(); $objs = @()
    foreach ($a in @($list)) {
        $items += '{ "name": ' + (ConvertTo-JsonString $a.Name) + ', "term": ' + (ConvertTo-JsonString $a.Term) + ' }'
        $objs += [pscustomobject]@{ name = $a.Name; term = $a.Term }
    }
    Set-ConfigRaw 'archivedCourses' ('[' + ($items -join ', ') + ']')
    Set-Prop $script:cfg 'archivedCourses' @($objs)
}

function Set-CourseArchived([string]$name) {
    if (-not $name -or (Get-Subjects) -cnotcontains $name) { return }
    $list = @(Get-ArchivedCourses | Where-Object { $_.Name -cne $name })
    $list += [pscustomobject]@{ Name = $name; Term = (Get-Semester).Name }
    Save-ArchivedCourses $list
    Remove-Subject $name
}

function Restore-ArchivedCourse([string]$name) {
    $subs = @(Get-Subjects)
    if ($subs.Length -ge 8 -or $subs -ccontains $name) { return }
    Save-ArchivedCourses @(Get-ArchivedCourses | Where-Object { $_.Name -cne $name })
    Save-Subjects ([string[]]($subs + $name))
}

# ---------- deadlines (deadlines.csv) ----------
function Read-Deadlines {
    $script:deadlines = New-Object 'System.Collections.Generic.List[DeadlineInfo]'
    if (-not $script:plus) { return }
    foreach ($line in Read-DataLines 'deadlines.csv') {
        $f = $line.Split(';')
        if ($f.Length -lt 6) { continue }
        $d = New-Object DeadlineInfo
        $d.Id = $f[0]; $d.Course = $f[1]; $d.Title = $f[2]
        $due = ConvertFrom-StateTime $f[3]
        if ($due) { $d.Due = $due; $d.HasTime = $true }
        else { $day = ConvertFrom-IsoDay $f[3]; if (-not $day) { continue }; $d.Due = $day }
        $done = ConvertFrom-IsoDay $f[4]
        if ($done) { $d.Done = $done }
        $d.Reminded = $f[5]
        $script:deadlines.Add($d)
    }
}

function Save-Deadlines {
    $lines = foreach ($d in @($script:deadlines | Sort-Object Due)) {
        $due = if ($d.HasTime) { $d.Due.ToString('s', $script:inv) } else { $d.Due.ToString('yyyy-MM-dd', $script:inv) }
        $done = if ($d.IsDone) { $d.Done.ToString('yyyy-MM-dd', $script:inv) } else { '' }
        (@($d.Id, (ConvertTo-CleanText $d.Course), (ConvertTo-CleanText $d.Title), $due, $done, [string]$d.Reminded) -join ';')
    }
    Write-DataLines 'deadlines.csv' $script:deadlineHeader $lines
}

function Find-Deadline([string]$id) { foreach ($d in $script:deadlines) { if ($d.Id -eq $id) { return $d } }; return $null }

# "course|title|yyyy-MM-dd" or "course|title|yyyy-MM-ddTHH:mm:ss" (the dashboard checks the date).
function Add-Deadline([string]$spec) {
    $p = $spec.Split('|')
    if ($p.Length -ne 3) { return $null }
    $title = ConvertTo-CleanText $p[1]
    if ($title.Length -gt 60) { $title = $title.Substring(0, 60).Trim() }
    if (-not $title) { return $null }
    $d = New-Object DeadlineInfo
    $due = ConvertFrom-StateTime $p[2]
    if ($p[2].Length -gt 10 -and $due) { $d.Due = $due; $d.HasTime = $true }
    else { $day = ConvertFrom-IsoDay $p[2]; if (-not $day) { return $null }; $d.Due = $day }
    foreach ($x in $script:deadlines) { if ($x.Course -ceq $p[0] -and $x.Title -ceq $title -and $x.Due -eq $d.Due) { return $x } }
    $d.Id = New-ItemId
    while (Find-Deadline $d.Id) { $d.Id += '1' }
    $d.Course = ConvertTo-CleanText $p[0]; $d.Title = $title
    $left = ($d.Due.Date - (Get-StudyDate (Get-Now))).TotalDays
    $d.Reminded = if ($left -le 0) { 'day' } elseif ($left -le 2) { '2d' } else { '' }   # you know about it: no reminder right away
    $script:deadlines.Add($d)
    Save-Deadlines
    return $d
}

function Set-DeadlineDone([string]$spec) {
    $p = $spec.Split('|')
    $d = Find-Deadline $p[0]
    if (-not $d) { return }
    $on = ($p.Length -lt 2 -or $p[1] -ne '0')
    $d.Done = if ($on) { Get-StudyDate (Get-Now) } else { [datetime]::MinValue }
    Save-Deadlines
}

function Remove-Deadline([string]$id) {
    $d = Find-Deadline $id
    if (-not $d) { return }
    $null = $script:deadlines.Remove($d)
    Save-Deadlines
}

# Silent reminders: 2 days before and on the day (once each), while you are at the laptop by day.
function Invoke-DeadlineTick([datetime]$now) {
    if ($now.Hour -lt 8 -or (Test-PracticeOn) -or $script:classOn -or (Test-NightWindow $now)) { return }
    $today = Get-StudyDate $now
    $soon = @(); $due = @()
    foreach ($d in $script:deadlines) {
        if ($d.IsDone) { continue }
        $days = ($d.Due.Date - $today).TotalDays
        $rem = [string]$d.Reminded
        if ($days -eq 0 -and $rem -ne 'day') { $due += $d }
        elseif ($days -gt 0 -and $days -le 2 -and $rem -eq '') { $soon += $d }
    }
    if ($due.Length -eq 0 -and $soon.Length -eq 0) { return }
    $lines = @(); $buttons = @()
    foreach ($d in @($due + $soon)) {
        $when = if (($d.Due.Date - $today).TotalDays -eq 0) { 'today' + $(if ($d.HasTime) { ' ' + $d.Due.ToString('HH:mm', $script:inv) } else { '' }) }
                else { $d.Due.ToString('ddd d MMM', $script:inv) + $(if ($d.HasTime) { ' ' + $d.Due.ToString('HH:mm', $script:inv) } else { '' }) }
        $lines += ("{0}{1}: due {2}" -f $(if ($d.Course) { $d.Course + ' ' } else { '' }), $d.Title, $when)
        if ($buttons.Length -lt 3) { $buttons += ('dldone:{0}|{1} done' -f $d.Id, $(if ($d.Title.Length -gt 18) { $d.Title.Substring(0, 17) + '...' } else { $d.Title })) }
        $d.Reminded = if (($d.Due.Date - $today).TotalDays -eq 0) { 'day' } else { '2d' }
    }
    Save-Deadlines
    $buttons += 'opensemester|Open the list'
    $title = if ($due.Length -gt 0) { if ($due.Length -eq 1 -and $soon.Length -eq 0) { 'Due today' } else { 'Deadlines: due today and soon' } } else { 'Due in 2 days' }
    Send-Note $title ($lines -join "`n") 'info' 30 $buttons
}

# ---------- spaced review (reviews.csv) ----------
function Get-ReviewDays {
    $days = @(Get-Opt $script:cfg 'reviewDays' @(1, 3, 7, 21) | ForEach-Object { [int](ConvertTo-Number ([string]$_)) } | Where-Object { $_ -ge 1 -and $_ -le 365 } | Sort-Object -Unique)
    if ($days.Length -eq 0) { $days = @(1, 3, 7, 21) }
    return [int[]]$days
}

function Read-Reviews {
    $script:reviews = New-Object 'System.Collections.Generic.List[ReviewInfo]'
    if (-not $script:plus) { return }
    $days = Get-ReviewDays
    foreach ($line in Read-DataLines 'reviews.csv') {
        $f = $line.Split(';')
        if ($f.Length -lt 5) { continue }
        $s = ConvertFrom-IsoDay $f[3]
        if (-not $s) { continue }
        $r = New-Object ReviewInfo
        $r.Id = $f[0]; $r.Course = $f[1]; $r.Topic = $f[2]; $r.Studied = $s
        $r.Days = $days
        $doneSet = @($f[4].Split(' ') | Where-Object { $_ })
        $r.Done = [bool[]]@($days | ForEach-Object { $doneSet -contains [string]$_ })
        $script:reviews.Add($r)
    }
}

function Save-Reviews {
    $lines = foreach ($r in @($script:reviews | Sort-Object Studied)) {
        $done = @(for ($i = 0; $i -lt $r.Days.Length; $i++) { if ($r.Done[$i]) { [string]$r.Days[$i] } }) -join ' '
        (@($r.Id, (ConvertTo-CleanText $r.Course), (ConvertTo-CleanText $r.Topic), $r.Studied.ToString('yyyy-MM-dd', $script:inv), $done) -join ';')
    }
    Write-DataLines 'reviews.csv' $script:reviewHeader $lines
}

function Find-Review([string]$id) { foreach ($r in $script:reviews) { if ($r.Id -eq $id) { return $r } }; return $null }

# "course|topic" (studied today). The same topic of a course today is not added twice.
function Add-Review([string]$spec) {
    $i = $spec.IndexOf('|')
    if ($i -lt 0) { return $null }
    $course = ConvertTo-CleanText $spec.Substring(0, $i)
    $topic = ConvertTo-CleanText $spec.Substring($i + 1)
    if ($topic.Length -gt 80) { $topic = $topic.Substring(0, 80).Trim() }
    if (-not $topic) { return $null }
    $today = Get-StudyDate (Get-Now)
    foreach ($x in $script:reviews) { if ($x.Course -ceq $course -and $x.Topic -ceq $topic -and $x.Studied -eq $today) { return $x } }
    $r = New-Object ReviewInfo
    $r.Id = New-ItemId
    while (Find-Review $r.Id) { $r.Id += '1' }
    $r.Course = $course; $r.Topic = $topic; $r.Studied = $today
    $r.Days = Get-ReviewDays
    $r.Done = New-Object 'bool[]' $r.Days.Length
    $script:reviews.Add($r)
    Save-Reviews
    return $r
}

# "id" marks the next review of the topic done; "id|-1" takes the last one back.
function Set-ReviewDone([string]$spec) {
    $p = $spec.Split('|')
    $r = Find-Review $p[0]
    if (-not $r) { return }
    if ($p.Length -gt 1 -and $p[1] -eq '-1') {
        for ($i = $r.Done.Length - 1; $i -ge 0; $i--) { if ($r.Done[$i]) { $r.Done[$i] = $false; break } }
    } else {
        $i = $r.NextIndex
        if ($i -ge 0) { $r.Done[$i] = $true }
    }
    Save-Reviews
}

function Remove-Review([string]$id) {
    $r = Find-Review $id
    if (-not $r) { return }
    $null = $script:reviews.Remove($r)
    Save-Reviews
}

function Get-DueReviews([datetime]$day) {
    return @($script:reviews | Where-Object { $_.NextIndex -ge 0 -and $_.NextDue -le $day } | Sort-Object { $_.NextDue }, { $_.Course -eq '' }, { $_.Course }, { $_.Topic })
}

# Once a study day, when you start studying: the topics due for review (overdue ones too).
function Invoke-ReviewTick([datetime]$now) {
    $today = Get-StudyDate $now
    $key = $today.ToString('yyyy-MM-dd', $script:inv)
    if ($script:reviewShownDay -eq $key -or $now.Hour -lt 7 -or (Test-PracticeOn) -or $script:classOn) { return }
    if ($script:mode -ne 'study' -or $script:phase -ne 'focus' -or $script:pausedUntil) { return }
    $due = @(Get-DueReviews $today)
    $script:reviewShownDay = $key
    if ($due.Length -eq 0) { return }
    $lines = @(); $buttons = @()
    foreach ($r in $due) {
        $late = ($today - $r.NextDue).TotalDays
        $lines += ("{0}{1} (day {2}{3})" -f $(if ($r.Course) { $r.Course + ': ' } else { '' }), $r.Topic, $r.Days[$r.NextIndex], $(if ($late -ge 1) { ', ' + [int]$late + ' days late' } else { '' }))
        if ($buttons.Length -lt 3) { $buttons += ('revdone:{0}|{1}' -f $r.Id, $(if ($r.Topic.Length -gt 20) { $r.Topic.Substring(0, 19) + '...' } else { $r.Topic })) }
    }
    $buttons += 'opensemester|See all'
    $head = if ($due.Length -eq 1) { '1 topic to review today' } else { "$($due.Length) topics to review today" }
    Send-Note $head (($lines | Select-Object -First 6) -join "`n") 'info' 40 $buttons
}

# ---------- classes (classes.csv, from an .ics file) ----------
function Read-Classes {
    $script:classes = New-Object 'System.Collections.Generic.List[ClassInfo]'
    if (-not $script:plus) { return }
    foreach ($line in Read-DataLines 'classes.csv') {
        $f = $line.Split(';')
        if ($f.Length -lt 8) { continue }
        $s = ConvertFrom-StateTime $f[2]; $e = ConvertFrom-StateTime $f[3]
        if (-not $s -or -not $e -or $e -le $s) { continue }
        $c = New-Object ClassInfo
        $c.Id = $f[0]; $c.Start = $s; $c.End = $e; $c.Course = $f[4]; $c.Title = $f[5]; $c.Where = $f[6]; $c.Skipped = ($f[7] -eq '1')
        $script:classes.Add($c)
    }
}

function Save-Classes {
    $lines = foreach ($c in @($script:classes | Sort-Object Start)) {
        (@($c.Id, (Get-DayKey $c.Start), $c.Start.ToString('s', $script:inv), $c.End.ToString('s', $script:inv), (ConvertTo-CleanText $c.Course),
            (ConvertTo-CleanText $c.Title), (ConvertTo-CleanText $c.Where), $(if ($c.Skipped) { '1' } else { '' })) -join ';')
    }
    Write-DataLines 'classes.csv' $script:classHeader $lines
}

function Find-Class([string]$id) { foreach ($c in $script:classes) { if ($c.Id -eq $id) { return $c } }; return $null }

function Get-ClassAt([datetime]$t) {
    foreach ($c in $script:classes) { if (-not $c.Skipped -and $c.Start -le $t -and $c.End -gt $t) { return $c } }
    return $null
}

# Reads an .ics file: events with one of your course names in their title become exams (exam, midterm,
# final), deadlines (homework, assignment, problem set, lab report, project, quiz, due...) or classes
# (timed events of up to 5 hours; not office hours). The rest is left out. Returns a summary for a popup.
function Import-IcsFile([string]$path) {
    if (-not $script:plus) { return '' }
    $texts = @()
    try {
        if ($path -match '\.zip$') {
            # a Google Calendar export: one .ics file per calendar inside
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
            try {
                foreach ($en in $zip.Entries) {
                    if ($en.FullName -notmatch '\.ics$' -or $en.Length -gt 20MB) { continue }
                    $rd = New-Object System.IO.StreamReader($en.Open(), [System.Text.Encoding]::UTF8)
                    try { $texts += $rd.ReadToEnd() } finally { $rd.Dispose() }
                }
            } finally { $zip.Dispose() }
        } else { $texts += [System.IO.File]::ReadAllText($path) }
    } catch { return "Could not read the file: $($_.Exception.Message)" }
    $texts = @($texts | Where-Object { $_.IndexOf('BEGIN:VCALENDAR') -ge 0 })
    if ($texts.Length -eq 0) { return 'This is not a calendar file (.ics).' }
    $events = New-Object 'System.Collections.Generic.List[IcsEvent]'
    try { foreach ($t in $texts) { $events.AddRange([Ics]::Parse($t)) } } catch { return "Could not read the calendar: $($_.Exception.Message)" }
    $subs = [string[]]@(@(Get-Subjects) + @(Get-ArchivedCourses | ForEach-Object { $_.Name }))
    # English and Turkish words (the file stays ASCII: dotless i and the umlauts are made with [char])
    $i0 = [char]0x131; $u0 = [char]0xFC; $o0 = [char]0xF6
    $examWords = "\b(exam|exams|midterm|mid-term|vize|s[i$i0]nav|b[u$u0]t[u$u0]nleme)\b"
    $dueWords = "homework|\bhw\b|assignment|problem set|pset|problem sheet|lab report|\breport\b|project|\bdue\b|deadline|submission|\bquiz\b|[o$o0]dev|\bproje|\brapor|teslim"
    $notClass = 'office hour|ofis saat'
    $have = @{}
    foreach ($c in $script:classes) { $have["$($c.Start.ToString('s'))|$($c.Course)"] = $true }
    $nClass = 0; $nExam = 0; $nDue = 0; $nSkip = 0
    $perCourse = @{}
    $exams = @(Get-Exams -All)
    $examsChanged = $false
    $cutPast = (Get-StudyDate (Get-Now)).AddDays(-120)
    foreach ($ev in $events) {
        if ($ev.End -lt $cutPast) { continue }
        $course = [Ics]::MatchCourse($ev.Summary, $subs)
        $title = ConvertTo-CleanText $ev.Summary
        $lower = $title.ToLowerInvariant()
        $isExam = ($lower -match $examWords) -or ($lower -match '\bfinal\b' -and -not ($lower -match $dueWords))
        if ($isExam -and $lower -match 'review|recitation|tutorial|office hour|session') { $isExam = $false }
        if (($isExam -or $lower -match $dueWords) -and -not $course) { $nSkip++; continue }   # not one of your courses
        if ($isExam) {
            $name = if ($lower -match 'midterm|mid-term|vize') { "$course midterm" } elseif ($lower -match '\bfinal\b') { "$course final" } else { "$course exam" }
            if ($name.Length -gt 40) { $name = $name.Substring(0, 40).Trim() }
            $day = $ev.Start.Date
            if ($day -lt (Get-StudyDate (Get-Now))) { continue }
            if (@($exams | Where-Object { $_.Date -eq $day -and ($_.Name -ceq $name -or ($course -and [Planner]::MatchCourse($_.Name, [string[]]@($course)) -ceq $course)) }).Length -gt 0) { continue }
            $exams += [pscustomobject]@{ Name = $name; Date = $day; CourseSet = [bool]$course; Course = $course; Hours = 0.0 }
            $examsChanged = $true
            $nExam++
            continue
        }
        if ($lower -match $dueWords) {
            if ($ev.Start.Date -lt (Get-StudyDate (Get-Now))) { continue }
            $due = if ($ev.AllDay) { $ev.Start.ToString('yyyy-MM-dd', $script:inv) } else { $ev.Start.ToString('s', $script:inv) }
            # "PHYS 331 - Problem Set 6 due" is "Problem Set 6" of PHYS331
            $pat = (([Planner]::Norm($course)).ToCharArray() | ForEach-Object { [regex]::Escape([string]$_) }) -join '[\s\-_]*'
            $short = [regex]::Replace($title, "(?i)\(?\b$pat\b\)?", ' ')
            $short = ($short -replace '\s+', ' ').Trim(' ', '-', ':', ',', '(', ')', '/')
            $s2 = $short -replace '(?i)^due\s*[:\-]\s*', ''
            $s3 = ($s2 -replace '(?i)[\s\-:,(]+due\b.*$', '').Trim()
            $short = if ($s3) { $s3 } elseif ($s2) { $s2 } else { $title }
            $before = $script:deadlines.Count
            $null = Add-Deadline ("{0}|{1}|{2}" -f $course, $short.Replace('|', '/'), $due)
            if ($script:deadlines.Count -gt $before) { $nDue++ }
            continue
        }
        if (-not $course -or $ev.AllDay -or ($ev.End - $ev.Start).TotalHours -gt 5 -or $ev.End -le $ev.Start -or $lower -match $notClass) { $nSkip++; continue }
        $k = "$($ev.Start.ToString('s'))|$course"
        if ($have.ContainsKey($k)) { continue }
        $have[$k] = $true
        $c = New-Object ClassInfo
        $c.Id = 'c' + $ev.Start.ToString('yyyyMMddHHmm', $script:inv) + '-' + [Planner]::Norm($course)
        $c.Start = $ev.Start; $c.End = $ev.End; $c.Course = $course; $c.Title = $title; $c.Where = ConvertTo-CleanText $ev.Where
        $script:classes.Add($c)
        $nClass++
        $slot = '{0} {1:HH:mm}' -f $ev.Start.ToString('ddd', $script:inv), $ev.Start
        if (-not $perCourse.ContainsKey($course)) { $perCourse[$course] = @{} }
        $perCourse[$course][$slot] = [int]$perCourse[$course][$slot] + 1
    }
    if ($nClass -gt 0) { Save-Classes }
    if ($examsChanged) { Save-Exams @($exams | Sort-Object Date) }
    $parts = @()
    if ($nClass -gt 0) { $parts += ("{0} classes" -f $nClass) }
    if ($nExam -gt 0) { $parts += ("{0} exam{1}" -f $nExam, $(if ($nExam -eq 1) { '' } else { 's' })) }
    if ($nDue -gt 0) { $parts += ("{0} deadline{1}" -f $nDue, $(if ($nDue -eq 1) { '' } else { 's' })) }
    $msg = if ($parts.Length -gt 0) { 'Added ' + ($parts -join ', ') + '.' } else { 'Nothing new was added.' }
    # each course's week: the slots that come back (a class moved once is left out), Monday first
    $dayOrder = @{ Mon = 0; Tue = 1; Wed = 2; Thu = 3; Fri = 4; Sat = 5; Sun = 6 }
    foreach ($k in @($perCourse.Keys | Sort-Object)) {
        $h = $perCourse[$k]
        $weekly = @($h.Keys | Where-Object { $h[$_] -ge 2 })
        if ($weekly.Length -eq 0) { $weekly = @($h.Keys) }
        $weekly = @($weekly | Sort-Object { $dayOrder[$_.Substring(0, 3)] }, { $_ })
        $msg += "`n{0}: {1}" -f $k, ((@($weekly) | Select-Object -First 5) -join ', ')
    }
    if ($nSkip -gt 0) { $msg += "`n{0} event{1} left out (no course of yours in the title)." -f $nSkip, $(if ($nSkip -eq 1) { '' } else { 's' }) }
    Write-Log ("Imported {0}: {1} classes, {2} exams, {3} deadlines, {4} left out" -f (Split-Path -Leaf $path), $nClass, $nExam, $nDue, $nSkip)
    return $msg
}

function Remove-CourseClasses([string]$course) {
    $now = Get-Now
    foreach ($c in @($script:classes)) { if ($c.Course -ceq $course -and $c.Start -gt $now) { $null = $script:classes.Remove($c) } }
    Save-Classes
}

# During a class: the focus timer waits (class time is counted apart), and no popups but this one.
function Invoke-ClassTick([datetime]$now) {
    if (-not $script:plus -or $script:mode -ne 'study') { return }
    if (-not $script:classOn -and $script:pausedUntil -and $script:pausedUntil -ne [DateTime]::MaxValue) {
        # after a restart in class: the pause that ends with the class is the class
        $c = Get-ClassAt $now
        if ($c -and $script:pausedUntil -eq $c.End) { $script:classOn = $c; Set-Segment 'class' $now; return }
    }
    if ($script:classOn -and $script:pausedUntil -ne $script:classOn.End) {
        # you resumed (or paused for another time) yourself: the rest of this class is up to you
        $script:classLeft[$script:classOn.Id] = $true
        $script:classOn = $null
        if ($script:segKind -eq 'class') { Set-Segment (Get-PhaseKind) $now }
        return
    }
    if ($script:classOn) {
        if ($script:classOn.Skipped -or $now -ge $script:classOn.End) { Stop-ClassTime $now }
        return
    }
    $c = Get-ClassAt $now
    if ($c -and $script:classLeft.ContainsKey($c.Id)) { $c = $null }
    if ($c -and -not (Test-PracticeOn) -and -not $script:pausedUntil -and -not $script:inactive) {
        Complete-Block $now
        $script:idleFrom = $null
        $script:classOn = $c
        $script:pauseStart = $now
        $script:pausedUntil = $c.End
        Set-Segment 'class' $now
        $what = if ($c.Course) { $c.Course } else { 'Class' }
        Send-Note ("{0} class until {1:HH:mm}" -f $what, $c.End) "The focus timer waits; class time is counted apart from your study time." 'info' 20 @("noclass:$($c.Id)|I'm not in class")
        return
    }
    # a class that ended while the laptop was off or asleep: ask once you are back (the same day)
    if ([bool](Get-Opt $script:cfg 'classReview' $true) -and -not $script:pausedUntil -and -not (Test-PracticeOn)) {
        $today = Get-StudyDate $now
        foreach ($x in $script:classes) {
            if ($x.Skipped -or $x.End -gt $now -or ($now - $x.End).TotalHours -gt 4 -or (Get-StudyDate $x.End) -ne $today -or $script:classLeft.ContainsKey($x.Id)) { continue }
            if (-not $script:classAsked.ContainsKey($x.Id)) { Request-ClassReview $x; break }
        }
    }
    if ($script:classReviewAt -and $now -ge $script:classReviewAt.At -and -not $script:pausedUntil -and -not (Test-PracticeOn)) {
        $x = $script:classReviewAt.Class
        $script:classReviewAt = $null
        Request-ClassReview $x -Again
    }
}

function Stop-ClassTime([datetime]$now) {
    $c = $script:classOn
    $script:classOn = $null
    $mine = ($script:pausedUntil -and $c -and $script:pausedUntil -eq $c.End)
    if ($mine) { $script:pausedUntil = $now }   # the tick starts the next block once you are at the laptop
    Set-Segment 'paused' $now
    if ($c -and -not $c.Skipped -and [bool](Get-Opt $script:cfg 'classReview' $true)) {
        # the next block waits for the answer (or for the popup to close by itself)
        if ($mine) { $script:pausedUntil = [DateTime]::MaxValue; $script:classHold = $true }
        Request-ClassReview $c
    }
}

# "PHYS331 class ended: review your notes for 20 min today?"
function Request-ClassReview($c, [switch]$Again) {
    if (-not [bool](Get-Opt $script:cfg 'classReview' $true)) { return }
    $script:classAsked[$c.Id] = $true
    $min = [int](Get-Opt $script:cfg 'classReviewMinutes' 20)
    if ($min -lt 5 -or $min -gt 120) { $min = 20 }
    $what = if ($c.Course) { "$($c.Course) class" } else { 'Class' }
    $title = if ($Again) { "Review the $what notes now?" } else { "$what ended" }
    $body = "Review your notes for $min min today? A review the same day keeps much more of the lecture."
    $buttons = @("classrev:now:$($c.Id)|Review now ($min min)")
    if (-not $Again) { $buttons += "classrev:later:$($c.Id)|In 2 hours" }
    $buttons += 'classrev:no|Not today'
    $buttons += '~classrev:closed'
    Send-Note $title $body 'info' 45 $buttons
}

function Invoke-ClassButton([string]$id) {
    $p = $id.Split([char[]]@(':'), 3)
    if ($p[0] -eq 'noclass') {
        $c = Find-Class $p[1]
        if ($c) { $c.Skipped = $true; Save-Classes }
        if ($script:classOn -and $c -and $script:classOn.Id -eq $c.Id) {
            $script:classOn = $null
            $script:pausedUntil = $null
            Restart-Schedule $true
        }
        Push-Ui
        return ''
    }
    if ($p[0] -eq 'classrev' -or $p[0] -eq '~classrev') {
        if ($script:classHold) {
            # the block after the class was waiting for this answer
            $script:classHold = $false
            if ($script:pausedUntil -eq [DateTime]::MaxValue) { $script:pausedUntil = Get-Now }
        }
        $c = if ($p.Length -gt 2) { Find-Class $p[2] } else { $null }
        if ($p[1] -eq 'now' -and $c) { Start-ReviewBlock $c }
        elseif ($p[1] -eq 'later' -and $c) { $script:classReviewAt = [pscustomobject]@{ At = (Get-Now).AddHours(2); Class = $c } }
        Push-Ui
        return ''
    }
    return ''
}

# A short focus block to go over the lecture notes: its course, the goal and "Lecture review" are set.
function Start-ReviewBlock($c) {
    $min = [int](Get-Opt $script:cfg 'classReviewMinutes' 20)
    if ($min -lt 5 -or $min -gt 120) { $min = 20 }
    if ($script:phase -eq 'focus' -and -not $script:pausedUntil) { Complete-Block (Get-Now) }
    $script:classOn = $null
    if ($c.Course -and (Get-Subjects) -ccontains $c.Course -and $c.Course -cne $script:subject) {
        Save-Setting 'subject' (ConvertTo-JsonString $c.Course) $script:cfg 'subject' $c.Course
        $script:subject = $c.Course
    }
    $script:pausedUntil = $null
    $script:nextBlockMode = 'review'
    $script:practiceMin = $min
    Start-Focus $true
    $key = Get-BlockKey $script:phaseStart
    Set-BlockField "$key|Review the notes of $($c.Start.ToString('ddd', $script:inv)) $($c.Start.ToString('HH:mm', $script:inv)) class" 'goal'
    Set-BlockField "$key|review" 'kind'
}

# ---------- the dashboard ----------
function Add-SemesterFields($st) {
    if (-not $script:plus) { return }
    $sem = Get-Semester
    $st.SemesterName = $sem.Name; $st.SemesterStart = $sem.Start; $st.SemesterEnd = $sem.End
    $arch = @(Get-ArchivedCourses)
    $st.ArchivedCourses = [string[]]@($arch | ForEach-Object { $_.Name })
    $st.ArchivedTerms = [string[]]@($arch | ForEach-Object { $_.Term })
    $st.Deadlines = $script:deadlines
    $st.Reviews = $script:reviews
    $st.Classes = $script:classes
    if ($script:classOn) { $st.ClassNow = [string]$script:classOn.Course; if (-not $st.ClassNow) { $st.ClassNow = 'Class' }; $st.ClassEnd = $script:classOn.End }
    $st.ClassReview = [bool](Get-Opt $script:cfg 'classReview' $true)
}
