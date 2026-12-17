# Study Tracker - study time per course, plus silent study and health reminders for long laptop days.
# Tray app with a dashboard, a floating timer, and silent popups that still show in Do Not Disturb.
# Settings: config.json. Daily stats: stats.csv. Timeline of each day: timeline.csv.
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

param(
    [switch]$NoRun,          # only load the functions (used for testing)
    [switch]$Restart,        # after an update: the running copy closes (saving where it was), then this one takes over
    [string]$ConfigPath,
    [string]$StatsPath
)

$ErrorActionPreference = 'Stop'
if (-not $ConfigPath) { $ConfigPath = Join-Path $PSScriptRoot 'config.json' }
if (-not $StatsPath)  { $StatsPath  = Join-Path $PSScriptRoot 'stats.csv' }
$script:configPath   = $ConfigPath
$script:statsPath    = $StatsPath
$script:timelinePath = Join-Path (Split-Path -Parent $StatsPath) 'timeline.csv'
$script:openPath     = Join-Path (Split-Path -Parent $StatsPath) 'timeline.open'
$script:notePath     = Join-Path (Split-Path -Parent $StatsPath) 'note.txt'
$script:statePath    = Join-Path (Split-Path -Parent $StatsPath) 'state.txt'
$script:logPath      = if ($NoRun) { Join-Path (Split-Path -Parent $StatsPath) 'test.log' } else { Join-Path $PSScriptRoot 'HealthReminders.log' }

$script:lastLogMsg = $null
$script:logRepeats = 0

# The same message again (an error that repeats every tick) is counted instead of written each time.
function Write-Log([string]$msg) {
    if ($msg -eq $script:lastLogMsg) { $script:logRepeats++; return }
    $lines = @()
    if ($script:logRepeats -gt 0) { $lines += ("{0:yyyy-MM-dd HH:mm:ss}  (previous message repeated {1} more times)" -f (Get-Date), $script:logRepeats) }
    $lines += ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $msg)
    $script:lastLogMsg = $msg
    $script:logRepeats = 0
    try { Add-Content -Path $script:logPath -Value $lines -Encoding UTF8 } catch {}
}

# A log over 1 MB is moved aside at start (only the latest old log is kept).
function Limit-LogSize {
    try {
        if ((Test-Path $script:logPath) -and (Get-Item $script:logPath).Length -gt 1MB) {
            $old = [System.IO.Path]::ChangeExtension($script:logPath, '.old.log')
            Move-Item -Path $script:logPath -Destination $old -Force
        }
    } catch {}
}

