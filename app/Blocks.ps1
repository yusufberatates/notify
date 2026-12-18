# Plus: what you did in each focus block (blocks.csv), flow blocks, exam practice and distractions.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- blocks.csv: one line per focus block ----------
# Day;Start;End;Course;Cycle;Goal;Done;Kind;Count;Note;Rating;Distractions
# Start is the block's id. Cycle: the cycle it ran (deep, pomodoro...), flow or practice.
# Done: yes / partly / no. Kind: problems, reading, review, lab, practice. Rating: 1-5.
$script:blockHeader = 'Day;Start;End;Course;Cycle;Goal;Done;Kind;Count;Note;Rating;Distractions'
$script:blockKinds = @('problems', 'reading', 'review', 'lab', 'practice')
# The records are BlockInfo objects (ui\Data.cs), so the dashboard gets the same list without copying.
# End is DateTime.MinValue while it is not known. blockLines keeps each record's line of blocks.csv.
$script:blocks = New-Object 'System.Collections.Generic.List[BlockInfo]'
$script:blockIndex = @{}
$script:blockLines = @{}
$script:runningBlock = $null
$script:blockMode = ''          # '' | flow | practice: the running (or last) focus block
$script:nextBlockMode = ''      # asked for the next block
$script:practiceMin = 0
$script:practiceEndedAt = $null
$script:distractSeen = $null    # a distracting app in front: since when
$script:distractAllowed = @{}   # "block|pattern" allowed with "It's for study"
$script:lastWarned = $null
$script:fakeForeground = $null  # tests: "process|title" of the window in front

# Titles (part of the window title) and programs (proc:name) that count as distracting.
# config.json "distractingApps" replaces this list; "distractionWarning": false turns the nudge off.
$script:distractDefaults = @('YouTube', 'Instagram', 'Netflix', 'Twitch', 'TikTok', 'Reddit', 'Facebook', 'WhatsApp', 'Discord',
    'Prime Video', 'Disney+', 'Twitter', '/ X', 'proc:steam', 'proc:steamwebhelper', 'proc:EpicGamesLauncher', 'proc:RiotClientServices',
    'proc:LeagueClient', 'proc:League of Legends', 'proc:RobloxPlayerBeta', 'proc:Minecraft.Windows', 'proc:cs2')

function Get-BlocksPath { return (Join-Path (Get-DataDir) 'blocks.csv') }

function Get-BlockKey([datetime]$t) { return $t.ToString('s', $script:inv) }

function New-BlockRecord([datetime]$start) {
    $r = New-Object BlockInfo
    $r.Start = $start
    $r.Key = Get-BlockKey $start
    $r.End = [datetime]::MinValue
    return $r
}

function Test-BlockEnded($r) { return ($r.End -ne [datetime]::MinValue) }

function Read-Blocks {
    $script:blocks = New-Object 'System.Collections.Generic.List[BlockInfo]'
    $script:blockIndex = @{}
    $script:blockLines = @{}
    $script:runningBlock = $null
    if (-not $script:plus) { return }
    $path = Get-BlocksPath
    if (-not (Test-Path $path)) { return }
    try {
        foreach ($line in [System.IO.File]::ReadAllLines($path, [System.Text.Encoding]::UTF8)) {
            if (-not $line -or $line.StartsWith('Day;')) { continue }
            $f = $line.Split(';')
            if ($f.Length -lt 12) { continue }
            $s = ConvertFrom-StateTime $f[1]
            if (-not $s) { continue }
            $r = New-BlockRecord $s
            if ($script:blockIndex.ContainsKey($r.Key)) { continue }
            $e = ConvertFrom-StateTime $f[2]
            if ($e) { $r.End = $e }
            $r.Course = $f[3]; $r.Cycle = $f[4]; $r.Goal = $f[5]; $r.Done = $f[6]; $r.Kind = $f[7]; $r.Note = $f[9]
            $r.Count = [int](ConvertTo-Number $f[8]); $r.Rating = [int](ConvertTo-Number $f[10]); $r.Distractions = [int](ConvertTo-Number $f[11])
            $script:blocks.Add($r)
            $script:blockIndex[$r.Key] = $r
            $script:blockLines[$r.Key] = $line
        }
    } catch { Write-Log "Could not read blocks.csv: $_" }
}

# A record says something if anything was noted, or it lasted a minute or more.
function Test-BlockWorthKeeping($r) {
    if ($r.Goal -or $r.Kind -or $r.Note -or $r.Count -gt 0 -or $r.Rating -gt 0 -or $r.Distractions -gt 0) { return $true }
    if (-not (Test-BlockEnded $r)) { return $true }
    return (($r.End - $r.Start).TotalSeconds -ge 60)
}

