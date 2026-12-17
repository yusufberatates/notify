# Reading and checking config.json; cycles; water reminder.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- config ----------
# The wind-down window runs from the wind-down time to the start of the next study day.
# It must be 30 min to 12 h long, so a time like 04:00 can't make the reminder repeat all day.
function Test-WindDownTime([TimeSpan]$wd, [TimeSpan]$dayStart) {
    $len = ($dayStart - $wd).TotalMinutes
    if ($len -le 0) { $len += 1440 }
    return ($len -ge 30 -and $len -le 720)
}

function Read-TimeSetting($errors, [string]$label, $value, [string]$default) {
    if ($null -eq $value) { $value = $default }
    try { return (ConvertTo-Time ([string]$value)) }
    catch { $null = $errors.Add("$label must be a time like 22:30 (it is '$value')"); return (ConvertTo-Time $default) }
}

# A JSON number, or a number in quotes like "5". Anything else ("5 min", true, a list) is $null.
function ConvertTo-SettingNumber($v) {
    if ($v -is [int] -or $v -is [long] -or $v -is [double] -or $v -is [decimal] -or $v -is [single]) { return [double]$v }
    if ($v -is [string]) {
        $n = 0.0
        if ([double]::TryParse($v.Trim(), [System.Globalization.NumberStyles]::Float, $script:inv, [ref]$n)) { return $n }
    }
    return $null
}

# A typo in a number ("5 min") would otherwise pass the reload and then stop every reminder at the first tick.
function Test-NumberSetting($errors, [string]$label, $obj, [string]$name, [double]$min, [double]$max, [switch]$Required) {
    $has = $obj -and ($obj.PSObject.Properties.Name -contains $name) -and $null -ne $obj.$name
    if (-not $has) {
        if ($Required) { $null = $errors.Add("$label is missing") }
        return
    }
    $n = ConvertTo-SettingNumber $obj.$name
    if ($null -eq $n -or [double]::IsNaN($n) -or $n -lt $min -or $n -gt $max) {
        $null = $errors.Add([string]::Format($script:inv, "{0} must be a number from {1} to {2} (it is '{3}')", $label, $min, $max, $obj.$name))
    }
}

# "false" in quotes counts as true in PowerShell, so switches must be real true/false.
function Test-BoolSetting($errors, [string]$label, $obj, [string]$name) {
    if (-not $obj -or -not ($obj.PSObject.Properties.Name -contains $name)) { return }
    $v = $obj.$name
    if ($null -ne $v -and -not ($v -is [bool])) { $null = $errors.Add("$label must be true or false, without quotes (it is '$v')") }
}

