# Mini's media helper for Windows PowerShell 5.1: reads the Windows media list (the one behind the volume pop-up) and
# controls it. Fixed text: nothing a person or a song says is ever put into this script.
#
# stdout, one JSON line each time the list changes (never an unchanged list):
#   {"sessions":[{"id":"<SourceAppUserModelId>","app":"Spotify","title":"...","artist":"...","status":"playing|paused|stopped",
#                 "can":{"play":true,"pause":true,"next":true,"previous":true},"current":true}]}
# stdin, one JSON line each:
#   {"op":"control","id":"<id>","action":"play|pause|next|previous"}   ->   stdout {"control":"ok|unsupported|none"}
# The helper exits when its stdin closes (the runtime that started it is gone or stopped it).
# It reads titles and nothing else: no album art, no audio.

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType = WindowsRuntime]
$null = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties, Windows.Media.Control, ContentType = WindowsRuntime]

$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]

# Waits for one Windows async call (at most 3 seconds) and gives its result, or $null.
function Wait-Call($operation, [Type] $type) {
    $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation))
    if (-not $task.Wait(3000)) { return $null }
    return $task.Result
}

$managerType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager]
$manager = Wait-Call ($managerType::RequestAsync()) $managerType
if ($null -eq $manager) { [Console]::Error.WriteLine('no media manager'); exit 1 }

$stdout = [Console]::OpenStandardOutput()
$utf8 = New-Object System.Text.UTF8Encoding $false
function Write-Line([string] $text) {
    $bytes = $utf8.GetBytes($text + "`n")
    $stdout.Write($bytes, 0, $bytes.Length)
    $stdout.Flush()
}

# "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" -> "Spotify"; "Chrome" -> "Chrome"; "Spotify.exe" -> "Spotify".
function Get-AppName([string] $id) {
    $name = $id
    $bang = $name.LastIndexOf('!')
    if ($bang -ge 0) { $name = $name.Substring($bang + 1) }
    $underscore = $name.IndexOf('_')
    if ($underscore -gt 0) { $name = $name.Substring(0, $underscore) }
    $name = $name -replace '(?i)\.exe$', ''
    $dot = $name.LastIndexOf('.')
    if ($dot -ge 0 -and $dot -lt $name.Length - 1) { $name = $name.Substring($dot + 1) }
    $name = $name.Trim()
    if ($name.Length -eq 0) { return $id }
    return $name
}

# One title, artist or app name is never longer than this, so a huge one cannot make a huge line.
function Limit-Text([string] $text) {
    if ($null -eq $text) { return '' }
    if ($text.Length -gt 300) { return $text.Substring(0, 300) }
    return $text
}

function Get-StatusName($session) {
    switch ([int] $session.GetPlaybackInfo().PlaybackStatus) {
        4 { return 'playing' }
        5 { return 'paused' }
        default { return 'stopped' }
    }
}

# The list as Windows has it now, as one string of JSON. Titles and artists are text other people wrote: they are only copied.
function Read-List() {
    $currentId = ''
    $current = $manager.GetCurrentSession()
    if ($null -ne $current) { $currentId = $current.SourceAppUserModelId }
    $list = New-Object System.Collections.ArrayList
    foreach ($session in $manager.GetSessions()) {
        try {
            $title = ''
            $artist = ''
            $props = Wait-Call ($session.TryGetMediaPropertiesAsync()) ([Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties])
            if ($null -ne $props) { $title = Limit-Text ([string] $props.Title); $artist = Limit-Text ([string] $props.Artist) }
            $controls = $session.GetPlaybackInfo().Controls
            $id = [string] $session.SourceAppUserModelId
            $item = [ordered]@{
                id      = $id
                app     = (Limit-Text (Get-AppName $id))
                title   = $title
                artist  = $artist
                status  = (Get-StatusName $session)
                can     = [ordered]@{ play = [bool] $controls.IsPlayEnabled; pause = [bool] $controls.IsPauseEnabled; next = [bool] $controls.IsNextEnabled; previous = [bool] $controls.IsPreviousEnabled }
                current = ($id -eq $currentId)
            }
            [void] $list.Add($item)
        } catch {
            # One player that cannot be read is left out; the others still show.
        }
    }
    return ConvertTo-Json -InputObject ([ordered]@{ sessions = @($list.ToArray()) }) -Depth 6 -Compress
}

