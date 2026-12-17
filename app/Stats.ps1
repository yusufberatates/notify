# Daily stats (stats.csv).
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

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
    try {
        Write-StatsFile $script:history
        $script:statsDirty = $false
    } catch { Write-Log "Could not save stats (is stats.csv open in another program?): $_" }
    $script:statsSavedAt = Get-Now
}

# Writes a table keyed by yyyy-MM-dd to stats.csv (the old file is kept as stats.csv.bak).
function Write-StatsFile($h) {
    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append("`"Date`";`"FocusMinutes`";`"FocusBlocks`";`"WaterGlasses`"`r`n")
    foreach ($key in @($h.Keys | Sort-Object)) {
        $r = $h[$key]
        $null = $sb.Append(("`"{0}`";`"{1}`";`"{2}`";`"{3}`"`r`n" -f $key, [int][Math]::Round([double]$r.FocusMinutes), [int]$r.FocusBlocks, [int]$r.WaterGlasses))
    }
    Write-TextAtomic $script:statsPath $sb.ToString() $true ($script:statsPath + '.bak')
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