function ConvertTo-BlockLine($r) {
    $f = @((Get-DayKey $r.Start), $r.Key, $(if (Test-BlockEnded $r) { Format-StateTime $r.End } else { '' }), (ConvertTo-CleanText $r.Course), [string]$r.Cycle,
        (ConvertTo-CleanText $r.Goal), [string]$r.Done, [string]$r.Kind, $(if ($r.Count -gt 0) { [string]$r.Count } else { '' }),
        (ConvertTo-CleanText $r.Note), $(if ($r.Rating -gt 0) { [string]$r.Rating } else { '' }),
        $(if ($r.Distractions -gt 0) { [string]$r.Distractions } else { '' }))
    return ($f -join ';')
}

# Writes blocks.csv; $changed: the record that changed (all of them if none is given).
# A short block with nothing noted is dropped (a break right after a start, an app restart).
function Save-Blocks($changed = $null) {
    if (-not $script:plus) { return }
    $todo = if ($changed) { @($changed) } else { @($script:blocks) }
    foreach ($r in $todo) {
        if (Test-BlockWorthKeeping $r) { $script:blockLines[$r.Key] = ConvertTo-BlockLine $r; continue }
        $script:blockLines.Remove($r.Key)
        if (Test-BlockEnded $r) { $null = $script:blocks.Remove($r); $script:blockIndex.Remove($r.Key) }
    }
    $keys = [string[]]@($script:blockLines.Keys)
    [Array]::Sort($keys, [StringComparer]::Ordinal)
    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append($script:blockHeader).Append("`r`n")
    foreach ($k in $keys) { $null = $sb.Append($script:blockLines[$k]).Append("`r`n") }
    try { Write-TextAtomic (Get-BlocksPath) $sb.ToString() $true } catch { Write-Log "Could not save blocks.csv: $_" }
}

function Get-BlockRecord([string]$key, [switch]$Create) {
    if (-not $key) { return $null }
    if ($script:blockIndex.ContainsKey($key)) { return $script:blockIndex[$key] }
    if (-not $Create) { return $null }
    $t = ConvertFrom-StateTime $key
    if (-not $t) { return $null }
    $r = New-BlockRecord $t
    $script:blocks.Add($r)
    $script:blockIndex[$r.Key] = $r
    return $r
}

# ---------- the running block ----------
function Test-InFocusBlock {
    return ($script:plus -and $script:mode -eq 'study' -and $script:phase -eq 'focus' -and $script:phaseStart -and -not $script:pausedUntil -and -not $script:inactive)
}

function Get-RunningBlockKey { if (Test-InFocusBlock) { return (Get-BlockKey $script:phaseStart) }; return '' }

# The block to rate or log: the running one, else the last one today.
function Get-LogBlockKey {
    $k = Get-RunningBlockKey
    if ($k) { return $k }
    $from = [datetime]::ParseExact($script:today.Date, 'yyyy-MM-dd', $script:inv) + $script:dayStart
    $last = $null
    foreach ($r in $script:blocks) { if ($r.Start -ge $from -and (-not $last -or $r.Start -gt $last.Start)) { $last = $r } }
    if ($last) { return $last.Key }
    return ''
}

# Focus minutes per course between $a and $b; returns the course with the most ($null if none).
function Get-MainCourse([datetime]$a, [datetime]$b) {
    $per = @{}
    $todayFrom = [datetime]::ParseExact($script:today.Date, 'yyyy-MM-dd', $script:inv) + $script:dayStart
    if ($a -ge $todayFrom) { $pieces = @(Get-SegmentsToday | Where-Object { $_.Kind -eq 'focus' }) }
    else { $pieces = @($script:allSessions | Where-Object { $_.End -gt $a -and $_.Start -lt $b }) }   # an earlier day
    foreach ($sg in $pieces) {
        $s = if ($sg.Start -gt $a) { $sg.Start } else { $a }
        $e = if ($sg.End -lt $b) { $sg.End } else { $b }
        if ($e -le $s) { continue }
        $k = [string]$sg.Subject
        $per[$k] = [double]$per[$k] + ($e - $s).TotalMinutes
    }
    if ($per.Count -eq 0) { return $null }
    $best = $null; $bm = -1.0
    foreach ($k in @($per.Keys)) { if ([double]$per[$k] -gt $bm) { $bm = [double]$per[$k]; $best = [string]$k } }
    return $best
}