# ---------- single instance ----------
if (-not $NoRun) {
    $createdNew = $false
    $script:mutex = New-Object System.Threading.Mutex($true, 'Local\HealthRemindersSilent', [ref]$createdNew)
    if (-not $createdNew) {
        if (-not $Restart) { exit }
        # Ask the running copy to close. It notices within one tick (15 s at most) and saves its state first.
        $ev = $null
        try { $ev = New-Object System.Threading.EventWaitHandle($false, [System.Threading.EventResetMode]::AutoReset, 'Local\HealthRemindersSilentExit') } catch {}
        if ($ev) { $null = $ev.Set() }
        $got = $false
        try { $got = $script:mutex.WaitOne(45000) }
        catch {
            # the old copy ended without releasing it: the mutex is ours anyway
            $x = $_.Exception
            while ($x) { if ($x -is [System.Threading.AbandonedMutexException]) { $got = $true }; $x = $x.InnerException }
        }
        if (-not $got) {
            if ($ev) { $null = $ev.Reset() }    # so the old copy doesn't close later with nothing to replace it
            Write-Log 'Restart: the running copy did not close within 45 s, so it keeps running'
            exit
        }
        if ($ev) { $ev.Dispose() }
    }
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
if (-not ('DashPainter' -as [type])) {
    try {
        Add-Type -Path (Join-Path $PSScriptRoot 'HealthReminders.cs') -ReferencedAssemblies System.Windows.Forms, System.Drawing -IgnoreWarnings
    } catch {
        Write-Log "Could not compile HealthReminders.cs: $_"
        throw
    }
}
[NativeHelpers]::MakeDpiAware()
[System.Windows.Forms.Application]::EnableVisualStyles()

# ---------- constants and state ----------
$script:inv  = [System.Globalization.CultureInfo]::InvariantCulture
$script:utf8 = New-Object System.Text.UTF8Encoding $false
$script:chk  = [string][char]0x2713
$script:dot  = [string][char]0x00B7

$script:fakeNow  = $null      # tests set a fake clock
$script:fakeAway = $null      # tests set away on/off
$script:fakeIdle = $null      # tests set seconds since the last keyboard/mouse input
$script:dryRun   = $false     # tests record notes instead of showing them
$script:sent     = New-Object System.Collections.ArrayList

$script:tray = $null; $script:cycleMenu = $null; $script:bedMenu = $null; $script:waterItem = $null; $script:miniItem = $null
$script:appIcon = $null; $script:trayKey = ''
$script:pausedUntil = $null
$script:pauseStart  = $null
$script:awaySince   = $null
$script:inactive    = $false
$script:lastTick    = Get-Date
$script:bedNext     = $null
$script:bedSilenced = $false
$script:waterNext   = $null
$script:lastNoteAt  = [datetime]::MinValue
$script:statsDirty  = $false
$script:statsSavedAt = Get-Date
$script:cycle = 0
$script:phase = 'focus'
$script:isLongBreak = $false
$script:history = @{}
$script:segKind = $null
$script:segStart = $null
$script:segSubject = ''
$script:openSavedKey = ''
$script:openSavedAt = [datetime]::MinValue
$script:todaySegments = New-Object System.Collections.Generic.List[object]
$script:todayWater = New-Object System.Collections.Generic.List[datetime]
$script:recentSubjects = @{}   # day -> @{ subject -> focus minutes }, last 7 study days
$script:stopTimes = @{}        # day -> end of the last focus or break segment
$script:allSessions = $null    # every focus piece of the timeline (List[StudySession]), for the Courses page
$script:subject = ''
$script:windDown = $null; $script:activeStart = $null; $script:activeEnd = $null
$script:timer = $null
$script:trayTextLast = ''
$script:subjectMenu = $null
$script:noteShownFor = ''
$script:noteText = ''
$script:noteDate = ''
$script:blockCounted = $false
$script:breakStart = $null
$script:phaseStart = $null
$script:phaseEnd = $null
$script:nudgesDone = @{}
$script:snoozesUsed = 0
# idle check-in: a stretch without keyboard/mouse input that is not Win+L or sleep
$script:idleFrom = $null
$script:idleTally = @{}
$script:idleSnap = $null
$script:idlePending = $null
$script:lastRemoval = $null   # for Undo after "I wasn't studying" / "I was studying"
$script:blockLostMin = 0.0    # minutes taken out of the running block ("I wasn't studying" for part of it)
$script:todayBlockTimes = New-Object System.Collections.Generic.List[datetime]   # when today's blocks counted
$script:restoredOpenEnd = $null
$script:stateSavedKey = ''
$script:stateSavedAt = [datetime]::MinValue
$script:exitEvent = $null
$script:undoItem = $null

# ---------- small helpers ----------
function Get-Now { if ($script:fakeNow) { return $script:fakeNow }; return (Get-Date) }

function Get-Opt($obj, [string]$name, $default) {
    if ($obj -and ($obj.PSObject.Properties.Name -contains $name) -and $null -ne $obj.$name) { return $obj.$name }
    return $default
}

function Set-Prop($obj, [string]$name, $value) {
    if ($obj.PSObject.Properties.Name -contains $name) { $obj.$name = $value }
    else { $obj | Add-Member -NotePropertyName $name -NotePropertyValue $value }
}

function ConvertTo-Time([string]$hhmm) {
    $t = [TimeSpan]::Zero
    $ok = [TimeSpan]::TryParseExact(([string]$hhmm).Trim(), [string[]]@('h\:mm', 'hh\:mm'), $script:inv, [ref]$t)
    if (-not $ok -or $t.TotalHours -ge 24) { throw "'$hhmm' is not a time like 22:30" }
    return $t
}

function Format-Time([TimeSpan]$t) { return ('{0:00}:{1:00}' -f $t.Hours, $t.Minutes) }

function Format-Blocks([int]$n) { if ($n -eq 1) { return '1 block' }; return "$n blocks" }

function Format-Duration([double]$minutes) {
    $m = [int][Math]::Round($minutes)
    if ($m -lt 60) { return "$m min" }
    return ("{0} h {1:00} min" -f [int][Math]::Floor($m / 60), ($m % 60))
}

# Writes a file through a temporary file and an atomic replace, so an interrupted write
# (shutdown, battery dying) never leaves a half-written file. $backup keeps the previous version.
function Write-TextAtomic([string]$path, [string]$text, [bool]$bom = $false, [string]$backup = '') {
    $enc = if ($bom) { New-Object System.Text.UTF8Encoding $true } else { $script:utf8 }
    $tmp = $path + '.tmp'
    [System.IO.File]::WriteAllText($tmp, $text, $enc)
    try {
        if (Test-Path -LiteralPath $path) {
            if ($backup) { [System.IO.File]::Replace($tmp, $path, $backup) }
            else { [System.IO.File]::Replace($tmp, $path, [NullString]::Value) }
        } else { [System.IO.File]::Move($tmp, $path) }
    } catch {
        try { [System.IO.File]::Delete($tmp) } catch {}
        throw
    }
}

# Small JSON scanner, so a value (string, number, array or object) can be replaced in config.json
# while the rest of the file stays exactly as you wrote it.
function Skip-JsonString([string]$t, [int]$i) {
    $i++
    while ($i -lt $t.Length) {
        $c = $t[$i]
        if ($c -eq [char]'\') { $i += 2; continue }
        if ($c -eq [char]'"') { return $i + 1 }
        $i++
    }
    return $t.Length
}

function Skip-JsonValue([string]$t, [int]$i) {
    if ($i -ge $t.Length) { return $i }
    $c = $t[$i]
    if ($c -eq [char]'"') { return (Skip-JsonString $t $i) }
    if ($c -eq [char]'[' -or $c -eq [char]'{') {
        $depth = 0
        while ($i -lt $t.Length) {
            $c = $t[$i]
            if ($c -eq [char]'"') { $i = Skip-JsonString $t $i; continue }
            if ($c -eq [char]'[' -or $c -eq [char]'{') { $depth++ }
            elseif ($c -eq [char]']' -or $c -eq [char]'}') { $depth--; if ($depth -eq 0) { return $i + 1 } }
            $i++
        }
        return $t.Length
    }
    while ($i -lt $t.Length -and (',}]').IndexOf($t[$i]) -lt 0 -and -not [char]::IsWhiteSpace($t[$i])) { $i++ }
    return $i
}

# Returns @(start, length) of the value of the first property named $key, or $null.
function Find-JsonValue([string]$t, [string]$key) {
    $i = 0
    while ($i -lt $t.Length) {
        if ($t[$i] -eq [char]'"') {
            $end = Skip-JsonString $t $i
            $j = $end
            while ($j -lt $t.Length -and [char]::IsWhiteSpace($t[$j])) { $j++ }
            if ($j -lt $t.Length -and $t[$j] -eq [char]':' -and ($t.Substring($i + 1, [Math]::Max(0, $end - $i - 2)) -ceq $key)) {
                $j++
                while ($j -lt $t.Length -and [char]::IsWhiteSpace($t[$j])) { $j++ }
                return @($j, ((Skip-JsonValue $t $j) - $j))
            }
            $i = $end
            continue
        }
        $i++
    }
    return $null
}

# Rewrites one value in config.json in place, keeping the rest of the file as you wrote it.
# A setting that is missing is added at the top.
function Set-ConfigRaw([string]$key, [string]$jsonValue) {
    $text = [System.IO.File]::ReadAllText($script:configPath, [System.Text.Encoding]::UTF8)
    $pos = Find-JsonValue $text $key
    if ($pos) {
        $new = $text.Substring(0, $pos[0]) + $jsonValue + $text.Substring($pos[0] + $pos[1])
    } else {
        $i = $text.IndexOf('{')
        if ($i -lt 0) { throw 'config.json is not a JSON object' }
        $nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }   # keep the file's own line endings
        $new = $text.Substring(0, $i + 1) + $nl + "  `"$key`": $jsonValue," + $text.Substring($i + 1)
    }
    Write-TextAtomic $script:configPath $new
}

function Set-ConfigValue([string]$key, [string]$jsonValue) { Set-ConfigRaw $key $jsonValue }

function ConvertTo-JsonString([string]$s) {
    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append('"')
    foreach ($ch in $s.ToCharArray()) {
        $code = [int]$ch
        if ($ch -eq [char]'"') { $null = $sb.Append('\"') }
        elseif ($ch -eq [char]'\') { $null = $sb.Append('\\') }
        elseif ($code -lt 32 -or $code -gt 126) { $null = $sb.Append(('\u{0:x4}' -f $code)) }
        else { $null = $sb.Append($ch) }
    }
    $null = $sb.Append('"')
    return $sb.ToString()
}

function Save-Setting([string]$key, [string]$json, $obj, [string]$prop, $value) {
    try { Set-ConfigValue $key $json } catch { Write-Log "Could not save $key : $_" }
    Set-Prop $obj $prop $value
}

# ---------- notifications ----------
function Show-SilentToast([string]$title, [string]$body) {
    $null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
    $null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
    $t = [System.Security.SecurityElement]::Escape($title)
    $b = [System.Security.SecurityElement]::Escape($body)
    $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
    $xml.LoadXml("<toast><visual><binding template=`"ToastGeneric`"><text>$t</text><text>$b</text></binding></visual><audio silent=`"true`"/></toast>")
    $toast = [Windows.UI.Notifications.ToastNotification]::new($xml)
    $toast.Tag = 'health'; $toast.Group = 'reminders'
    $toast.ExpirationTime = [DateTimeOffset]::Now.AddMinutes(15)
    $appId = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
    [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId).Show($toast)
}

# kind: focus | break | nudge | night | info.  buttons: "id|Label" strings.
function Send-Note([string]$title, [string]$body, [string]$kind = 'info', [int]$seconds = 0, [string[]]$buttons = @()) {
    if ($seconds -le 0) { $seconds = [int](Get-Opt $script:cfg 'popupSeconds' 25) }
    $script:lastNoteAt = Get-Now
    if ($script:dryRun) {
        $null = $script:sent.Add([pscustomobject]@{ Time = (Get-Now); Kind = $kind; Title = $title; Body = $body; Buttons = ($buttons -join ', ') })
        return
    }
    $style = Get-Opt $script:cfg 'notifyStyle' 'popup'
    # Windows toasts can't carry the app's buttons, so a question or an Undo always uses the app's popup.
    $needsAnswer = @($buttons | Where-Object { $_ -like '~*' -or $_ -like 'undoremove*' }).Length -gt 0
    try {
        if ($style -eq 'toast' -and -not $needsAnswer) { Show-SilentToast $title $body }
        else { $null = [QuietPopup]::Pop($title, $body, $seconds, $kind, [string[]]$buttons) }
    } catch {
        Write-Log "Notify failed ($style): $_"
        try { $null = [QuietPopup]::Pop($title, $body, $seconds, $kind, [string[]]$buttons) } catch { Write-Log "Popup failed: $_" }
    }
}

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

# ---------- daily stats (stats.csv, ';' separated so Excel opens it in columns) ----------
# A study day starts at dayStartsAt (04:00), so studying after midnight counts for the evening before.
function Get-StudyDate([datetime]$dt) { return ($dt - $script:dayStart).Date }
function Get-DayKey([datetime]$dt) { return (Get-StudyDate $dt).ToString('yyyy-MM-dd', $script:inv) }

function Get-NextDayStart([datetime]$now) {
    $c = $now.Date + $script:dayStart
    if ($c -le $now) { $c = $c.AddDays(1) }
    return $c
}

function ConvertTo-DayKey([string]$s) {
    $d = [datetime]::MinValue
    $formats = [string[]]@('yyyy-MM-dd', 'yyyy-M-d', 'dd.MM.yyyy', 'd.M.yyyy', 'dd/MM/yyyy', 'd/M/yyyy')
    if ([datetime]::TryParseExact(([string]$s).Trim(), $formats, $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$d)) {
        return $d.ToString('yyyy-MM-dd', $script:inv)
    }
    return $null
}

function ConvertTo-Number([string]$s) {
    $v = 0.0
    if ([double]::TryParse(([string]$s).Trim().Replace(',', '.'), [System.Globalization.NumberStyles]::Float, $script:inv, [ref]$v)) { return $v }
    return 0.0
}

# Reads stats.csv into a table keyed by yyyy-MM-dd. Dates that Excel rewrote (05.12.2026) are accepted.
function Import-StatsFile([string]$path) {
    $h = @{}
    foreach ($row in @(Import-Csv -Path $path -Delimiter ';' -Encoding UTF8)) {
        if (-not $row -or -not $row.Date) { continue }
        $key = ConvertTo-DayKey $row.Date
        if (-not $key) { continue }
        $h[$key] = [pscustomobject]@{
            Date         = $key
            FocusMinutes = ConvertTo-Number $row.FocusMinutes
            FocusBlocks  = [int](ConvertTo-Number $row.FocusBlocks)
            WaterGlasses = [int](ConvertTo-Number $row.WaterGlasses)
        }
    }
    return $h
}

# If stats.csv can't be read, a copy of it is kept and stats.csv.bak is used, so the next save
# never overwrites your history with an empty table.
function Read-Stats {
    $script:history = @{}
    if (Test-Path $script:statsPath) {
        $h = $null
        try { $h = Import-StatsFile $script:statsPath } catch { Write-Log "Could not read stats: $_" }
        $unreadable = ($null -eq $h) -or ($h.Count -eq 0 -and (Get-Item $script:statsPath).Length -gt 60)
        if ($unreadable) {
            $keep = Join-Path (Split-Path -Parent $script:statsPath) ("stats.unreadable-{0:yyyyMMdd-HHmmss}.csv" -f (Get-Date))
            try { Copy-Item $script:statsPath $keep -ErrorAction Stop; Write-Log "stats.csv could not be read; it was kept as $keep" } catch {}
            $h = @{}
            $bak = $script:statsPath + '.bak'
            if (Test-Path $bak) {
                try { $h = Import-StatsFile $bak; Write-Log 'Loaded stats.csv.bak instead' } catch { $h = @{} }
            }
        }
        $script:history = $h
    }
    New-TodayRow (Get-DayKey (Get-Now))
}

function New-TodayRow([string]$key) {
    $old = $script:history[$key]
    $script:today = [pscustomobject]@{
        Date         = $key
        FocusMinutes = if ($old) { [double]$old.FocusMinutes } else { 0.0 }
        FocusBlocks  = if ($old) { [int]$old.FocusBlocks } else { 0 }
        WaterGlasses = if ($old) { [int]$old.WaterGlasses } else { 0 }
    }
}

function Save-Stats {
    $script:history[$script:today.Date] = [pscustomobject]@{
        Date         = $script:today.Date
        FocusMinutes = [double]$script:today.FocusMinutes
        FocusBlocks  = [int]$script:today.FocusBlocks
        WaterGlasses = [int]$script:today.WaterGlasses
    }
    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append("`"Date`";`"FocusMinutes`";`"FocusBlocks`";`"WaterGlasses`"`r`n")
    foreach ($key in @($script:history.Keys | Sort-Object)) {
        $r = $script:history[$key]
        $null = $sb.Append(("`"{0}`";`"{1}`";`"{2}`";`"{3}`"`r`n" -f $key, [int][Math]::Round([double]$r.FocusMinutes), [int]$r.FocusBlocks, [int]$r.WaterGlasses))
    }
    try {
        Write-TextAtomic $script:statsPath $sb.ToString() $true ($script:statsPath + '.bak')
        $script:statsDirty = $false
    } catch { Write-Log "Could not save stats (is stats.csv open in another program?): $_" }
    $script:statsSavedAt = Get-Now
}

# Excel locks the file it opens and, with Turkish settings, rewrites the dates when you save.
# So it gets a read-only copy, and the app keeps writing stats.csv.
function Open-StatsCopy {
    Save-Stats
    if (-not (Test-Path $script:statsPath)) { return }
    $dir = [System.IO.Path]::GetTempPath()
    $dest = Join-Path $dir 'Study Tracker stats (copy).csv'
    try {
        if (Test-Path $dest) { Set-ItemProperty -Path $dest -Name IsReadOnly -Value $false; Remove-Item $dest -Force -ErrorAction Stop }
    } catch { $dest = Join-Path $dir ("Study Tracker stats (copy {0:HHmmss}).csv" -f (Get-Date)) }
    Copy-Item $script:statsPath $dest -Force
    Set-ItemProperty -Path $dest -Name IsReadOnly -Value $true
    Start-Process $dest
}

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
            $subject = if ($f.Length -ge 4 -and $f[0] -eq 'focus') { $f[3] } else { '' }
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
        $subject = if ($script:segKind -eq 'focus') { [string]$script:segSubject } else { '' }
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
    $script:segSubject = if ($kind -eq 'focus') { [string]$script:subject } else { '' }
    Save-OpenSegment -Force
}

