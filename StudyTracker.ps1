# Study Tracker - study time per course, plus silent study and health reminders for long laptop days.
# Tray app with a dashboard, a floating timer, and silent popups that still show in Do Not Disturb.
# Settings: config.json. Daily stats: stats.csv. Timeline of each day: timeline.csv.
# The code is in app\*.ps1 (loaded below) and ui\*.cs (compiled at start).
# Editions: lite, plus, pro (edition.txt next to this file; Install-Edition.ps1 writes it).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

param(
    [switch]$NoRun,          # only load the functions (used for testing)
    [switch]$Restart,        # after an update: the running copy closes (saving where it was), then this one takes over
    [string]$ConfigPath,
    [string]$StatsPath,
    [string]$Edition         # lite | plus | pro; normally read from edition.txt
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
$script:logPath      = if ($NoRun) { Join-Path (Split-Path -Parent $StatsPath) 'test.log' } else { Join-Path $PSScriptRoot 'StudyTracker.log' }
$script:appDir       = $PSScriptRoot
if (-not $Edition) {
    $edFile = Join-Path $PSScriptRoot 'edition.txt'
    $Edition = if (Test-Path $edFile) { ([System.IO.File]::ReadAllText($edFile)).Trim().ToLowerInvariant() } else { 'lite' }
}
if (@('lite', 'plus', 'pro') -notcontains $Edition) { $Edition = 'lite' }
$script:edition = $Edition
$script:plus = ($Edition -ne 'lite')    # Plus features (Pro has them too)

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
# All editions use the same names, so only one of them runs, and starting one hands over from the other.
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
        $csFiles = @(Get-ChildItem -Path (Join-Path $PSScriptRoot 'ui') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
        Add-Type -Path $csFiles -ReferencedAssemblies System.Windows.Forms, System.Drawing -IgnoreWarnings
    } catch {
        Write-Log "Could not compile the ui\*.cs files: $_"
        throw
    }
}
[App]::Edition = $script:edition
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

# ---------- the rest of the app (app\*.ps1) ----------
foreach ($part in @('Helpers', 'Config', 'Stats', 'Timeline', 'Away', 'Study', 'Bedtime', 'Tick', 'Subjects', 'State',
                    'DashState', 'Settings', 'Tray', 'Courses', 'Plan', 'Import', 'Blocks', 'Semester')) {
    . (Join-Path $PSScriptRoot "app\$part.ps1")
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
    Import-History    # Plus/Pro: the Lite history, on the first start (or when asked to import again)
    if ($script:importNote) { Read-Config }
    Read-Stats
    Read-Timeline
    Read-Note
    Read-Blocks
    Read-Deadlines
    Read-Reviews
    Read-Classes
} catch {
    Write-Log "Startup error: $_"
    [InfoWindow]::DisplayModal([App]::Name, "Could not start:`n`n$($_.Exception.Message)`n`nFix config.json and start the app again.")
    exit 1
}
[System.Windows.Forms.ToolStripManager]::Renderer = New-Object ThemedRenderer
[SessionWatcher]::Start()
[QuietPopup]::Callback = [Func[string, string]] { param($id) [string](Invoke-PopupButton $id | Select-Object -Last 1) }
[Ui]::OnAction = [Action[string, string]] { param($a, $b) Invoke-UiAction $a $b }
$script:appIcon = [TrayArt]::MakeSized(32, $(if ($script:plus) { 'night' } else { 'focus' }), 0.7)   # Plus: violet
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
Write-Log "Started $([App]::Name) (mode: $($script:mode), cycle: $($script:presetName), theme: $([Theme]::Mode)$how)"
if ($script:importNote) { Send-Note 'Imported from Study Tracker Lite' $script:importNote 'info' 15 }

[System.Windows.Forms.Application]::Run()

$script:timer.Stop()
Stop-Timeline
Save-Stats
Save-AppState -Force
$script:tray.Visible = $false
$script:tray.Dispose()
Write-Log 'Stopped'