# A block starts: its record (course and cycle now; what you did comes later).
function Open-BlockRecord {
    if (-not $script:plus -or -not $script:phaseStart) { return }
    $r = Get-BlockRecord (Get-BlockKey $script:phaseStart) -Create
    $r.Course = [string]$script:subject
    $r.Cycle = if ($script:blockMode) { $script:blockMode } else { [string]$script:presetName }
    if ($script:blockMode -eq 'practice' -and -not $r.Kind) { $r.Kind = 'practice' }
    Save-Blocks $r
}

# The block ends (break, Win+L, pause, exit): when, and the course with the most of its time.
function Close-BlockRecord([datetime]$at) {
    if (-not $script:plus -or -not $script:phaseStart -or $script:mode -ne 'study' -or $script:phase -ne 'focus') { return }
    $key = Get-BlockKey $script:phaseStart
    $r = Get-BlockRecord $key
    if (-not $r) {
        # a block that started before Plus (or before blocks.csv): recorded when it ends
        if (($at - $script:phaseStart).TotalSeconds -lt 60) { return }
        $r = Get-BlockRecord $key -Create
        $r.Cycle = if ($script:blockMode) { $script:blockMode } else { [string]$script:presetName }
    }
    if ($at -lt $r.Start) { $at = $r.Start }
    $r.End = $at
    $main = Get-MainCourse $r.Start $at
    if ($null -ne $main) { $r.Course = $main }
    Save-Blocks $r
}

# A block you log later that has no record yet (focus time from the timeline): its end and course.
function Set-RecordFromTimeline($r) {
    $end = $null
    foreach ($s in @($script:allSessions | Where-Object { $_.End -gt $r.Start } | Sort-Object Start)) {
        if ($null -eq $end) { if ($s.Start -le $r.Start.AddSeconds(90)) { $end = $s.End; continue } else { break } }
        if (($s.Start - $end).TotalSeconds -le 90) { if ($s.End -gt $end) { $end = $s.End } } else { break }
    }
    if ($null -eq $end) { return }
    $r.End = $end
    $main = Get-MainCourse $r.Start $end
    if ($null -ne $main) { $r.Course = $main }
}

# ---------- what you note about a block: "key|value" (key "" = the running or last block) ----------
function Set-BlockField([string]$spec, [string]$field) {
    if (-not $script:plus) { return }
    $i = $spec.IndexOf('|')
    $key = if ($i -ge 0) { $spec.Substring(0, $i) } else { $spec }
    $v = if ($i -ge 0) { $spec.Substring($i + 1) } else { '' }
    if (-not $key) { $key = Get-LogBlockKey }
    $isNew = $key -and -not $script:blockIndex.ContainsKey($key)
    $r = Get-BlockRecord $key -Create
    if (-not $r) { return }
    if ($isNew -and $key -ne (Get-RunningBlockKey)) { Set-RecordFromTimeline $r }
    $n = 0
    switch ($field) {
        'goal' {
            $v = ConvertTo-CleanText $v
            if ($v.Length -gt 120) { $v = $v.Substring(0, 120).Trim() }
            if ($v -cne $r.Goal) { $r.Goal = $v; $r.Done = '' }
        }
        'note' {
            $v = ConvertTo-CleanText $v
            if ($v.Length -gt 200) { $v = $v.Substring(0, 200).Trim() }
            $r.Note = $v
        }
        'done' { if (@('', 'yes', 'partly', 'no') -contains $v) { $r.Done = $v } }
        'kind' { if ($v -eq '' -or $script:blockKinds -contains $v) { $r.Kind = $v } }
        'count' {
            if ($v.Trim() -eq '') { $r.Count = 0 }
            elseif ([int]::TryParse($v.Trim(), [ref]$n) -and $n -ge 0) { $r.Count = [Math]::Min($n, 9999) }
        }
        'rating' { if ([int]::TryParse($v, [ref]$n) -and $n -ge 0 -and $n -le 5) { $r.Rating = $n } }
        'distract' { if ([int]::TryParse($v, [ref]$n)) { $r.Distractions = [Math]::Max(0, [int]$r.Distractions + $n) } }
    }
    Save-Blocks $r
}

# Buttons of the break popup: "rate:4:<block>", "done:yes:<block>". Returns the new button text.
function Invoke-BlockButton([string]$id) {
    $parts = $id.Split([char[]]@(':'), 3)
    if ($parts.Length -lt 3) { return '' }
    $key = $parts[2]; $v = $parts[1]
    if ($parts[0] -eq 'rate') { Set-BlockField "$key|$v" 'rating'; Push-Ui; return ("{0} {1}" -f $script:chk, $v) }
    if ($parts[0] -eq 'done') {
        Set-BlockField "$key|$v" 'done'
        Push-Ui
        $word = switch ($v) { 'yes' { 'Finished' } 'partly' { 'Partly' } default { 'Not yet' } }
        return ("{0} {1}" -f $script:chk, $word)
    }
    return ''
}