# Reads and checks config.json. If anything is wrong it throws a message that names the setting,
# and the settings in use stay as they were (nothing is half applied).
function Read-Config {
    $text = [System.IO.File]::ReadAllText($script:configPath, [System.Text.Encoding]::UTF8)
    try { $c = $text | ConvertFrom-Json } catch { throw "config.json is not valid JSON: $($_.Exception.Message)" }
    $errors = New-Object System.Collections.ArrayList

    $mode = [string](Get-Opt $c 'mode' 'study')
    if (@('study', 'intervals') -notcontains $mode) { $null = $errors.Add("mode must be ""study"" or ""intervals"" (it is '$mode')") }
    $dayStart = Read-TimeSetting $errors 'dayStartsAt' (Get-Opt $c 'dayStartsAt' $null) '04:00'

    $windDown = $null
    if ($c.bedtime) {
        $windDown = Read-TimeSetting $errors 'bedtime.windDownTime' (Get-Opt $c.bedtime 'windDownTime' $null) '22:30'
        if (-not (Test-WindDownTime $windDown $dayStart)) {
            $null = $errors.Add(("bedtime.windDownTime must be between 30 min and 12 h before the day starts at {0:hh\:mm}" -f $dayStart))
        }
    }
    $activeStart = $null; $activeEnd = $null
    if ($c.activeHours) {
        $activeStart = Read-TimeSetting $errors 'activeHours.start' (Get-Opt $c.activeHours 'start' $null) '08:00'
        $activeEnd = Read-TimeSetting $errors 'activeHours.end' (Get-Opt $c.activeHours 'end' $null) '23:30'
    }

    $theme = [string](Get-Opt $c 'theme' 'auto')
    if (@('auto', 'dark', 'light') -notcontains $theme) { $null = $errors.Add("theme must be ""auto"", ""dark"" or ""light"" (it is '$theme')") }
    $style = [string](Get-Opt $c 'notifyStyle' 'popup')
    if (@('popup', 'toast') -notcontains $style) { $null = $errors.Add("notifyStyle must be ""popup"" or ""toast"" (it is '$style')") }
    Test-NumberSetting $errors 'popupSeconds' $c 'popupSeconds' 3 600
    Test-NumberSetting $errors 'awayBreakMinutes' $c 'awayBreakMinutes' 1 60
    Test-NumberSetting $errors 'idleCountsAsAwayMinutes' $c 'idleCountsAsAwayMinutes' 0 600
    Test-NumberSetting $errors 'idleCheckInMinutes' $c 'idleCheckInMinutes' 0 600
    Test-NumberSetting $errors 'idleAwayAfterHours' $c 'idleAwayAfterHours' 0 48
    Test-NumberSetting $errors 'focusGoalMinutes' $c 'focusGoalMinutes' 1 1440
    Test-NumberSetting $errors 'weeklyGoalMinutes' $c 'weeklyGoalMinutes' 1 10080
    Test-NumberSetting $errors 'miniTimerX' $c 'miniTimerX' -100000 100000
    Test-NumberSetting $errors 'miniTimerY' $c 'miniTimerY' -100000 100000
    Test-BoolSetting $errors 'miniTimerShow' $c 'miniTimerShow'
    Test-BoolSetting $errors 'miniTimerHideInFullscreen' $c 'miniTimerHideInFullscreen'
    if ($c.water) {
        Test-NumberSetting $errors 'water.goalGlasses' $c.water 'goalGlasses' 1 60
        Test-NumberSetting $errors 'water.glassMl' $c.water 'glassMl' 10 2000
        Test-BoolSetting $errors 'water.stopAtWindDown' $c.water 'stopAtWindDown'
    }
    if ($c.bedtime) {
        Test-NumberSetting $errors 'bedtime.repeatMinutes' $c.bedtime 'repeatMinutes' 0 240
        Test-BoolSetting $errors 'bedtime.windDownEnabled' $c.bedtime 'windDownEnabled'
    }
    if ($c.activeHours) { Test-BoolSetting $errors 'activeHours.enabled' $c.activeHours 'enabled' }
    if ($c.study) {
        Test-NumberSetting $errors 'study.snoozeMinutes' $c.study 'snoozeMinutes' 1 60
        Test-NumberSetting $errors 'study.maxSnoozes' $c.study 'maxSnoozes' 0 20
    }

    if (-not $c.study -or -not $c.study.presets -or @($c.study.presets.PSObject.Properties).Length -eq 0) {
        $null = $errors.Add('study.presets must contain at least one cycle')
    } else {
        foreach ($pp in $c.study.presets.PSObject.Properties) {
            $pr = $pp.Value
            $pn = "study.presets.$($pp.Name)"
            Test-NumberSetting $errors "$pn.focusMinutes" $pr 'focusMinutes' 1 600 -Required
            Test-NumberSetting $errors "$pn.breakMinutes" $pr 'breakMinutes' 1 240 -Required
            Test-NumberSetting $errors "$pn.longBreakEvery" $pr 'longBreakEvery' 0 20
            $every = ConvertTo-SettingNumber (Get-Opt $pr 'longBreakEvery' 0)
            if ($every -gt 0) { Test-NumberSetting $errors "$pn.longBreakMinutes" $pr 'longBreakMinutes' 1 600 -Required }
            foreach ($m in @(Get-Opt $pr 'nudgeAtMinutes' @())) {
                if ($null -eq $m) { continue }
                $mn = ConvertTo-SettingNumber $m
                if ($null -eq $mn -or $mn -lt 1 -or $mn -gt 600) { $null = $errors.Add("$pn.nudgeAtMinutes must hold numbers from 1 to 600 (it has '$m')") }
            }
        }
    }
    foreach ($r in @($c.intervals)) {
        if ($null -eq $r) { continue }
        $rn = "intervals '$($r.id)'"
        Test-BoolSetting $errors "$rn enabled" $r 'enabled'
        Test-BoolSetting $errors "$rn resetOnIdle" $r 'resetOnIdle'
        if ($r.enabled -eq $true) { Test-NumberSetting $errors "$rn everyMinutes" $r 'everyMinutes' 1 1440 -Required }
    }
    if ($errors.Count -gt 0) { throw ("config.json has a problem:`n- " + ($errors -join "`n- ")) }

    Add-FlowPreset $c    # Plus: Flow is one of the cycles
    $script:cfg = $c
    $script:mode = $mode
    $script:dayStart = $dayStart
    $script:windDown = $windDown
    $script:activeStart = $activeStart
    $script:activeEnd = $activeEnd
    $script:study = $c.study
    $script:reminders = @($c.intervals | Where-Object { $_ -and $_.enabled })
    [Theme]::Mode = [string](Get-Opt $c 'theme' 'auto')
    Select-Preset (Get-Opt $c 'preset' 'deep')
    $script:subject = [string](Get-Opt $c 'subject' '')
    if ($script:subject -and (Get-Subjects) -notcontains $script:subject) { $script:subject = '' }
}