# One control, matched against the live list by equality of the id; the action only from the fixed set.
function Invoke-Control([string] $id, [string] $action) {
    if ($action -notin @('play', 'pause', 'next', 'previous')) { return 'unsupported' }
    $target = $null
    foreach ($session in $manager.GetSessions()) {
        if ([string] $session.SourceAppUserModelId -ceq $id) { $target = $session; break }
    }
    if ($null -eq $target) { return 'none' }
    $controls = $target.GetPlaybackInfo().Controls
    $ok = $false
    if ($action -eq 'play') { if (-not $controls.IsPlayEnabled) { return 'unsupported' }; $ok = Wait-Call ($target.TryPlayAsync()) ([bool]) }
    elseif ($action -eq 'pause') { if (-not $controls.IsPauseEnabled) { return 'unsupported' }; $ok = Wait-Call ($target.TryPauseAsync()) ([bool]) }
    elseif ($action -eq 'next') { if (-not $controls.IsNextEnabled) { return 'unsupported' }; $ok = Wait-Call ($target.TrySkipNextAsync()) ([bool]) }
    else { if (-not $controls.IsPreviousEnabled) { return 'unsupported' }; $ok = Wait-Call ($target.TrySkipPreviousAsync()) ([bool]) }
    if ($ok -eq $true) { return 'ok' }
    return 'unsupported'
}

$stdin = [Console]::OpenStandardInput()
$buffer = New-Object byte[] 4096
$pending = New-Object System.Collections.Generic.List[byte]
$read = $stdin.ReadAsync($buffer, 0, $buffer.Length)
$last = $null
$nextRead = 0
$watch = [System.Diagnostics.Stopwatch]::StartNew()

while ($true) {
    # The look comes first, so even a helper whose standard input is already closed says what is playing once.
    if ($watch.ElapsedMilliseconds -ge $nextRead) {
        try {
            $json = Read-List
            if ($json -ne $last) { Write-Line $json; $last = $json }
        } catch {
            # Windows could not give the list this time; the next look tries again.
        }
        $nextRead = $watch.ElapsedMilliseconds + 1000
    }
    # Standard input closing is the signal to go (the runtime stopped, or was killed).
    if ($read.IsCompleted) {
        $count = 0
        try { $count = $read.Result } catch { $count = 0 }
        if ($count -le 0) { break }
        for ($i = 0; $i -lt $count; $i++) { $pending.Add($buffer[$i]) }
        while ($true) {
            $newline = $pending.IndexOf([byte] 10)
            if ($newline -lt 0) { break }
            $lineBytes = $pending.GetRange(0, $newline).ToArray()
            $pending.RemoveRange(0, $newline + 1)
            $line = $utf8.GetString($lineBytes).Trim()
            if ($line.Length -eq 0) { continue }
            $answer = 'none'
            try {
                $command = ConvertFrom-Json -InputObject $line
                if ($command.op -eq 'control' -and $command.id -is [string] -and $command.action -is [string]) {
                    $answer = Invoke-Control $command.id $command.action
                }
            } catch {
                $answer = 'none'
            }
            Write-Line ('{"control":"' + $answer + '"}')
            # The player takes a moment to change: look again soon, not at the next second.
            $nextRead = [Math]::Min($nextRead, $watch.ElapsedMilliseconds + 300)
        }
        if ($pending.Count -gt 65536) { $pending.Clear() }
        $read = $stdin.ReadAsync($buffer, 0, $buffer.Length)
    }
    Start-Sleep -Milliseconds 100
}
