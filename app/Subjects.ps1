# Subjects (courses), exams and the note.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- subjects, exams, note ----------
function Get-Subjects { return @(@($script:cfg.subjects) | Where-Object { $_ } | ForEach-Object { [string]$_ }) }

function Save-Subjects([string[]]$list) {
    $json = '[' + ((@($list) | ForEach-Object { ConvertTo-JsonString $_ }) -join ', ') + ']'
    Set-ConfigRaw 'subjects' $json
    Set-Prop $script:cfg 'subjects' @($list)
    Update-SubjectMenu   # the tray's Subject menu lists them too
}

# Plus: in the first minutes of a block, the block so far moves to the new course (see Test-BlockJustStarted).
function Set-Subject([string]$name) {
    if ($name -and (Get-Subjects) -notcontains $name) { return }
    if ($name -ceq $script:subject) { return }
    $early = $script:plus -and (Test-BlockJustStarted)
    Save-Setting 'subject' (ConvertTo-JsonString $name) $script:cfg 'subject' $name
    $script:subject = $name
    if ($early) { Switch-BlockCourse $name }
    elseif ($script:segKind -eq 'focus') { Set-Segment 'focus' (Get-Now) -Split }
}

function Add-Subject([string]$name) {
    $name = (ConvertTo-CleanText $name).Replace('|', '/')   # '|' separates the parts of a UI action
    if ($name.Length -gt 30) { $name = $name.Substring(0, 30).Trim() }
    if (-not $name) { return }
    $list = @(Get-Subjects)
    if ($list -contains $name) { Set-Subject ($list | Where-Object { $_ -eq $name } | Select-Object -First 1); return }
    if ($list.Length -ge 8) { return }
    Save-Subjects ([string[]]($list + $name))
    Set-Subject $name
}

function Remove-Subject([string]$name) {
    $list = @(Get-Subjects | Where-Object { $_ -cne $name })
    Save-Subjects ([string[]]$list)
    if ($script:subject -ceq $name) { Set-Subject '' }
}

# Subject names in the last 7 days of the timeline that are not in your list (a typo, a removed subject).
function Get-OldSubjects {
    $list = @(Get-Subjects)
    $seen = @{}
    # all of the timeline, so an old typo can still be merged weeks later
    if ($script:allSessions) { foreach ($ss in $script:allSessions) { $k = $ss.Subject; if ($k -and $list -cnotcontains $k) { $seen[$k] = $true } } }
    if ($script:segKind -eq 'focus' -and $script:segSubject -and $list -cnotcontains $script:segSubject) { $seen[$script:segSubject] = $true }
    return @($seen.Keys | Sort-Object)
}

# Changes a subject name everywhere, also in the whole timeline: "old|new". A name that is already
# in your list merges the two. An empty new name clears it (that time shows as no subject).
function Rename-Subject([string]$spec) {
    $i = ([string]$spec).IndexOf('|')
    if ($i -lt 1) { return }
    $old = $spec.Substring(0, $i)
    $new = (ConvertTo-CleanText $spec.Substring($i + 1)).Replace('|', '/')
    if ($new.Length -gt 30) { $new = $new.Substring(0, 30).Trim() }
    if ($old -ceq $new) { return }
    $list = @(Get-Subjects)
    $target = $new
    foreach ($s in $list) { if ($s -cne $old -and $s -eq $new) { $target = $s; break } }   # merge into an existing one
    $others = @($list | Where-Object { $_ -cne $old })
    if ($list -ccontains $old) {
        $newList = @()
        foreach ($s in $list) {
            if ($s -cne $old) { $newList += $s }
            elseif ($target -and $others -cnotcontains $target) { $newList += $target }   # renamed in place
        }
        Save-Subjects ([string[]]$newList)
    }
    if ($script:subject -ceq $old) {
        $script:subject = if ($target -and (Get-Subjects) -ccontains $target) { $target } else { '' }
        Save-Setting 'subject' (ConvertTo-JsonString $script:subject) $script:cfg 'subject' $script:subject
    }
    if ($script:segKind -eq 'focus' -and $script:segSubject -ceq $old) { $script:segSubject = $target; Save-OpenSegment -Force }
    $n = 0
    if (Test-Path $script:timelinePath) {
        $lines = [System.IO.File]::ReadAllLines($script:timelinePath)
        for ($j = 0; $j -lt $lines.Length; $j++) {
            $f = $lines[$j].Split(';')
            if ($f.Length -ge 5 -and $f[3] -eq 'focus' -and $f[4] -ceq $old) {
                $lines[$j] = ($f[0..3] -join ';') + $(if ($target) { ';' + $target } else { '' })
                $n++
            }
        }
        if ($n -gt 0) { Write-TextAtomic $script:timelinePath (($lines -join "`r`n") + "`r`n") }
    }
    Import-TimelineData
    if ($script:plus) { Rename-CourseLinks $old $target }
    Write-Log ("Subject renamed: '{0}' -> '{1}' ({2} timeline lines)" -f $old, $target, $n)
}