function Get-PhaseKind {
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
    if ($script:mode -ne 'study' -or $script:phase -ne 'focus' -or $script:blockCounted -or -not $script:phaseStart) { return }
    if ($script:pausedUntil -or $script:inactive) { return }   # nothing was running
    if ((Get-BlockWorked $workedUntil) -ge 0.5 * [double]$script:preset.focusMinutes) { Add-Block $workedUntil }
}

# Signing out, shutting down or Exit: a block that was at least half done counts, like one you leave with Win+L.
# (Not used when an update takes over: then the block simply goes on.)
function Complete-BlockOnClose {
    if ($script:mode -ne 'study') { return }
    $until = if ($script:awaySince) { [datetime]$script:awaySince } else { Get-Now }
    Complete-Block $until
}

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
    $idle = Get-IdleSeconds
    if ($idle -ge 120) {
        if (-not $script:idleFrom) {
            $script:idleFrom = $now.AddSeconds(-$idle)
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
function Add-StudyTime([string]$spec) {
    $r = ConvertFrom-RangeSpec $spec
    if (-not $r) { return }
    $from = $r.From; $to = $r.To; $now = Get-Now
    $added = ($to - $from).TotalMinutes - (Get-FocusMinutesIn @(Get-SegmentsToday) $from $to)
    if ($added -lt 1) { return }
    Close-Segment $now
    $before = if (Test-Path $script:timelinePath) { [System.IO.File]::ReadAllText($script:timelinePath) } else { '' }
    try { Set-TimelineRange $from $to 'focus' $script:subject } catch { Write-Log "Could not rewrite the timeline: $_"; Set-Segment (Get-PhaseKind) $now; return }
    $what = "Added {0} of focus" -f (Format-Duration $added)
    $script:lastRemoval = New-UndoRecord $before (-$added) 0 ('added {0} of focus' -f (Format-Duration $added))
    $script:today.FocusMinutes = [double]$script:today.FocusMinutes + $added
    if ($script:idlePending -and $script:idlePending.From -lt $to -and $script:idlePending.To -gt $from) { $script:idlePending = $null }
    Import-TimelineData
    Set-Segment (Get-PhaseKind) $now
    Save-Stats
    Update-Menus
    Push-Ui
    $subj = if ($script:subject) { " ($($script:subject))" } else { '' }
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
    Set-Segment (Get-PhaseKind) $now
    Import-TimelineData
    Save-Stats
    Update-Menus
    Push-Ui
}

# ---------- study mode: focus / break cycle ----------
function Get-BlockPosition {
    $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
    if ($every -le 0) { return '' }
    return (" {0} of {1}" -f ((($script:cycle - 1) % $every) + 1), $every)
}

function Start-Focus([bool]$announce) {
    $now = Get-Now
    # The set moves on only after a block that counted (finished, or half done before an early end).
    if ($script:cycle -le 0 -or $script:blockCounted) { $script:cycle++ }
    $script:phase = 'focus'
    $script:phaseStart = $now
    $script:phaseEnd = $now.AddMinutes([double]$script:preset.focusMinutes)
    $script:nudgesDone = @{}
    $script:snoozesUsed = 0
    $script:blockCounted = $false
    $script:blockLostMin = 0.0
    Set-Segment 'focus' $now -Split
    if ($announce) {
        $title = "Focus block{0} - {1} min" -f (Get-BlockPosition), $script:preset.focusMinutes
        if ($script:subject) { $title += " - " + $script:subject }
        $body = [string]$script:study.focusMessage
        $note = Get-NoteForToday
        if ($note) { $body = "Start with: $note`n" + $body }
        Send-Note $title $body 'focus' 15
    }
}

function Start-Break([bool]$natural) {
    $now = Get-Now
    # a block that ran to its end counts, unless "I wasn't studying" took more than half of it out
    $worked = Get-BlockWorked $now
    if (-not $script:blockCounted -and (($natural -and $script:blockLostMin -le 0) -or $worked -ge 0.5 * [double]$script:preset.focusMinutes)) { Add-Block }

    $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
    $isLong = ($every -gt 0 -and ($script:cycle % $every) -eq 0 -and $script:blockCounted)
    $len = if ($isLong) { [double]$script:preset.longBreakMinutes } else { [double]$script:preset.breakMinutes }
    $script:phase = 'break'
    $script:isLongBreak = $isLong
    $script:breakStart = $now
    $script:phaseEnd = $now.AddMinutes($len)
    Set-Segment 'break' $now

    $buttons = @()
    if ($natural -and $script:snoozesUsed -lt [int](Get-Opt $script:study 'maxSnoozes' 2)) {
        $buttons += ('snooze|Finish my thought (+{0} min)' -f (Get-Opt $script:study 'snoozeMinutes' 5))
    }
    $buttons += 'startbreak|Start break'
    $buttons += 'water|Drank a glass'
    $water = "Water today: {0} of {1} glasses." -f $script:today.WaterGlasses, (Get-WaterGoal)
    if ($isLong) {
        $body = $script:study.longBreakMessage + "`n" + ("Today so far: {0} of focus. {1}" -f (Format-Duration $script:today.FocusMinutes), $water)
        Send-Note ("Long break - {0} min" -f $len) $body 'break' 90 $buttons
    } else {
        Send-Note ("Break - {0} min" -f $len) ($script:study.breakMessage + "`n" + $water) 'break' 60 $buttons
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
    $script:phaseEnd = $script:phaseEnd.AddMinutes([double](Get-Opt $script:study 'snoozeMinutes' 5))
}

function Invoke-StudyTick([datetime]$now) {
    if ($script:phase -eq 'focus') {
        $elapsed = ($now - $script:phaseStart).TotalMinutes
        foreach ($m in @($script:preset.nudgeAtMinutes)) {
            if ($null -eq $m) { continue }
            $key = [string]$m
            if ($elapsed -ge [double]$m -and $now -lt $script:phaseEnd -and -not $script:nudgesDone.ContainsKey($key)) {
                $script:nudgesDone[$key] = $true
                Send-Note $script:study.nudgeTitle $script:study.nudgeMessage 'nudge' 25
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

# ---------- bedtime wind-down ----------
function Test-BedtimeOn { $b = $script:cfg.bedtime; return [bool]($b -and (Get-Opt $b 'windDownEnabled' $false)) }

function Test-NightWindow([datetime]$now) {
    $wd = $script:windDown
    if ($null -eq $wd) { return $false }
    $t = $now.TimeOfDay
    if ($wd -ge $script:dayStart) { return ($t -ge $wd -or $t -lt $script:dayStart) }
    return ($t -ge $wd -and $t -lt $script:dayStart)
}

# Water reminders stop at the wind-down time, so you aren't told to drink right before bed.
function Test-WaterQuiet([datetime]$at) {
    return ((Test-BedtimeOn) -and [bool](Get-Opt $script:cfg.water 'stopAtWindDown' $true) -and (Test-NightWindow $at))
}

function Get-TodaySummary {
    return ("Today: {0} of focus, {1}, water {2}." -f (Format-Duration $script:today.FocusMinutes), (Format-Blocks $script:today.FocusBlocks), (Get-WaterText))
}

# A bedtime popup still on screen in the morning (popups wait for you) is closed when the night is over.
function Clear-NightPopup {
    if ($script:dryRun) { return }
    try { [QuietPopup]::DismissKind('night') } catch {}
}

function Invoke-BedtimeTick([datetime]$now) {
    $b = $script:cfg.bedtime
    if (-not (Test-NightWindow $now)) { Clear-NightPopup; return }
    if (-not (Test-BedtimeOn)) { return }
    if ($script:bedSilenced) { return }
    if ($script:bedNext -and $now -lt $script:bedNext) { return }
    $repeat = [double](Get-Opt $b 'repeatMinutes' 0)
    $title = if (-not $script:bedNext) { [string]$b.title } else { "Still studying? It's {0:HH:mm}" -f $now }
    $buttons = @('stopnow|Stopping now')
    if ($repeat -gt 0) { $buttons += ('bedsnooze|Remind me in {0} min' -f $repeat); $buttons += 'notonight|Not tonight' }
    $buttons += 'note|Write tomorrow''s note'
    Send-Note $title ([string]$b.message + "`n" + (Get-TodaySummary)) 'night' 120 $buttons
    if ($repeat -gt 0) { $script:bedNext = $now.AddMinutes($repeat) } else { $script:bedSilenced = $true }
}

function Stop-ForTonight {
    $script:bedSilenced = $true
    $script:pauseStart = Get-Now
    $script:pausedUntil = Get-NextDayStart (Get-Now)
    Set-Segment 'paused' (Get-Now)
    Save-Stats
    Push-Ui
    Send-Note 'Good night' ("Reminders are paused until tomorrow.`n" + (Get-TodaySummary)) 'night' 10
}

# A bedtime button clicked after the night is over (a popup left on screen until morning) changes nothing,
# so "Stopping now" at 07:30 can't pause the whole day.
function Test-BedtimeClickValid {
    if (Test-NightWindow (Get-Now)) { return $true }
    Send-Note 'That was last night''s reminder' 'Nothing was paused. Your reminders go on as usual.' 'info' 8
    return $false
}

# Buttons on popups call this. Return text to relabel the button (popup stays), or '' to close it.
# Ids starting with ~ are the default answer, sent when a popup closes without a click.
function Invoke-PopupButton([string]$id) {
    try {
        switch ($id) {
            'water'      { Add-Water 1; return ("{0} {1} today" -f $script:chk, (Get-WaterText)) }
            'snooze'     { Invoke-Snooze; return '' }
            'startbreak' { Restart-BreakIfLate; return '' }
            'stopnow'    { if (Test-BedtimeClickValid) { Stop-ForTonight }; return '' }
            'notonight'  { if (Test-BedtimeClickValid) { $script:bedSilenced = $true; Push-Ui }; return '' }
            'note'       { Show-Dashboard; [Dashboard]::FocusNote(); return '' }
            'idleyes'    { $script:idlePending = $null; return '' }
            '~idleyes'   { $script:idlePending = $null; return '' }
            'idleno'     { Convert-IdleToAway; return '' }
            'undoremove' { Undo-StudyRemoval; return '' }
            '~idleno'    { Convert-IdleToAway; return '' }
        }
    } catch { Write-Log ("Popup button '{0}' failed: {1}" -f $id, $_) }
    return ''   # ok, bedsnooze (the next reminder is already scheduled)
}

# ---------- main tick (every 15 seconds, sooner when a phase ends) ----------
function Invoke-Safe([string]$what, [scriptblock]$code) {
    try { & $code } catch { Write-Log ("{0} failed: {1} (line {2})" -f $what, $_, $_.InvocationInfo.ScriptLineNumber) }
}

function Invoke-Tick {
    # Another copy of the app (an update) asked this one to close cleanly.
    if ($script:exitEvent -and $script:exitEvent.WaitOne(0)) { Write-Log 'Closing (asked to by a new start)'; Exit-App -Handover; return }
    try { Invoke-TickCore }
    catch { Write-Log ("Tick error: {0} (line {1})" -f $_, $_.InvocationInfo.ScriptLineNumber) }
    Save-OpenSegment
}

function Invoke-TickCore {
    $now = Get-Now
    $gap = ($now - $script:lastTick).TotalMinutes
    if ($gap -gt 2 -and -not $script:awaySince) {            # the PC was asleep
        $script:awaySince = $script:lastTick
        Set-Segment 'away' $script:lastTick
        $script:idleFrom = $null
    }
    $script:lastTick = $now
    Update-Day $now

    if (Test-Away) {
        if (-not $script:awaySince) { $script:awaySince = $now; Set-Segment 'away' $now }
        $script:idleFrom = $null     # away time is handled as a break, not asked about
        Push-Ui
        return
    }
    $awayMin = 0; $leftAt = $null
    if ($script:awaySince) {
        $leftAt = $script:awaySince; $awayMin = ($now - $leftAt).TotalMinutes; $script:awaySince = $null
        Set-Segment (Get-PhaseKind) $now
    }

    Invoke-Safe 'Idle check-in' { Update-IdleStretch $now }
    Invoke-Safe 'Bedtime reminder' { Invoke-BedtimeTick $now }

    if ($script:pausedUntil) {
        if ($now -lt $script:pausedUntil) { Push-Ui; return }
        # The pause is over, but start the next block only once you are back at the laptop
        # (after "Stopping now" the pause ends at 04:00, while you are asleep).
        if ((Get-IdleSeconds) -ge 120) { Push-Ui; return }
        $script:pausedUntil = $null
        Restart-Schedule $true
        Push-Ui
        return
    }
    if (-not (Test-ActiveHours $now)) {
        if (-not $script:inactive) { $script:inactive = $true; Set-Segment 'off' $now }
        Push-Ui
        return
    }
    if ($script:inactive) { $script:inactive = $false; Restart-Schedule $true; Push-Ui; return }

    if ($awayMin -ge [double](Get-Opt $script:cfg 'awayBreakMinutes' 5)) {
        Invoke-Return $awayMin $leftAt
    } elseif ($script:mode -eq 'study' -and $script:phase -eq 'focus' -and $awayMin -eq 0) {
        $add = [Math]::Min($gap, 0.5)
        $script:today.FocusMinutes = [double]$script:today.FocusMinutes + $add
        if ($script:idleFrom) { Add-IdleTally 'Focus' $script:today.Date $add }
        $script:statsDirty = $true
    }

    if ($script:mode -eq 'study') {
        Invoke-StudyTick $now
        Invoke-Safe 'Water reminder' { Invoke-WaterTick $now }
    } else { Invoke-IntervalTick $now }

    if ($script:statsDirty -and ($now - $script:statsSavedAt).TotalMinutes -ge 2) { Save-Stats }
    Push-Ui
}

# The next tick comes right when the current block, break, nudge or pause ends,
# so the timer never sits at 00:00 waiting for the 15-second tick.
function Get-NextTickMs {
    $now = Get-Now
    $ms = 15000.0
    $targets = @()
    if ($script:mode -eq 'study' -and -not $script:awaySince -and -not $script:inactive) {
        if ($script:pausedUntil) {
            if ($script:pausedUntil -ne [DateTime]::MaxValue) { $targets += $script:pausedUntil }
        } elseif ($script:phaseEnd) {
            $targets += $script:phaseEnd
            if ($script:phase -eq 'focus' -and $script:nudgesDone) {
                foreach ($m in @($script:preset.nudgeAtMinutes)) {
                    if ($null -ne $m -and -not $script:nudgesDone.ContainsKey([string]$m)) { $targets += $script:phaseStart.AddMinutes([double]$m) }
                }
            }
        }
    }
    foreach ($t in $targets) {
        $d = ($t - $now).TotalMilliseconds + 300
        if ($d -gt 0 -and $d -lt $ms) { $ms = $d }
    }
    return [int][Math]::Max(1000, [Math]::Min(15000, $ms))
}

function Set-NextTick {
    if (-not $script:timer) { return }
    $ms = Get-NextTickMs
    if ($script:timer.Interval -ne $ms) { $script:timer.Interval = $ms }
}

# ---------- subjects, exams, note ----------
function Get-Subjects { return @(@($script:cfg.subjects) | Where-Object { $_ } | ForEach-Object { [string]$_ }) }

function Save-Subjects([string[]]$list) {
    $json = '[' + ((@($list) | ForEach-Object { ConvertTo-JsonString $_ }) -join ', ') + ']'
    Set-ConfigRaw 'subjects' $json
    Set-Prop $script:cfg 'subjects' @($list)
    Update-SubjectMenu   # the tray's Subject menu lists them too
}

function Set-Subject([string]$name) {
    if ($name -and (Get-Subjects) -notcontains $name) { return }
    if ($name -ceq $script:subject) { return }
    Save-Setting 'subject' (ConvertTo-JsonString $name) $script:cfg 'subject' $name
    $script:subject = $name
    if ($script:segKind -eq 'focus') { Set-Segment 'focus' (Get-Now) -Split }
}

function Add-Subject([string]$name) {
    $name = ConvertTo-CleanText $name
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
    $new = ConvertTo-CleanText $spec.Substring($i + 1)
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
        $list += [pscustomobject]@{ Name = [string]$e.name; Date = $d }
    }
    return @($list | Sort-Object Date)
}

function Save-Exams($list) {
    $list = @($list)
    $items = @($list | ForEach-Object { '{ "name": ' + (ConvertTo-JsonString $_.Name) + ', "date": "' + $_.Date.ToString('yyyy-MM-dd', $script:inv) + '" }' })
    Set-ConfigRaw 'exams' ('[' + ($items -join ', ') + ']')
    Set-Prop $script:cfg 'exams' @($list | ForEach-Object { [pscustomobject]@{ name = $_.Name; date = $_.Date.ToString('yyyy-MM-dd', $script:inv) } })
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
    $list += [pscustomobject]@{ Name = $name; Date = [datetime]::ParseExact($k, 'yyyy-MM-dd', $script:inv) }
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

# ---------- state across restarts (state.txt) ----------
# The schedule is saved when it changes and once a minute, so an update, a crash or a Windows restart
# doesn't lose a pause, the block you are in or "Not tonight".
function Format-StateTime($t) { if ($t) { return ([datetime]$t).ToString('s', $script:inv) }; return '' }

function ConvertFrom-StateTime([string]$s) {
    $t = [datetime]::MinValue
    if ($s -and [datetime]::TryParseExact($s, 's', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$t)) { return $t }
    return $null
}

function Get-StateText {
    $pu = if ($script:pausedUntil -eq [DateTime]::MaxValue) { 'max' } else { Format-StateTime $script:pausedUntil }
    $b = { param($v) if ($v) { '1' } else { '0' } }
    return (@(
        "day=$($script:today.Date)"
        "mode=$($script:mode)"
        "preset=$($script:presetName)"
        "cycle=$([int]$script:cycle)"
        "phase=$($script:phase)"
        "phaseStart=$(Format-StateTime $script:phaseStart)"
        "phaseEnd=$(Format-StateTime $script:phaseEnd)"
        "breakStart=$(Format-StateTime $script:breakStart)"
        "isLongBreak=$(& $b $script:isLongBreak)"
        "blockCounted=$(& $b $script:blockCounted)"
        "blockLost=$(([double]$script:blockLostMin).ToString('0.###', $script:inv))"
        "snoozes=$([int]$script:snoozesUsed)"
        "nudges=$((@($script:nudgesDone.Keys) | Sort-Object) -join ',')"
        "pausedUntil=$pu"
        "pauseStart=$(Format-StateTime $script:pauseStart)"
        "bedSilenced=$(& $b $script:bedSilenced)"
        "bedNext=$(Format-StateTime $script:bedNext)"
        "waterNext=$(Format-StateTime $script:waterNext)"
    ) -join "`r`n")
}

function Save-AppState([switch]$Force) {
    if (-not $script:today -or -not $script:cfg) { return }
    $now = Get-Now
    $text = Get-StateText
    if (-not $Force -and $text -ceq $script:stateSavedKey -and [Math]::Abs(($now - $script:stateSavedAt).TotalSeconds) -lt 60) { return }
    try {
        Write-TextAtomic $script:statePath ("saved=" + $now.ToString('s', $script:inv) + "`r`n" + $text + "`r`n")
        $script:stateSavedKey = $text
        $script:stateSavedAt = $now
    } catch {}
}

# At start: a pause that has not ended stays, and on the same study day the block or break goes on.
# The time the app was closed counts like time away: a short restart changes nothing, a long one is a break.
# Returns $true if the schedule was restored (otherwise it starts fresh).
function Restore-AppState {
    if (-not (Test-Path $script:statePath)) { return $false }
    $h = @{}
    foreach ($line in [System.IO.File]::ReadAllLines($script:statePath)) {
        $i = $line.IndexOf('=')
        if ($i -gt 0) { $h[$line.Substring(0, $i)] = $line.Substring($i + 1) }
    }
    $now = Get-Now
    $saved = ConvertFrom-StateTime $h['saved']
    if (-not $saved -or $saved -gt $now.AddMinutes(1)) { return $false }
    $resume = $saved
    if ($script:restoredOpenEnd -and $script:restoredOpenEnd -gt $resume -and $script:restoredOpenEnd -le $now) { $resume = $script:restoredOpenEnd }
    $sameDay = ($h['day'] -eq $script:today.Date)
    if ($sameDay) {
        $script:bedSilenced = ($h['bedSilenced'] -eq '1')
        $script:bedNext = ConvertFrom-StateTime $h['bedNext']
        $script:waterNext = ConvertFrom-StateTime $h['waterNext']
    }

    $until = if ($h['pausedUntil'] -eq 'max') { [DateTime]::MaxValue } else { ConvertFrom-StateTime $h['pausedUntil'] }
    if ($until -and $until -gt $now) {
        $ps = ConvertFrom-StateTime $h['pauseStart']
        $script:cycle = 0; $script:phase = 'focus'; $script:phaseStart = $now
        $script:phaseEnd = $now.AddMinutes([double]$script:preset.focusMinutes); $script:blockCounted = $false
        $script:pausedUntil = $until
        $script:pauseStart = if ($ps) { $ps } else { $now }
        Set-Segment 'paused' $(if (($now - $resume).TotalMinutes -lt 5) { $resume } else { $now })
        return $true
    }

    if (-not $sameDay -or $script:mode -ne 'study' -or $h['mode'] -ne 'study' -or $h['preset'] -ne $script:presetName) { return $false }
    $phase = $h['phase']
    $ps = ConvertFrom-StateTime $h['phaseStart']
    $pe = ConvertFrom-StateTime $h['phaseEnd']
    $bs = ConvertFrom-StateTime $h['breakStart']
    if (@('focus', 'break') -notcontains $phase -or -not $ps -or -not $pe -or ($phase -eq 'break' -and -not $bs)) { return $false }
    $script:cycle = [int](ConvertTo-Number $h['cycle'])
    $script:phase = $phase
    $script:phaseStart = $ps
    $script:phaseEnd = $pe
    $script:breakStart = $bs
    $script:isLongBreak = ($h['isLongBreak'] -eq '1')
    $script:blockCounted = ($h['blockCounted'] -eq '1')
    $script:blockLostMin = ConvertTo-Number $h['blockLost']
    $script:snoozesUsed = [int](ConvertTo-Number $h['snoozes'])
    $script:nudgesDone = @{}
    foreach ($k in ([string]$h['nudges']).Split(',')) { if ($k) { $script:nudgesDone[$k] = $true } }
    if (-not $script:waterNext) { Reset-WaterReminder $now }
    $down = ($now - $resume).TotalMinutes
    if ($down -lt [double](Get-Opt $script:cfg 'awayBreakMinutes' 5)) {
        # a quick restart: the block goes on as if nothing happened
        Set-Segment (Get-PhaseKind) $resume
        if ($script:phase -eq 'focus' -and $down -gt 0) { $script:today.FocusMinutes = [double]$script:today.FocusMinutes + $down; $script:statsDirty = $true }
    } else {
        Set-Segment 'away' $resume
        Set-Segment (Get-PhaseKind) $now
        Invoke-Return $down $resume
    }
    return $true
}

# ---------- dashboard state ----------
function Get-UpNext {
    $now = Get-Now
    $items = @()
    if ($script:pausedUntil) {
        if ($script:pausedUntil -le $now) { $items += 'The next block starts when you are back at the laptop' }
        elseif ($script:pausedUntil -ne [DateTime]::MaxValue) { $items += ("Reminders resume {0:HH:mm}" -f $script:pausedUntil) }
    } elseif ($script:mode -eq 'study' -and -not $script:awaySince) {
        if ($script:phase -eq 'focus') {
            foreach ($m in @($script:preset.nudgeAtMinutes)) {
                if ($null -eq $m -or $script:nudgesDone.ContainsKey([string]$m)) { continue }
                $t = $script:phaseStart.AddMinutes([double]$m)
                if ($t -gt $now -and $t -lt $script:phaseEnd) { $items += ("Stand-up {0:HH:mm}" -f $t) }
            }
            $every = [int](Get-Opt $script:preset 'longBreakEvery' 0)
            $nextIsLong = ($every -gt 0 -and ($script:cycle % $every) -eq 0)
            $items += ("{0} {1:HH:mm}" -f $(if ($nextIsLong) { 'Long break' } else { 'Break' }), $script:phaseEnd)
            if ($script:waterNext -and (Get-WaterReminder) -and (Get-WaterDue) -lt $script:phaseEnd -and [int]$script:today.WaterGlasses -lt (Get-WaterGoal) -and -not (Test-WaterQuiet (Get-WaterDue))) {
                $items += ("Water {0:HH:mm}" -f (Get-WaterDue))
            }
        } else {
            $items += ("Focus {0:HH:mm}" -f $script:phaseEnd)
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
            if ($script:subject) { $st.Title += " - " + $script:subject }
            $nextIsLong = ($every -gt 0 -and ($script:cycle % $every) -eq 0)
            $st.SubText = "left {0} {1} at {2:HH:mm}" -f $script:dot, $(if ($nextIsLong) { 'long break' } else { 'break' }), $script:phaseEnd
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

    if ($Full) {
        $st.Full = $true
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

function Show-Dashboard([switch]$Settings, [switch]$Courses) {
    $st = New-DashState -Full
    if ($Settings) { [Dashboard]::OpenSettings($st) } elseif ($Courses) { [Dashboard]::OpenCourses($st) } else { [Dashboard]::Open($st) }
}

# ---------- settings changed from the dashboard ----------
function Set-Preset([string]$name) {
    Complete-Block (Get-Now)
    Save-Setting 'preset' (ConvertTo-JsonString $name) $script:cfg 'preset' $name
    Select-Preset $name
    $script:pausedUntil = $null
    Restart-Schedule $true
    Update-Menus
    Push-Ui
}

function Set-Bedtime([string]$value) {
    $b = $script:cfg.bedtime
    if (-not $b) { return }
    if ($value -eq 'off') {
        Save-Setting 'windDownEnabled' 'false' $b 'windDownEnabled' $false
    } else {
        try { $t = ConvertTo-Time $value } catch { return }
        if (-not (Test-WindDownTime $t $script:dayStart)) { return }
        $value = Format-Time $t
        Save-Setting 'windDownEnabled' 'true' $b 'windDownEnabled' $true
        Save-Setting 'windDownTime' ('"' + $value + '"') $b 'windDownTime' $value
        $script:windDown = $t
    }
    $script:bedNext = $null
    $script:bedSilenced = $false
    Update-Menus
    Push-Ui
}

function Set-FocusGoal([int]$minutes) {
    $minutes = [Math]::Max(30, [Math]::Min(900, $minutes))
    Save-Setting 'focusGoalMinutes' ([string]$minutes) $script:cfg 'focusGoalMinutes' $minutes
}

function Set-WeeklyGoal([int]$minutes) {
    $minutes = [Math]::Max(60, [Math]::Min(6000, $minutes))
    Save-Setting 'weeklyGoalMinutes' ([string]$minutes) $script:cfg 'weeklyGoalMinutes' $minutes
}

function Set-WaterGoal([int]$glasses) {
    $glasses = [Math]::Max(1, [Math]::Min(30, $glasses))
    Save-Setting 'goalGlasses' ([string]$glasses) $script:cfg.water 'goalGlasses' $glasses
}

function Set-AwayMinutes([int]$minutes) {
    $minutes = [Math]::Max(1, [Math]::Min(60, $minutes))
    Save-Setting 'awayBreakMinutes' ([string]$minutes) $script:cfg 'awayBreakMinutes' $minutes
}

function Set-Theme([string]$mode) {
    if (@('auto', 'dark', 'light') -notcontains $mode) { return }
    Save-Setting 'theme' ('"' + $mode + '"') $script:cfg 'theme' $mode
    [Theme]::Mode = $mode
    $script:trayKey = ''
    if ([MiniTimer]::IsOpen) { Show-MiniTimer }
}

function Set-MiniOptions { [MiniTimer]::HideInFullscreen = [bool](Get-Opt $script:cfg 'miniTimerHideInFullscreen' $true) }

function Show-MiniTimer {
    $none = [int]::MinValue   # no saved position yet: bottom-right corner
    [MiniTimer]::ShowAt((New-DashState), [int](Get-Opt $script:cfg 'miniTimerX' $none), [int](Get-Opt $script:cfg 'miniTimerY' $none))
}

function Set-MiniTimer([bool]$show) {
    Save-Setting 'miniTimerShow' $(if ($show) { 'true' } else { 'false' }) $script:cfg 'miniTimerShow' $show
    if ($show) { Show-MiniTimer } else { [MiniTimer]::HideTimer() }
    Update-Menus
}

function Save-MiniPosition([string]$xy) {
    $parts = $xy.Split(',')
    if ($parts.Length -ne 2) { return }
    $x = [int]$parts[0]; $y = [int]$parts[1]
    Save-Setting 'miniTimerX' ([string]$x) $script:cfg 'miniTimerX' $x
    Save-Setting 'miniTimerY' ([string]$y) $script:cfg 'miniTimerY' $y
}

function Set-Pause([int]$minutes) {
    $script:pauseStart = Get-Now
    if ($minutes -le 0) { $script:pausedUntil = [DateTime]::MaxValue }
    else { $script:pausedUntil = (Get-Now).AddMinutes($minutes) }
    Set-Segment 'paused' (Get-Now)
    Push-Ui
}

function Resume-Reminders {
    $script:pausedUntil = $null
    $script:bedSilenced = $false
    Restart-Schedule $true
    Push-Ui
}

function Invoke-StartFocusNow {
    if ($script:mode -eq 'study') { Complete-Block (Get-Now) }   # (does nothing while paused)
    $script:pausedUntil = $null
    if ($script:mode -eq 'study') { Start-Focus $true } else { Reset-IntervalTimers }
    Push-Ui
}

function Invoke-BreakNow {
    if ($script:mode -ne 'study') { return }
    if ($script:pausedUntil) {
        # after a pause no block was running, so this break doesn't count one
        $script:pausedUntil = $null
        $script:phase = 'focus'; $script:phaseStart = Get-Now; $script:blockCounted = $false; $script:blockLostMin = 0.0
    }
    if ($script:phase -eq 'focus') { Start-Break $false }
    Push-Ui
}

function Invoke-Reload {
    try {
        Complete-Block (Get-Now)
        Read-Config
    } catch {
        Send-Note 'config.json has a problem' ("Nothing changed.`n" + $_.Exception.Message) 'nudge' 30
        return
    }
    $script:pausedUntil = $null
    Restart-Schedule $false
    Set-MiniOptions
    Update-CycleMenu
    Update-SubjectMenu
    Send-Note 'Settings reloaded' 'The schedule restarted with your new settings.' 'info' 6
}

function Exit-App([switch]$Handover) {
    if (-not $Handover) { Complete-BlockOnClose }
    Stop-Timeline
    Save-Stats
    Save-AppState -Force
    if ($script:dryRun) { return }
    if ($script:tray) { $script:tray.Visible = $false }
    [System.Windows.Forms.Application]::Exit()
}

# Everything the dashboard, the floating timer, the tray menu and their menus can ask for.
function Invoke-UiAction([string]$action, [string]$arg) {
    try {
        switch ($action) {
            'opendash'      { Show-Dashboard; return }
            'settings'      { Show-Dashboard -Settings; return }
            'courses'       { Show-Dashboard -Courses; return }
            'breaknow'      { Invoke-BreakNow }
            'focusnow'      { Invoke-StartFocusNow }
            'extend'        { Invoke-Extend }
            'pause'         { Set-Pause ([int]$arg) }
            'resume'        { Resume-Reminders }
            'water'         { Add-Water ([int]$arg) }
            'waterset'      { Set-Water ([int]$arg) }
            'preset'        { Set-Preset $arg }
            'focusgoal'     { Set-FocusGoal ([int]$arg) }
            'weeklygoal'    { Set-WeeklyGoal ([int]$arg) }
            'watergoal'     { Set-WaterGoal ([int]$arg) }
            'bedtime'       { Set-Bedtime $arg }
            'away'          { Set-AwayMinutes ([int]$arg) }
            'theme'         { Set-Theme $arg }
            'mini'          { Set-MiniTimer ($arg -eq 'show') }
            'minimoved'     { Save-MiniPosition $arg; return }
            'subject'       { Set-Subject $arg }
            'subjectadd'    { Add-Subject $arg }
            'subjectremove' { Remove-Subject $arg }
            'subjectrename' { Rename-Subject $arg }
            'examadd'       { Add-Exam $arg }
            'examremove'    { Remove-Exam $arg }
            'removetime'    { Remove-StudyTime $arg }
            'addtime'       { Add-StudyTime $arg }
            'undo'          { Undo-StudyRemoval }
            'note'          { Save-Note $arg }
            'sessionend'    { Complete-BlockOnClose; Stop-Timeline; Save-Stats; Save-AppState -Force; return }
            'openstats'     { Open-StatsCopy }
            'editconfig'    { Start-Process notepad.exe $script:configPath }
            'reload'        { Invoke-Reload }
            'testpopup'     { Send-Note 'Test - Study Tracker' 'Silent popups are working, even in Do Not Disturb.' 'info' 8 @('ok|Nice') }
            'exit'          { Exit-App; return }
        }
        Update-Menus
        Push-Ui
    } catch { Write-Log ("UI action '{0}' failed: {1} (line {2})" -f $action, $_, $_.InvocationInfo.ScriptLineNumber) }
}

# ---------- tray icon and menu ----------
# NotifyIcon.Text is capped at 63 characters; the shell allows 127, so set it directly.
function Set-TrayText([string]$text) {
    if (-not $script:tray) { return }
    if ($text.Length -gt 127) { $text = $text.Substring(0, 127) }
    if ($text -ceq $script:trayTextLast) { return }
    $script:trayTextLast = $text
    try {
        $type = [System.Windows.Forms.NotifyIcon]
        $flags = [System.Reflection.BindingFlags]'NonPublic, Instance'
        $type.GetField('text', $flags).SetValue($script:tray, $text)
        if ($type.GetField('added', $flags).GetValue($script:tray)) { $null = $type.GetMethod('UpdateIcon', $flags).Invoke($script:tray, @($true)) }
    } catch {
        if ($text.Length -gt 63) { $text = $text.Substring(0, 63) }
        $script:tray.Text = $text
    }
}

function Get-TrayLine {
    $now = Get-Now
    if ($script:pausedUntil) {
        if ($script:pausedUntil -eq [DateTime]::MaxValue) { return 'Paused (until you resume)' }
        if ($script:pausedUntil -le $now) { return 'Pause is over - the next block starts when you are back' }
        if ($script:bedSilenced -and $script:pausedUntil -eq (Get-NextDayStart $now)) { return 'Paused for the night - good night' }
        return ("Paused until {0:HH:mm}" -f $script:pausedUntil)
    }
    if ($script:awaySince) { return 'Away - counts as a break' }
    if ($script:mode -eq 'study') {
        $left = [Math]::Max(0, [int][Math]::Ceiling(($script:phaseEnd - $now).TotalMinutes))
        if ($script:phase -eq 'focus') { return ("Focus{0} - {1} min left (break at {2:HH:mm})" -f (Get-BlockPosition), $left, $script:phaseEnd) }
        return ("Break - {0} min left" -f $left)
    }
    if ($script:reminders.Count -eq 0) { return 'No reminders enabled' }
    $next = $script:reminders | Sort-Object { $script:due[$_.id] } | Select-Object -First 1
    return ("Next: {0} in {1} min" -f $next.title, [Math]::Max(0, [int][Math]::Ceiling(($script:due[$next.id] - $now).TotalMinutes)))
}

function Update-Tray {
    if (-not $script:tray) { return }
    $now = Get-Now
    $kind = 'focus'; $frac = 1.0
    if ($script:pausedUntil) { $kind = 'paused' }
    elseif ($script:awaySince) { $kind = 'away' }
    elseif ($script:mode -eq 'study') {
        $start = if ($script:phase -eq 'focus') { $script:phaseStart } else { $script:breakStart }
        $total = ($script:phaseEnd - $start).TotalSeconds
        $frac = if ($total -gt 0) { [Math]::Max(0.0, [Math]::Min(1.0, ($script:phaseEnd - $now).TotalSeconds / $total)) } else { 0.0 }
        if ($script:phase -ne 'focus') { $kind = 'break' }
    }
    $key = "{0}|{1}|{2}" -f $kind, [int][Math]::Round($frac * 48), [Theme]::IsDark
    if ($key -ne $script:trayKey) {
        $script:trayKey = $key
        $old = $script:tray.Icon
        $script:tray.Icon = [TrayArt]::Make($kind, $frac)
        if ($old -and -not [object]::ReferenceEquals($old, $script:appIcon)) { $old.Dispose() }
    }
    $todayLine = "Today {0} {1} {2} {1} water {3}" -f (Format-Duration $script:today.FocusMinutes), $script:dot, (Format-Blocks $script:today.FocusBlocks), (Get-WaterText)
    Set-TrayText ((Get-TrayLine) + "`n" + $todayLine)
    if ($script:waterItem) { $script:waterItem.Text = "Drank a glass of water   ({0})" -f (Get-WaterText) }
}

function Update-Menus {
    if (-not $script:cycleMenu) { return }
    foreach ($i in $script:cycleMenu.DropDownItems) { $i.Checked = ([string]$i.Tag -eq $script:presetName) }
    $b = $script:cfg.bedtime
    $cur = if (Test-BedtimeOn) { [string]$b.windDownTime } else { 'off' }
    # a time set with the dashboard stepper (like 21:00) gets its own checked line at the top
    $custom = $null; $listed = $false
    foreach ($i in $script:bedMenu.DropDownItems) {
        if ($i.Name -eq 'customBedtime') { $custom = $i } elseif ([string]$i.Tag -eq $cur) { $listed = $true }
    }
    if (-not $listed) {
        if (-not $custom) {
            $custom = New-MenuItem $cur { param($s, $e) Invoke-UiAction 'bedtime' ([string]$s.Tag) }
            $custom.Name = 'customBedtime'
            $script:bedMenu.DropDownItems.Insert(0, $custom)
        }
        $custom.Text = $cur; $custom.Tag = $cur
    } elseif ($custom) { $script:bedMenu.DropDownItems.Remove($custom); $custom.Dispose() }
    foreach ($i in $script:bedMenu.DropDownItems) { $i.Checked = ([string]$i.Tag -eq $cur) }
    if ($script:undoItem) {
        $u = $script:lastRemoval
        $can = [bool]($u -and $u.Day -eq $script:today.Date)
        $script:undoItem.Enabled = $can
        $script:undoItem.Text = if ($can) { 'Undo: ' + $u.Label } else { 'Undo (nothing to undo)' }
    }
    if ($script:subjectMenu) {
        foreach ($i in $script:subjectMenu.DropDownItems) {
            if ($i -is [System.Windows.Forms.ToolStripMenuItem] -and $null -ne $i.Tag -and ([string]$i.Tag).StartsWith('s:')) {
                $i.Checked = (([string]$i.Tag).Substring(2) -ceq $script:subject)
            }
        }
    }
    if ($script:miniItem) { $script:miniItem.Checked = [MiniTimer]::IsOpen }
}

function New-MenuItem([string]$text, [scriptblock]$onClick) {
    $item = New-Object System.Windows.Forms.ToolStripMenuItem($text)
    if ($onClick) { $item.Add_Click($onClick) }
    return $item
}

function Update-CycleMenu {
    if (-not $script:cycleMenu) { return }
    $script:cycleMenu.DropDownItems.Clear()
    foreach ($prop in $script:study.presets.PSObject.Properties) {
        $item = New-MenuItem ([string]$prop.Value.label) { param($s, $e) Invoke-UiAction 'preset' ([string]$s.Tag) }
        $item.Tag = $prop.Name
        $null = $script:cycleMenu.DropDownItems.Add($item)
    }
    Update-Menus
}

function Update-SubjectMenu {
    if (-not $script:subjectMenu) { return }
    $script:subjectMenu.DropDownItems.Clear()
    foreach ($s in @(Get-Subjects)) {
        $item = New-MenuItem $s { param($snd, $e) Invoke-UiAction 'subject' ([string]$snd.Tag).Substring(2) }
        $item.Tag = 's:' + $s
        $null = $script:subjectMenu.DropDownItems.Add($item)
    }
    $none = New-MenuItem 'No subject' { Invoke-UiAction 'subject' '' }
    $none.Tag = 's:'
    $null = $script:subjectMenu.DropDownItems.Add($none)
    $null = $script:subjectMenu.DropDownItems.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = $script:subjectMenu.DropDownItems.Add((New-MenuItem 'Add or remove subjects...' { Invoke-UiAction 'settings' '' }))
    Update-Menus
}

function Build-Tray {
    $script:tray = New-Object System.Windows.Forms.NotifyIcon
    $script:tray.Icon = $script:appIcon
    $script:tray.Text = 'Study Tracker'
    $script:tray.Visible = $true

    $menu = New-Object System.Windows.Forms.ContextMenuStrip
    $open = New-MenuItem 'Open dashboard' { Invoke-UiAction 'opendash' '' }
    $open.Font = New-Object System.Drawing.Font($open.Font, [System.Drawing.FontStyle]::Bold)
    $null = $menu.Items.Add($open)
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = $menu.Items.Add((New-MenuItem 'Start a focus block now' { Invoke-UiAction 'focusnow' '' }))
    $null = $menu.Items.Add((New-MenuItem 'Take my break now' { Invoke-UiAction 'breaknow' '' }))
    $script:waterItem = New-MenuItem 'Drank a glass of water' { Invoke-UiAction 'water' '1' }
    $null = $menu.Items.Add($script:waterItem)
    $null = $menu.Items.Add((New-MenuItem 'Undo last glass' { Invoke-UiAction 'water' '-1' }))
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))

    $script:subjectMenu = New-MenuItem 'Subject' $null
    $null = $menu.Items.Add($script:subjectMenu)
    $script:cycleMenu = New-MenuItem 'Cycle' $null
    $null = $menu.Items.Add($script:cycleMenu)

    $script:bedMenu = New-MenuItem 'Bedtime reminder' $null
    foreach ($t in @('21:30', '22:00', '22:30', '23:00', '23:30', '00:00', '00:30', 'off')) {
        $label = if ($t -eq 'off') { 'Off' } else { $t }
        $item = New-MenuItem $label { param($s, $e) Invoke-UiAction 'bedtime' ([string]$s.Tag) }
        $item.Tag = $t
        $null = $script:bedMenu.DropDownItems.Add($item)
    }
    $null = $menu.Items.Add($script:bedMenu)

    $pauseMenu = New-MenuItem 'Pause' $null
    foreach ($pm in @(@(30, '30 minutes'), @(60, '1 hour'), @(120, '2 hours'), @(0, 'Until I resume'))) {
        $item = New-MenuItem $pm[1] { param($s, $e) Invoke-UiAction 'pause' ([string]$s.Tag) }
        $item.Tag = $pm[0]
        $null = $pauseMenu.DropDownItems.Add($item)
    }
    $null = $menu.Items.Add($pauseMenu)

    $notMenu = New-MenuItem "I wasn't studying" $null
    foreach ($nm in @(@(15, 'The last 15 minutes'), @(30, 'The last 30 minutes'), @(60, 'The last hour'), @(120, 'The last 2 hours'))) {
        $item = New-MenuItem $nm[1] { param($s, $e) $n = Get-Now; Invoke-UiAction 'removetime' ("{0}|{1}" -f $n.AddMinutes(-[int]$s.Tag).ToString('s', $script:inv), $n.ToString('s', $script:inv)) }
        $item.Tag = $nm[0]
        $null = $notMenu.DropDownItems.Add($item)
    }
    $null = $notMenu.DropDownItems.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = $notMenu.DropDownItems.Add((New-MenuItem 'Pick the time on the timeline...' { Invoke-UiAction 'opendash' '' }))
    $script:undoItem = New-MenuItem 'Undo (nothing to undo)' { Invoke-UiAction 'undo' '' }
    $script:undoItem.Enabled = $false
    $null = $notMenu.DropDownItems.Add($script:undoItem)
    $null = $menu.Items.Add($notMenu)
    $null = $menu.Items.Add((New-MenuItem 'Resume (restart the cycle)' { Invoke-UiAction 'resume' '' }))
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $script:miniItem = New-MenuItem 'Floating timer' { Invoke-UiAction 'mini' $(if ([MiniTimer]::IsOpen) { 'hide' } else { 'show' }) }
    $null = $menu.Items.Add($script:miniItem)
    $null = $menu.Items.Add((New-MenuItem 'Courses (time per course)...' { Invoke-UiAction 'courses' '' }))
    $null = $menu.Items.Add((New-MenuItem 'Settings...' { Invoke-UiAction 'settings' '' }))
    $null = $menu.Items.Add((New-MenuItem 'Open stats in Excel (copy)' { Invoke-UiAction 'openstats' '' }))
    $null = $menu.Items.Add((New-MenuItem 'Reload config.json' { Invoke-UiAction 'reload' '' }))
    $null = $menu.Items.Add((New-MenuItem 'Show a test popup' { Invoke-UiAction 'testpopup' '' }))
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = $menu.Items.Add((New-MenuItem 'Exit' { Invoke-UiAction 'exit' '' }))

    $script:tray.ContextMenuStrip = $menu
    $script:tray.Add_MouseClick({ param($s, $e) if ($e.Button -eq [System.Windows.Forms.MouseButtons]::Left) { Invoke-UiAction 'opendash' '' } })
    Update-CycleMenu
    Update-SubjectMenu
}

# ---------- start ----------
if ($NoRun) { return }

# Errors in menus and windows go to the log instead of the .NET "Unhandled exception" dialog.
# This must happen before the first window is created.
try {
    [System.Windows.Forms.Application]::SetUnhandledExceptionMode([System.Windows.Forms.UnhandledExceptionMode]::CatchException)
    [System.Windows.Forms.Application]::add_ThreadException({ param($s, $e) Write-Log ("Unhandled UI error: {0}" -f $e.Exception) })
} catch { Write-Log "Could not set the UI error handler: $_" }

Limit-LogSize
try {
    Read-Config
    Read-Stats
    Read-Timeline
    Read-Note
} catch {
    Write-Log "Startup error: $_"
    [InfoWindow]::DisplayModal('Study Tracker', "Could not start:`n`n$($_.Exception.Message)`n`nFix config.json and start the app again.")
    exit 1
}
[System.Windows.Forms.ToolStripManager]::Renderer = New-Object ThemedRenderer
[SessionWatcher]::Start()
[QuietPopup]::Callback = [Func[string, string]] { param($id) [string](Invoke-PopupButton $id | Select-Object -Last 1) }
[Ui]::OnAction = [Action[string, string]] { param($a, $b) Invoke-UiAction $a $b }
$script:appIcon = [TrayArt]::MakeSized(32, 'focus', 0.7)
[Dashboard]::AppIcon = $script:appIcon
Set-MiniOptions
Build-Tray
# go on where the app was before it was closed (an update, a crash, Windows restarting)
$restored = $false
try { $restored = Restore-AppState } catch { Write-Log "Could not restore the last state: $_"; $restored = $false }
if (-not $restored) { Restart-Schedule $true }
if ([bool](Get-Opt $script:cfg 'miniTimerShow' $true)) { Show-MiniTimer }
Update-Menus
try {
    $script:exitEvent = New-Object System.Threading.EventWaitHandle($false, [System.Threading.EventResetMode]::AutoReset, 'Local\HealthRemindersSilentExit')
    $null = $script:exitEvent.Reset()     # a request meant for the copy this one replaced
} catch {}

$script:timer = New-Object System.Windows.Forms.Timer
$script:timer.Interval = 15000
$script:timer.Add_Tick({ Invoke-Tick })
$script:timer.Start()
Push-Ui
$how = if ($restored) { if ($script:pausedUntil) { ', still paused' } else { ", went on with the $($script:phase)$(Get-BlockPosition)" } } else { '' }
Write-Log "Started (mode: $($script:mode), cycle: $($script:presetName), theme: $([Theme]::Mode)$how)"

[System.Windows.Forms.Application]::Run()

$script:timer.Stop()
Stop-Timeline
Save-Stats
Save-AppState -Force
$script:tray.Visible = $false
$script:tray.Dispose()
Write-Log 'Stopped'
