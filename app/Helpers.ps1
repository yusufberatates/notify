# Small helpers, config.json writing, notifications.
# Part of Study Tracker: dot-sourced by StudyTracker.ps1 (runs in its script scope).
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.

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