function Get-Exams([switch]$All) {
    $today = Get-StudyDate (Get-Now)
    $list = @()
    foreach ($e in @($script:cfg.exams)) {
        if (-not $e -or -not $e.name -or -not $e.date) { continue }
        $k = ConvertTo-DayKey ([string]$e.date)
        if (-not $k) { continue }
        $d = [datetime]::ParseExact($k, 'yyyy-MM-dd', $script:inv)
        if (-not $All -and $d -lt $today) { continue }
        # Plus: the course it counts ("" = none; no "course" = found by the name) and the hours to study for it
        $hasCourse = ($e.PSObject.Properties.Name -contains 'course') -and $null -ne $e.course
        $hours = ConvertTo-SettingNumber (Get-Opt $e 'hours' 0)
        if ($null -eq $hours -or [double]::IsNaN($hours) -or $hours -lt 0 -or $hours -gt 500) { $hours = 0.0 }
        $list += [pscustomobject]@{ Name = [string]$e.name; Date = $d; CourseSet = [bool]$hasCourse; Course = $(if ($hasCourse) { [string]$e.course } else { '' }); Hours = [double]$hours }
    }
    return @($list | Sort-Object Date)
}

# (Lite writes back the Plus fields too, so a config that both use keeps them.)
function Save-Exams($list) {
    $list = @($list)
    $items = @(); $objs = @()
    foreach ($x in $list) {
        $date = $x.Date.ToString('yyyy-MM-dd', $script:inv)
        $json = '{ "name": ' + (ConvertTo-JsonString $x.Name) + ', "date": "' + $date + '"'
        $o = [pscustomobject]@{ name = $x.Name; date = $date }
        if ($x.PSObject.Properties.Name -contains 'CourseSet' -and $x.CourseSet) {
            $json += ', "course": ' + (ConvertTo-JsonString ([string]$x.Course))
            $o | Add-Member -NotePropertyName course -NotePropertyValue ([string]$x.Course)
        }
        if ($x.PSObject.Properties.Name -contains 'Hours' -and [double]$x.Hours -gt 0) {
            $json += ', "hours": ' + ([double]$x.Hours).ToString('0.##', $script:inv)
            $o | Add-Member -NotePropertyName hours -NotePropertyValue ([double]$x.Hours)
        }
        $items += $json + ' }'
        $objs += $o
    }
    Set-ConfigRaw 'exams' ('[' + ($items -join ', ') + ']')
    Set-Prop $script:cfg 'exams' @($objs)
}

# $spec is "name|yyyy-MM-dd" (the dashboard has already checked the date).
function Add-Exam([string]$spec) {
    $p = $spec.Split('|')
    if ($p.Length -ne 2) { return }
    $name = ConvertTo-CleanText $p[0]
    if ($name.Length -gt 40) { $name = $name.Substring(0, 40).Trim() }
    $k = ConvertTo-DayKey $p[1]
    if (-not $name -or -not $k) { return }
    $cut = (Get-StudyDate (Get-Now)).AddDays(-30)
    $list = @(Get-Exams -All | Where-Object { $_.Date -ge $cut })
    $list += [pscustomobject]@{ Name = $name; Date = [datetime]::ParseExact($k, 'yyyy-MM-dd', $script:inv); CourseSet = $false; Course = ''; Hours = 0.0 }
    Save-Exams @($list | Sort-Object Date | Select-Object -First 20)
}

function Remove-Exam([string]$spec) {
    $p = $spec.Split('|')
    if ($p.Length -ne 2) { return }
    $done = $false
    $list = @()
    foreach ($e in @(Get-Exams -All)) {
        if (-not $done -and $e.Name -ceq $p[0] -and $e.Date.ToString('yyyy-MM-dd', $script:inv) -eq $p[1]) { $done = $true; continue }
        $list += $e
    }
    Save-Exams $list
}

# note.txt: line 1 = study day it was written, line 2 = the note, line 3 = day it was shown.
function Read-Note {
    $script:noteText = ''; $script:noteDate = ''; $script:noteShownFor = ''
    if (-not (Test-Path $script:notePath)) { return }
    try {
        $l = @([System.IO.File]::ReadAllLines($script:notePath, [System.Text.Encoding]::UTF8))
        if ($l.Length -ge 2) { $script:noteDate = $l[0].Trim(); $script:noteText = $l[1].Trim() }
        if ($l.Length -ge 3) { $script:noteShownFor = $l[2].Trim() }
    } catch { Write-Log "Could not read note.txt: $_" }
}

function Write-NoteFile {
    Write-TextAtomic $script:notePath ("{0}`r`n{1}`r`n{2}`r`n" -f $script:noteDate, $script:noteText, $script:noteShownFor)
}

function Save-Note([string]$text) {
    $text = ($text -replace '\s+', ' ').Trim()
    if ($text.Length -gt 200) { $text = $text.Substring(0, 200) }
    if ($text -ceq $script:noteText) { return }
    $script:noteText = $text
    $script:noteDate = $script:today.Date
    $script:noteShownFor = ''
    try { Write-NoteFile } catch { Write-Log "Could not save note.txt: $_" }
}

# The note written on an earlier study day, once, for the first focus popup of the day that you
# are there to see (not one at 04:00 while you sleep with the laptop on).
function Get-NoteForToday {
    if ((Get-IdleSeconds) -ge 120) { return '' }
    if ($script:noteText -and $script:noteDate -and $script:noteDate -lt $script:today.Date -and $script:noteShownFor -ne $script:today.Date) {
        $script:noteShownFor = $script:today.Date
        try { Write-NoteFile } catch {}
        return $script:noteText
    }
    return ''
}
