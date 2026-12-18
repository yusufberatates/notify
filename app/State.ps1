# State across restarts (state.txt).
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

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
        "blockMode=$($script:blockMode)"
        "practiceMin=$([int]$script:practiceMin)"
        "reviewShown=$($script:reviewShownDay)"
        "classAsked=$(@($script:classAsked.Keys | Sort-Object) -join ',')"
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
    $script:reviewShownDay = [string]$h['reviewShown']   # (a study day: compared with today when used)
    if ($sameDay -and $h['classAsked']) { foreach ($id in $h['classAsked'].Split(',')) { if ($id) { $script:classAsked[$id] = $true } } }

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

    # Plus: the block may run the cycle of its course, so the saved cycle is used (if it still exists)
    if ($script:plus -and $sameDay -and $h['preset'] -and $h['preset'] -ne $script:presetName -and ($script:study.presets.PSObject.Properties.Name -contains $h['preset'])) { Select-Preset $h['preset'] }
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
    # Plus: a flow block or an exam practice goes on as one
    $script:blockMode = ''
    $script:practiceMin = [int](ConvertTo-Number $h['practiceMin'])
    if ($script:plus -and $phase -eq 'focus' -and @('flow', 'practice', 'review') -contains $h['blockMode']) { $script:blockMode = $h['blockMode'] }
    if (($script:blockMode -eq 'practice' -or $script:blockMode -eq 'review') -and $script:practiceMin -le 0) { $script:blockMode = '' }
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
