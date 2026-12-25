# Makes Study Tracker start automatically when you sign in to Windows.
# Run with -Uninstall to remove it again.
param([switch]$Uninstall)

$here     = Split-Path -Parent $MyInvocation.MyCommand.Path
$shortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Study Tracker.lnk'
$oldShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Health Reminders.lnk'   # the name before the app was renamed

if (Test-Path $oldShortcut) { Remove-Item $oldShortcut }

if ($Uninstall) {
    if (Test-Path $shortcut) { Remove-Item $shortcut; 'Removed from startup.' } else { 'It was not in startup.' }
    return
}

$ws  = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($shortcut)
$lnk.TargetPath       = Join-Path $env:WINDIR 'System32\wscript.exe'
$lnk.Arguments        = '"' + (Join-Path $here 'Start-HealthReminders.vbs') + '"'
$lnk.WorkingDirectory = $here
$lnk.Description      = 'Study Tracker: study time per course and silent reminders'
$lnk.Save()
"Added to startup: $shortcut"