# The block's lines and buttons for the break popup (Plus).
function Get-BlockReview([string]$key) {
    $r = Get-BlockRecord $key
    if (-not $r) { return $null }
    $lines = @()
    $buttons = @()
    for ($i = 1; $i -le 5; $i++) { $buttons += ('rate:{0}:{1}|{0}' -f $i, $key) }
    if ($r.Goal) {
        $lines += ("Goal: {0}. Finished?" -f $r.Goal)
        $buttons += ('done:yes:{0}|Finished' -f $key)
        $buttons += ('done:no:{0}|Not yet' -f $key)
    }
    $lines += 'Rate your focus: 1 = poor, 5 = great.'
    $buttons += ('log:{0}|Log it...' -f $key)
    return [pscustomobject]@{ Text = ($lines -join "`n"); Buttons = $buttons }
}

# ---------- the dashboard's view of the blocks ----------
function Add-BlockFields($st, [bool]$full) {
    if (-not $script:plus) { return }
    $run = Get-RunningBlockKey
    $r = if ($run) { Get-BlockRecord $run } else { $null }
    # the running flag of the records (the dashboard shows that block up to now)
    if ($script:runningBlock -and $script:runningBlock -ne $r) { $script:runningBlock.Running = $false }
    if ($r) { $r.Running = $true }
    $script:runningBlock = $r
    if ($run -and -not $script:awaySince) {
        $st.BlockKey = $run
        if ($r) { $st.CurGoal = [string]$r.Goal; $st.CurDistractions = [int]$r.Distractions }
        $st.BlockMode = [string]$script:blockMode
    }
    $st.LastBlockKey = Get-LogBlockKey
    $st.DistractWarn = [bool](Get-Opt $script:cfg 'distractionWarning' $true)
    if ($full) { $st.Blocks = $script:blocks }
}

# ---------- flow and exam practice ----------
function Test-PracticeOn { return ($script:blockMode -eq 'practice' -and $script:mode -eq 'study' -and $script:phase -eq 'focus' -and -not $script:pausedUntil) }

# How long the block runs: exam practice its time, flow up to 4 hours, otherwise the cycle's focus time.
function Get-FocusLength {
    if (($script:blockMode -eq 'practice' -or $script:blockMode -eq 'review') -and $script:practiceMin -gt 0) { return [double]$script:practiceMin }
    if ($script:blockMode -eq 'flow') { return 240.0 }
    return [double]$script:preset.focusMinutes
}

# How much of the block must be done for it to count (flow: 25 minutes).
function Get-BlockCountMin {
    if ($script:blockMode -eq 'flow') { return 25.0 }
    return 0.5 * (Get-FocusLength)
}

# Stand-up reminders of the block: none in exam practice, every 30 minutes in flow.
function Get-NudgeMinutes {
    if ($script:blockMode -eq 'practice' -or $script:blockMode -eq 'review') { return @() }
    if ($script:blockMode -eq 'flow') {
        if ([bool](Get-Opt $script:preset 'flow' $false)) { return @($script:preset.nudgeAtMinutes) }
        return @(30, 60, 90, 120, 150, 180, 210)
    }
    return @($script:preset.nudgeAtMinutes)
}

# Flow, as a cycle you can pick (also per course): added to the cycles if config.json has none called flow.
function Add-FlowPreset($c) {
    if (-not $script:plus -or -not $c.study -or -not $c.study.presets) { return }
    if ($c.study.presets.PSObject.Properties.Name -contains 'flow') { return }
    $flow = [pscustomobject]@{
        label = 'Flow - no fixed end, then a break of about 1/5'; focusMinutes = 240; breakMinutes = 10; longBreakEvery = 0
        nudgeAtMinutes = @(30, 60, 90, 120, 150, 180, 210); flow = $true
    }
    $c.study.presets | Add-Member -NotePropertyName 'flow' -NotePropertyValue $flow
}

