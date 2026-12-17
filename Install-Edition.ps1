# Installs or updates an edition of Study Tracker (lite, plus, pro) in its own folder.
#
#   .\Install-Edition.ps1 -Edition plus -Dest "C:\Users\you\Study Tracker Plus" -ImportFrom "C:\Users\you\Notifications"
#
# The code is copied (an update replaces it); config.json and your data in that folder are kept.
# -ImportFrom  Lite's folder: its config.json is copied once, and at the first start the new edition copies
#              Lite's history (stats, timeline, note), so you go on where Lite was. Settings can import
#              Lite's newer time again later.
# -Startup     Start this edition when you sign in to Windows (instead of the other editions).
# -Start       Start it now. A copy that is running (of any edition) saves and hands over to it.
# Keep this file ASCII-only: Windows PowerShell 5.1 reads it with the ANSI code page.
param(
    [ValidateSet('lite', 'plus', 'pro')][string]$Edition = 'plus',
    [Parameter(Mandatory = $true)][string]$Dest,
    [string]$ImportFrom,
    [switch]$Startup,
    [switch]$Start
)
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$destFull = [IO.Path]::GetFullPath($Dest).TrimEnd('\')
if ([IO.Path]::GetFullPath($src).TrimEnd('\') -eq $destFull) { throw 'Dest must be another folder than this one.' }
if ($ImportFrom -and -not (Test-Path (Join-Path $ImportFrom 'config.json'))) { throw "There is no config.json in $ImportFrom" }

foreach ($d in @($destFull, (Join-Path $destFull 'app'), (Join-Path $destFull 'ui'))) { if (-not (Test-Path $d)) { $null = New-Item -ItemType Directory -Path $d } }
# the code: replaced, and code files that are no longer in this version are removed
foreach ($part in @(@('app', '*.ps1'), @('ui', '*.cs'))) {
    $from = Join-Path $src $part[0]; $to = Join-Path $destFull $part[0]
    Get-ChildItem -Path $to -Filter $part[1] | Where-Object { -not (Test-Path (Join-Path $from $_.Name)) } | Remove-Item
    Copy-Item -Path (Join-Path $from $part[1]) -Destination $to -Force
}
foreach ($f in @('StudyTracker.ps1', 'Start-StudyTracker.vbs', 'Install-Startup.ps1', 'Install-Edition.ps1', 'README.md')) {
    Copy-Item -Path (Join-Path $src $f) -Destination $destFull -Force
}
[IO.File]::WriteAllText((Join-Path $destFull 'edition.txt'), $Edition)

$cfg = Join-Path $destFull 'config.json'
if (-not (Test-Path $cfg)) {
    $from = if ($ImportFrom) { Join-Path $ImportFrom 'config.json' } else { Join-Path $src 'config.json' }
    Copy-Item -Path $from -Destination $cfg
}
if ($ImportFrom) { [IO.File]::WriteAllText((Join-Path $destFull 'import-from.txt'), [IO.Path]::GetFullPath($ImportFrom).TrimEnd('\')) }
"Installed Study Tracker $Edition in $destFull"

if ($Startup) { & (Join-Path $destFull 'Install-Startup.ps1') }
if ($Start) {
    Start-Process -FilePath (Join-Path $env:WINDIR 'System32\wscript.exe') -ArgumentList ('"' + (Join-Path $destFull 'Start-StudyTracker.vbs') + '"')
    'Started. A copy that was running hands over within 15 seconds.'
}
