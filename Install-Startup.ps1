# Makes Study Tracker start automatically when you sign in to Windows: the edition in this folder
# (edition.txt; Lite if there is none), and none of the other editions. Run with -Uninstall to remove it again.
param([switch]$Uninstall)

$here    = Split-Path -Parent $MyInvocation.MyCommand.Path
$edFile  = Join-Path $here 'edition.txt'
$edition = if (Test-Path $edFile) { ([IO.File]::ReadAllText($edFile)).Trim().ToLowerInvariant() } else { 'lite' }
$names   = @{ lite = 'Study Tracker.lnk'; plus = 'Study Tracker Plus.lnk'; pro = 'Study Tracker Pro.lnk' }
if (-not $names.ContainsKey($edition)) { $edition = 'lite' }
$startup  = [Environment]::GetFolderPath('Startup')
$shortcut = Join-Path $startup $names[$edition]

if ($Uninstall) {
    if (Test-Path $shortcut) { Remove-Item $shortcut; 'Removed from startup.' } else { 'It was not in startup.' }
    return
}

# one edition at a time (and the name from before the app was renamed)
foreach ($n in @($names.Values) + 'Health Reminders.lnk') {
    $p = Join-Path $startup $n
    if ($p -ne $shortcut -and (Test-Path $p)) { Remove-Item $p; "Removed $n from startup." }
}

$ws  = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($shortcut)
$lnk.TargetPath       = Join-Path $env:WINDIR 'System32\wscript.exe'
$lnk.Arguments        = '"' + (Join-Path $here 'Start-StudyTracker.vbs') + '"'
$lnk.WorkingDirectory = $here
$lnk.Description      = 'Study Tracker: study time per course and silent reminders'
$lnk.Save()
"Added to startup: $shortcut"
