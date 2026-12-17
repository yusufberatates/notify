# Plus/Pro: brings in the history of Study Tracker Lite (its folder is in import-from.txt, which
# Install-Edition.ps1 writes).
# - First start (no stats or timeline here yet): Lite's settings, stats, timeline, note and state are
#   copied, so you go on exactly where Lite was.
# - "Import new time from Lite" (Settings) leaves import-again.txt and restarts the app. Then only what Lite
#   recorded after the last import is added, so the time recorded here stays.
# import.txt remembers up to when Lite's time is in (the end of its last timeline line, and its numbers for that day).
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

function Get-DataDir { return (Split-Path -Parent $script:statsPath) }

# Lite's folder, or $null (not Plus, nothing to import from, or it is this folder).
function Get-ImportSource {
    if (-not $script:plus) { return $null }
    $f = Join-Path (Get-DataDir) 'import-from.txt'   # (the data folder is the app's folder, except in tests)
    if (-not (Test-Path $f)) { return $null }
    try { $dir = ([System.IO.File]::ReadAllText($f)).Trim() } catch { return $null }
    if (-not $dir -or -not (Test-Path (Join-Path $dir 'timeline.csv'))) { return $null }
    $a = [System.IO.Path]::GetFullPath($dir).TrimEnd('\')
    $b = [System.IO.Path]::GetFullPath((Get-DataDir)).TrimEnd('\')
    if ($a -eq $b) { return $null }
    return $dir
}

# Where Lite's timeline ends, and Lite's numbers for that day.
function Get-LiteMark([string]$src) {
    $upTo = [datetime]::MinValue
    foreach ($line in [System.IO.File]::ReadAllLines((Join-Path $src 'timeline.csv'))) {
        $f = $line.Split(';')
        if ($f.Length -lt 4 -or $f[0] -eq 'Day') { continue }
        $e = [datetime]::MinValue
        if ([datetime]::TryParseExact($f[2], 's', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$e) -and $e -gt $upTo) { $upTo = $e }
    }
    $mark = @{ upTo = $upTo; day = ''; focus = 0.0; blocks = 0; water = 0 }
    if ($upTo -eq [datetime]::MinValue) { return $mark }
    $mark.day = Get-DayKey $upTo
    $stats = Join-Path $src 'stats.csv'
    if (Test-Path $stats) {
        $row = (Import-StatsFile $stats)[$mark.day]
        if ($row) { $mark.focus = [double]$row.FocusMinutes; $mark.blocks = [int]$row.FocusBlocks; $mark.water = [int]$row.WaterGlasses }
    }
    return $mark
}

function Save-ImportMark([string]$src, $mark) {
    $text = @(
        "from=$src"
        "importedAt=$((Get-Date).ToString('s', $script:inv))"
        "upTo=$($mark.upTo.ToString('s', $script:inv))"
        "day=$($mark.day)"
        "focus=$(([double]$mark.focus).ToString('0.###', $script:inv))"
        "blocks=$([int]$mark.blocks)"
        "water=$([int]$mark.water)"
    ) -join "`r`n"
    Write-TextAtomic (Join-Path (Get-DataDir) 'import.txt') ($text + "`r`n")
}

function Read-ImportMark {
    $f = Join-Path (Get-DataDir) 'import.txt'
    if (-not (Test-Path $f)) { return $null }
    $h = @{}
    foreach ($line in [System.IO.File]::ReadAllLines($f)) {
        $i = $line.IndexOf('=')
        if ($i -gt 0) { $h[$line.Substring(0, $i)] = $line.Substring($i + 1) }
    }
    $upTo = ConvertFrom-StateTime $h['upTo']
    if (-not $upTo) { return $null }
    return @{ upTo = $upTo; day = [string]$h['day']; focus = (ConvertTo-Number $h['focus']); blocks = [int](ConvertTo-Number $h['blocks']); water = [int](ConvertTo-Number $h['water']); at = (ConvertFrom-StateTime $h['importedAt']) }
}

# At start, after config.json is read and before the other files are (Lite has closed and saved by then).
# Sets $script:importNote when it imported something (config.json is then read again).
function Import-History {
    $src = Get-ImportSource
    if (-not $src) { return }
    $dir = Get-DataDir
    $again = Join-Path $dir 'import-again.txt'
    try {
        if (-not (Test-Path $script:statsPath) -and -not (Test-Path $script:timelinePath)) {
            # Lite's settings as they are now (this edition has not run yet, so nothing of its own is lost)
            $n = 0
            foreach ($name in @('config.json', 'stats.csv', 'timeline.csv', 'note.txt', 'state.txt', 'timeline.open')) {
                $from = Join-Path $src $name
                if (Test-Path $from) { Copy-Item -LiteralPath $from -Destination (Join-Path $dir $name) -Force; $n++ }
            }
            Save-ImportMark $src (Get-LiteMark $src)
            if (Test-Path $again) { Remove-Item $again -ErrorAction SilentlyContinue }
            Write-Log "Imported the Lite history from $src ($n files)"
            $script:importNote = 'Your Lite history (time per course, stats, timeline, note) is here, and you go on where Lite was.'
        } elseif (Test-Path $again) {
            Remove-Item $again -ErrorAction SilentlyContinue
            Merge-LiteHistory $src
        }
    } catch { Write-Log "Could not import the Lite history: $_" }
}

# Adds what Lite recorded after the last import: its newer timeline lines, its numbers since then,
# a newer note, and its courses and exams that are not here.
function Merge-LiteHistory([string]$src) {
    $mark = Read-ImportMark
    if (-not $mark) { Write-Log 'Import: import.txt is missing, so nothing was added'; return }
    $dir = Get-DataDir
    $have = @{}
    if (Test-Path $script:timelinePath) { foreach ($line in [System.IO.File]::ReadAllLines($script:timelinePath)) { $have[$line] = $true } }
    $add = New-Object System.Collections.Generic.List[string]
    $mins = 0.0
    foreach ($line in [System.IO.File]::ReadAllLines((Join-Path $src 'timeline.csv'))) {
        $f = $line.Split(';')
        if ($f.Length -lt 4 -or $f[0] -eq 'Day' -or $have.ContainsKey($line)) { continue }
        $s = [datetime]::MinValue; $e = [datetime]::MinValue
        if (-not [datetime]::TryParseExact($f[1], 's', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$s)) { continue }
        if (-not [datetime]::TryParseExact($f[2], 's', $script:inv, [System.Globalization.DateTimeStyles]::None, [ref]$e)) { continue }
        # a span that starts where the last import ended is new; a mark (water, block) at that very second is not
        if ($s -gt $mark.upTo -or ($s -eq $mark.upTo -and $e -gt $s)) {
            $add.Add($line)
            if ($f[3] -eq 'focus') { $mins += ($e - $s).TotalMinutes }
        }
    }
    if ($add.Count -gt 0) {
        if (Test-Path $script:timelinePath) { Copy-Item $script:timelinePath (Join-Path $dir 'timeline.before-import.csv') -Force }
        else { [System.IO.File]::WriteAllText($script:timelinePath, "Day;Start;End;Kind`r`n", $script:utf8) }
        [System.IO.File]::AppendAllText($script:timelinePath, (($add -join "`r`n") + "`r`n"), $script:utf8)
    }

    # stats: Lite's numbers since the import are added to the numbers here
    $days = 0
    $liteStats = Join-Path $src 'stats.csv'
    if (Test-Path $liteStats) {
        $lite = Import-StatsFile $liteStats
        $mine = if (Test-Path $script:statsPath) { Import-StatsFile $script:statsPath } else { @{} }
        foreach ($k in @($lite.Keys)) {
            if (-not $mark.day -or $k -lt $mark.day) { continue }
            $l = $lite[$k]
            $df = [double]$l.FocusMinutes; $db = [int]$l.FocusBlocks; $dw = [int]$l.WaterGlasses
            if ($k -eq $mark.day) { $df -= $mark.focus; $db -= $mark.blocks; $dw -= $mark.water }
            if ($df -le 0.01 -and $db -le 0 -and $dw -le 0) { continue }
            $m = $mine[$k]
            if (-not $m) { $m = [pscustomobject]@{ Date = $k; FocusMinutes = 0.0; FocusBlocks = 0; WaterGlasses = 0 }; $mine[$k] = $m }
            $m.FocusMinutes = [double]$m.FocusMinutes + [Math]::Max(0.0, $df)
            $m.FocusBlocks = [int]$m.FocusBlocks + [Math]::Max(0, $db)
            $m.WaterGlasses = [int]$m.WaterGlasses + [Math]::Max(0, $dw)
            $days++
        }
        if ($days -gt 0) { Write-StatsFile $mine }
    }

    # a note written in Lite after the one here
    $liteNote = Join-Path $src 'note.txt'
    if (Test-Path $liteNote) {
        try {
            $ln = @([System.IO.File]::ReadAllLines($liteNote, [System.Text.Encoding]::UTF8))
            $mn = if (Test-Path $script:notePath) { @([System.IO.File]::ReadAllLines($script:notePath, [System.Text.Encoding]::UTF8)) } else { @() }
            $ld = if ($ln.Length -ge 2) { $ln[0].Trim() } else { '' }
            $md = if ($mn.Length -ge 2) { $mn[0].Trim() } else { '' }
            if ($ld -and $ld -gt $md) { Copy-Item $liteNote $script:notePath -Force }
        } catch {}
    }

    Merge-LiteConfig $src
    Save-ImportMark $src (Get-LiteMark $src)
    Write-Log ("Imported new Lite time from {0}: {1} timeline lines, {2} days of stats" -f $src, $add.Count, $days)
    $script:importNote = if ($mins -ge 1) { "Added $(Format-Duration $mins) of focus that Lite recorded since the last import." } else { 'Lite has no new time since the last import.' }
}

# Lite's courses (up to 8 in all) and exams that are not here yet. Runs before config.json is read.
function Merge-LiteConfig([string]$src) {
    try {
        $lite = [System.IO.File]::ReadAllText((Join-Path $src 'config.json'), [System.Text.Encoding]::UTF8) | ConvertFrom-Json
        $mine = [System.IO.File]::ReadAllText($script:configPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    } catch { Write-Log "Import: could not read a config.json: $_"; return }
    $subs = @(@($mine.subjects) | Where-Object { $_ } | ForEach-Object { [string]$_ })
    $n0 = $subs.Length
    foreach ($s in @(@($lite.subjects) | Where-Object { $_ } | ForEach-Object { [string]$_ })) {
        if ($subs -cnotcontains $s -and $subs.Length -lt 8) { $subs += $s }
    }
    if ($subs.Length -gt $n0) { Set-ConfigRaw 'subjects' ('[' + ((@($subs) | ForEach-Object { ConvertTo-JsonString $_ }) -join ', ') + ']') }
    $keys = @{}
    foreach ($e in @($mine.exams)) { if ($e -and $e.name) { $keys["$($e.name)|$(ConvertTo-DayKey ([string]$e.date))"] = $true } }
    $new = @()
    foreach ($e in @($lite.exams)) {
        if (-not $e -or -not $e.name) { continue }
        $k = ConvertTo-DayKey ([string]$e.date)
        if ($k -and -not $keys.ContainsKey("$($e.name)|$k")) { $new += '{ "name": ' + (ConvertTo-JsonString ([string]$e.name)) + ', "date": "' + $k + '" }' }
    }
    if ($new.Length -gt 0) {
        $old = @(@($mine.exams) | Where-Object { $_ -and $_.name } | ForEach-Object { $_ | ConvertTo-Json -Compress })
        Set-ConfigRaw 'exams' ('[' + ((@($old) + @($new)) -join ', ') + ']')
    }
}

# "Import new time from Lite" in Settings: the import happens when the app starts again.
function Request-LiteImport {
    if (-not (Get-ImportSource)) { return }
    [System.IO.File]::WriteAllText((Join-Path (Get-DataDir) 'import-again.txt'), (Get-Date).ToString('s', $script:inv))
    Restart-App
}

# Starts this app again: the new copy asks this one to close (it saves first), then takes over.
function Restart-App {
    if ($script:dryRun) { return }
    $vbs = Join-Path $script:appDir 'Start-StudyTracker.vbs'
    Start-Process -FilePath (Join-Path $env:WINDIR 'System32\wscript.exe') -ArgumentList ('"' + $vbs + '"')
}
