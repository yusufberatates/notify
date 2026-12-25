# Settings changed from the dashboard, and the UI action switch.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

# ---------- settings changed from the dashboard ----------
function Set-Preset([string]$name) {
    if ($script:plus) {
        # Plus: this is the default cycle; a course with its own cycle keeps it
        Save-Setting 'preset' (ConvertTo-JsonString $name) $script:cfg 'preset' $name
        if ((Get-EffectivePreset) -eq $script:presetName) { Update-Menus; Push-Ui; return }
    }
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
    if (Test-InFocusBlock) { Close-BlockRecord (Get-Now) }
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
    elseif (Test-InFocusBlock) { Close-BlockRecord (Get-Now) }   # (the next copy goes on with the block)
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
            'plan'          { Show-Dashboard -Plan; return }
            'blocks'        { Show-Dashboard -Blocks; return }
            'blockgoal'     { Set-BlockField $arg 'goal' }
            'blocknote'     { Set-BlockField $arg 'note' }
            'blockdone'     { Set-BlockField $arg 'done' }
            'blockkind'     { Set-BlockField $arg 'kind' }
            'blockcount'    { Set-BlockField $arg 'count' }
            'blockrate'     { Set-BlockField $arg 'rating' }
            'blockdistract' { Set-BlockField $arg 'distract' }
            'distract'      { if (Test-InFocusBlock) { Set-BlockField ('|' + $arg) 'distract' } }
            'distractwarn'  { Save-Setting 'distractionWarning' $(if ($arg -eq 'on') { 'true' } else { 'false' }) $script:cfg 'distractionWarning' ($arg -eq 'on') }
            'flownow'       { Start-FlowNow }
            'semester'      { Show-Dashboard -Semester; return }
            'noclass'       { if ($script:classOn) { $null = Invoke-ClassButton "noclass:$($script:classOn.Id)" } }
            'setsemester'   { Set-Semester $arg }
            'archive'       { Set-CourseArchived $arg }
            'unarchive'     { Restore-ArchivedCourse $arg }
            'dladd'         { $null = Add-Deadline $arg }
            'dldone'        { Set-DeadlineDone $arg }
            'dlremove'      { Remove-Deadline $arg }
            'revadd'        { $null = Add-Review $arg }
            'revdone'       { Set-ReviewDone $arg }
            'revremove'     { Remove-Review $arg }
            'icsimport'     { $msg = Import-IcsFile $arg; Send-Note 'Calendar imported' $msg 'info' 30 }
            'classesclear'  { Remove-CourseClasses $arg }
            'classreview'   { Save-Setting 'classReview' $(if ($arg -eq 'on') { 'true' } else { 'false' }) $script:cfg 'classReview' ($arg -eq 'on') }
            'practice'      { Start-Practice $arg }
            'movetime'      { Move-StudyTime $arg }
            'courseweekly'  { Set-CourseWeekly $arg }
            'coursecycle'   { Set-CourseCycle $arg }
            'examtarget'    { Set-ExamTarget $arg }
            'examcourse'    { Set-ExamCourse $arg }
            'askcourse'     { Save-Setting 'askCourse' $(if ($arg -eq 'on') { 'true' } else { 'false' }) $script:cfg 'askCourse' ($arg -eq 'on') }
            'importlite'    { Request-LiteImport; return }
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
            'testpopup'     { Send-Note ('Test - ' + [App]::Name) 'Silent popups are working, even in Do Not Disturb.' 'info' 8 @('ok|Nice') }
            'exit'          { Exit-App; return }
        }
        Update-Menus
        Push-Ui
    } catch { Write-Log ("UI action '{0}' failed: {1} (line {2})" -f $action, $_, $_.InvocationInfo.ScriptLineNumber) }
}
