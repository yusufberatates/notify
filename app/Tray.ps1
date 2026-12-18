# Tray icon and menu.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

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
    $none = New-MenuItem $(if ($script:plus) { 'No course' } else { 'No subject' }) { Invoke-UiAction 'subject' '' }
    $none.Tag = 's:'
    $null = $script:subjectMenu.DropDownItems.Add($none)
    $null = $script:subjectMenu.DropDownItems.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = $script:subjectMenu.DropDownItems.Add((New-MenuItem $(if ($script:plus) { 'Add or remove courses...' } else { 'Add or remove subjects...' }) { Invoke-UiAction 'settings' '' }))
    Update-Menus
}

function Build-Tray {
    $script:tray = New-Object System.Windows.Forms.NotifyIcon
    $script:tray.Icon = $script:appIcon
    $script:tray.Text = [App]::Name
    $script:tray.Visible = $true

    $menu = New-Object System.Windows.Forms.ContextMenuStrip
    $open = New-MenuItem 'Open dashboard' { Invoke-UiAction 'opendash' '' }
    $open.Font = New-Object System.Drawing.Font($open.Font, [System.Drawing.FontStyle]::Bold)
    $null = $menu.Items.Add($open)
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    $null = $menu.Items.Add((New-MenuItem 'Start a focus block now' { Invoke-UiAction 'focusnow' '' }))
    $null = $menu.Items.Add((New-MenuItem 'Take my break now' { Invoke-UiAction 'breaknow' '' }))
    if ($script:plus) {
        $null = $menu.Items.Add((New-MenuItem 'Flow: no fixed end for this block' { Invoke-UiAction 'flownow' '' }))
        $practiceMenu = New-MenuItem 'Exam practice (current course)' $null
        foreach ($pm in @(@(60, '1 hour'), @(90, '1 h 30 min'), @(120, '2 hours'), @(150, '2 h 30 min'), @(180, '3 hours'))) {
            $item = New-MenuItem $pm[1] { param($s, $e) Invoke-UiAction 'practice' ([string]$s.Tag + '|') }
            $item.Tag = $pm[0]
            $null = $practiceMenu.DropDownItems.Add($item)
        }
        $null = $menu.Items.Add($practiceMenu)
    }
    $script:waterItem = New-MenuItem 'Drank a glass of water' { Invoke-UiAction 'water' '1' }
    $null = $menu.Items.Add($script:waterItem)
    $null = $menu.Items.Add((New-MenuItem 'Undo last glass' { Invoke-UiAction 'water' '-1' }))
    $null = $menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))

    $script:subjectMenu = New-MenuItem $(if ($script:plus) { 'Course' } else { 'Subject' }) $null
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
    if ($script:plus) {
        $null = $menu.Items.Add((New-MenuItem 'Blocks (goal, what you did, focus)...' { Invoke-UiAction 'blocks' '' }))
        $null = $menu.Items.Add((New-MenuItem 'Semester (deadlines, reviews, classes)...' { Invoke-UiAction 'semester' '' }))
        $null = $menu.Items.Add((New-MenuItem 'Plan (exams, today, this week)...' { Invoke-UiAction 'plan' '' }))
    }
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
