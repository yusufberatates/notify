# The main tick.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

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
    $practice = Test-PracticeOn    # exam practice: time away from the laptop is still the exam
    if ($gap -gt 2 -and -not $script:awaySince -and -not $practice) {            # the PC was asleep
        $script:awaySince = $script:lastTick
        Set-Segment 'away' $script:lastTick
        $script:idleFrom = $null
    }
    $script:lastTick = $now
    Update-Day $now

    if ((Test-Away) -and -not $practice -and -not $script:classOn) {   # in class, time away from the laptop is still the class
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

    if (-not $script:classOn) { Invoke-Safe 'Idle check-in' { Update-IdleStretch $now } }
    Invoke-Safe 'Bedtime reminder' { Invoke-BedtimeTick $now }
    if ($script:plus) { Invoke-Safe 'Class schedule' { Invoke-ClassTick $now } }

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
        $add = if ($practice) { [Math]::Min($gap, 30.0) } else { [Math]::Min($gap, 0.5) }
        $script:today.FocusMinutes = [double]$script:today.FocusMinutes + $add
        if ($script:idleFrom) { Add-IdleTally 'Focus' $script:today.Date $add }
        $script:statsDirty = $true
    }

    if ($script:mode -eq 'study') {
        Invoke-StudyTick $now
        Invoke-Safe 'Water reminder' { Invoke-WaterTick $now }
        if ($script:plus) {
            Invoke-Safe 'Distraction check' { Invoke-DistractionCheck $now }
            Invoke-Safe 'Deadline reminder' { Invoke-DeadlineTick $now }
            Invoke-Safe 'Review reminder' { Invoke-ReviewTick $now }
        }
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
                foreach ($m in @(Get-NudgeMinutes)) {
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