function Select-Preset([string]$name) {
    $p = $script:study.presets.$name
    if (-not $p) {
        $name = @($script:study.presets.PSObject.Properties.Name)[0]
        $p = $script:study.presets.$name
    }
    $script:presetName = $name
    $script:preset = $p
}

function Get-PresetShort([string]$key) {
    $pr = $script:study.presets.$key
    if (-not $pr) { return $key }
    if ([bool](Get-Opt $pr 'flow' $false)) { return 'Flow' }
    $name = ([string]$pr.label -split ' - ')[0].Trim()
    return ("{0} {1}/{2}" -f $name, $pr.focusMinutes, $pr.breakMinutes)
}

function Get-WaterGoal { return [int](Get-Opt $script:cfg.water 'goalGlasses' 12) }
function Get-WaterText { return ("{0}/{1}" -f $script:today.WaterGlasses, (Get-WaterGoal)) }

# Water reminder in study mode: uses the "water" entry of "intervals" (title, message, everyMinutes).
# The timer restarts whenever a glass is logged (popup button, tray menu, dashboard).
function Get-WaterReminder { return (@($script:cfg.intervals | Where-Object { $_.id -eq 'water' -and $_.enabled }) | Select-Object -First 1) }

function Reset-WaterReminder([datetime]$from) {
    $r = Get-WaterReminder
    if ($r -and [double]$r.everyMinutes -gt 0) { $script:waterNext = $from.AddMinutes([double]$r.everyMinutes) } else { $script:waterNext = $null }
}

# When due during a break, it waits until 10 minutes into the next focus block,
# so it doesn't arrive right after the break or focus popup.
function Get-WaterDue {
    $t = $script:waterNext
    $settle = $script:phaseStart.AddMinutes(10)
    if ($script:phase -eq 'focus' -and $t -lt $settle) { $t = $settle }
    return $t
}

function Invoke-WaterTick([datetime]$now) {
    if ($script:mode -ne 'study' -or $script:phase -ne 'focus') { return }
    if (Test-PracticeOn) { return }    # exam practice: no popups (it comes in the next block)
    if (-not $script:waterNext) { Reset-WaterReminder $now; return }
    if ($now -lt (Get-WaterDue)) { return }
    if (($now - $script:lastNoteAt).TotalSeconds -lt 60) { return }   # don't stack on another popup
    if (Test-WaterQuiet $now) { Reset-WaterReminder $now; return }    # no water reminders after wind-down
    $r = Get-WaterReminder
    if (-not $r) { $script:waterNext = $null; return }
    if ([int]$script:today.WaterGlasses -lt (Get-WaterGoal)) {
        $body = [string]$r.message + "`n" + ("Water today: {0} of {1} glasses." -f $script:today.WaterGlasses, (Get-WaterGoal))
        Send-Note ([string]$r.title) $body 'water' 0 @('water|Drank a glass', 'ok|Later')
    }
    Reset-WaterReminder $now
}