# "Keep going" / "Start a flow block": the running block gets no fixed end, or a flow block starts now.
function Start-FlowNow {
    if (-not $script:plus -or $script:mode -ne 'study') { return }
    if ((Test-InFocusBlock) -and -not $script:awaySince) {
        if ($script:blockMode) { return }
        $script:blockMode = 'flow'
        $script:phaseEnd = $script:phaseStart.AddMinutes((Get-FocusLength))
        $elapsed = ((Get-Now) - $script:phaseStart).TotalMinutes
        foreach ($m in @(Get-NudgeMinutes)) { if ($null -ne $m -and [double]$m -le $elapsed) { $script:nudgesDone[[string]$m] = $true } }
        $r = Get-BlockRecord (Get-BlockKey $script:phaseStart) -Create
        $r.Cycle = 'flow'
        Save-Blocks $r
        return
    }
    Complete-Block (Get-Now)
    $script:pausedUntil = $null
    $script:nextBlockMode = 'flow'
    Start-Focus $true
}

# A timed mock exam: "minutes|course". No popups until it ends; time away doesn't end it.
function Start-Practice([string]$spec) {
    if (-not $script:plus -or $script:mode -ne 'study') { return }
    $p = $spec.Split('|')
    $min = 0
    if (-not [int]::TryParse($p[0], [ref]$min)) { return }
    $min = [Math]::Max(15, [Math]::Min(300, $min))
    $course = if ($p.Length -gt 1) { $p[1] } else { '' }
    if ($script:phase -eq 'focus' -and -not $script:pausedUntil) { Complete-Block (Get-Now) }
    if ($course -and (Get-Subjects) -ccontains $course -and $course -cne $script:subject) {
        Save-Setting 'subject' (ConvertTo-JsonString $course) $script:cfg 'subject' $course
        $script:subject = $course
    }
    $script:pausedUntil = $null
    $script:nextBlockMode = 'practice'
    $script:practiceMin = $min
    Start-Focus $true
}

# ---------- distracting apps ----------
function Find-Distraction([string]$fg) {
    if (-not $fg) { return '' }
    $i = $fg.IndexOf('|')
    if ($i -lt 0) { return '' }
    $proc = $fg.Substring(0, $i)
    $title = $fg.Substring($i + 1)
    $list = Get-Opt $script:cfg 'distractingApps' $null
    $pats = if ($null -eq $list) { $script:distractDefaults } else { @($list | ForEach-Object { [string]$_ } | Where-Object { $_ }) }
    foreach ($pat in $pats) {
        if ($pat.StartsWith('proc:')) { if ($proc -ieq $pat.Substring(5)) { return $pat } }
        elseif ($title.IndexOf($pat, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $pat }
    }
    return ''
}

# During focus: a distracting app in front for a minute counts as a distraction, with a nudge
# (again after 5 more minutes). Exam practice only counts it.
function Invoke-DistractionCheck([datetime]$now) {
    if (-not (Test-InFocusBlock) -or $script:awaySince -or -not [bool](Get-Opt $script:cfg 'distractionWarning' $true)) { $script:distractSeen = $null; return }
    $fg = if ($null -ne $script:fakeForeground) { [string]$script:fakeForeground } else { [NativeHelpers]::ForegroundApp() }
    $key = Get-RunningBlockKey
    $pat = Find-Distraction $fg
    if ($pat -and $script:distractAllowed.ContainsKey("$key|$pat")) { $pat = '' }
    if (-not $pat) { $script:distractSeen = $null; return }
    $seen = $script:distractSeen
    if (-not $seen -or $seen.Pattern -ne $pat -or $seen.Key -ne $key) {
        $script:distractSeen = [pscustomobject]@{ Pattern = $pat; Key = $key; Since = $now; WarnedAt = $null }
        return
    }
    $from = if ($seen.WarnedAt) { $seen.WarnedAt } else { $seen.Since }
    $wait = if ($seen.WarnedAt) { 300 } else { 60 }
    if (($now - $from).TotalSeconds -lt $wait) { return }
    $seen.WarnedAt = $now
    Set-BlockField "$key|1" 'distract'
    $script:lastWarned = [pscustomobject]@{ Key = $key; Pattern = $pat }
    if ($script:blockMode -eq 'practice') { return }
    $name = if ($pat.StartsWith('proc:')) { $pat.Substring(5) } else { $pat.Trim('/', ' ') }
    $back = if ($script:subject) { "Back to $($script:subject)?" } else { 'Back to work?' }
    Send-Note ("{0} during focus" -f $name) ("It has been in front for a minute, so it counts as a distraction.`n" + $back) 'nudge' 20 @('allowapp|It''s for study', 'breaknow|Take my break now')
}

# "It's for study": the app is fine for the rest of this block, and the distraction is taken back.
function Approve-DistractingApp {
    $w = $script:lastWarned
    if (-not $w) { return }
    $script:distractAllowed["$($w.Key)|$($w.Pattern)"] = $true
    Set-BlockField "$($w.Key)|-1" 'distract'
    $script:lastWarned = $null
    $script:distractSeen = $null
}
