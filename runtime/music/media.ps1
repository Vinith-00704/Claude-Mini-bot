# Mini's media helper for Windows PowerShell 5.1: reads the Windows media list (the one behind the volume pop-up) and
# controls it. Fixed text: nothing a person or a song says is ever put into this script.
#
# stdout, one JSON line each time the list changes (never an unchanged list):
#   {"sessions":[{"id":"<SourceAppUserModelId>","app":"Spotify","title":"...","artist":"...","status":"playing|paused|stopped",
#                 "can":{"play":true,"pause":true,"next":true,"previous":true},"current":true,
#                 "artHash":"<16 hex>","art":"<base64 JPEG>"}]}
#   artHash is on a row while Windows gives that player's current song a picture; art (a JPEG of at most 128 x 128 and 24 KB, as base64)
#   is on the one line where the picture first shows up or changes for that player, never again with the same picture.
# stdin, one JSON line each:
#   {"op":"control","id":"<id>","action":"play|pause|next|previous"}   ->   stdout {"control":"ok|unsupported|none"}
# The helper exits when its stdin closes (the runtime that started it is gone or stopped it).
# It reads titles and the small picture the player itself publishes, nothing else: no audio, no picture from the internet. The picture is read
# only when a song's title or artist changes (and once more about 2 seconds later when it was empty or the same as the song before, because
# players publish it a moment late), never every second, and the read gives up after 2 seconds.

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$artOk = $true
try {
    Add-Type -AssemblyName System.Drawing
    $null = [Windows.Storage.Streams.IRandomAccessStreamWithContentType, Windows.Storage.Streams, ContentType = WindowsRuntime]
    $null = [Windows.Storage.Streams.IInputStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
    # PowerShell cannot pick this extension method for a Windows stream by itself; the method is asked for by its type and called.
    $asRead = [System.IO.WindowsRuntimeStreamExtensions].GetMethod('AsStreamForRead', [Type[]]@([Windows.Storage.Streams.IInputStream]))
    if ($null -eq $asRead) { $artOk = $false }
} catch {
    $artOk = $false
}
$null = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType = WindowsRuntime]
$null = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties, Windows.Media.Control, ContentType = WindowsRuntime]

$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]

# Waits for one Windows async call (at most 3 seconds, or the given milliseconds) and gives its result, or $null.
function Wait-Call($operation, [Type] $type, [int] $ms = 3000) {
    $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation))
    if (-not $task.Wait($ms)) { return $null }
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

# The pictures. State per player id: the song it was read for (title and artist), the picture's hash now ('' for none), how many reads were
# made for that song (at most 2) and when the next is due. A picture is sent once, in $pendingArt, until the line that carries it was written.
$artStates = @{}
$pendingArt = @{}
$sessionsSeen = @()

# The picture of one player's current song as the bytes the player published, or $null (none, too slow, too big). One read is over in 2 seconds.
function Read-Thumbnail($session) {
    $watch2 = [System.Diagnostics.Stopwatch]::StartNew()
    $props = Wait-Call ($session.TryGetMediaPropertiesAsync()) ([Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties]) 1000
    if ($null -eq $props -or $null -eq $props.Thumbnail) { return $null }
    $opened = Wait-Call ($props.Thumbnail.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType]) ([Math]::Max(200, 2000 - [int] $watch2.ElapsedMilliseconds))
    if ($null -eq $opened) { return $null }
    $stream = $asRead.Invoke($null, @($opened))
    try {
        $memory = New-Object System.IO.MemoryStream
        $chunk = New-Object byte[] 16384
        while ($true) {
            $left = 2000 - [int] $watch2.ElapsedMilliseconds
            if ($left -le 0) { return $null }
            $task = $stream.ReadAsync($chunk, 0, $chunk.Length)
            if (-not $task.Wait($left)) { return $null }
            $count = $task.Result
            if ($count -le 0) { break }
            $memory.Write($chunk, 0, $count)
            # A picture this big is not an album cover: give it up.
            if ($memory.Length -gt 6291456) { return $null }
        }
        return , $memory.ToArray()
    } finally {
        try { $stream.Dispose() } catch {}
    }
}

# The bytes of a picture as a JPEG of at most 128 x 128 and 24 KB (base64), or $null when it cannot be made that small.
function ConvertTo-SmallJpeg([byte[]] $bytes) {
    $in = $null; $source = $null; $small = $null; $graphics = $null
    try {
        $in = New-Object System.IO.MemoryStream (, $bytes)
        $source = [System.Drawing.Image]::FromStream($in)
        $width = $source.Width
        $height = $source.Height
        if ($width -lt 1 -or $height -lt 1 -or $width -gt 4096 -or $height -gt 4096) { return $null }
        $scale = [Math]::Min(1.0, 128.0 / [Math]::Max($width, $height))
        $newWidth = [Math]::Max(1, [int] [Math]::Round($width * $scale))
        $newHeight = [Math]::Max(1, [int] [Math]::Round($height * $scale))
        $small = New-Object System.Drawing.Bitmap $newWidth, $newHeight, ([System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $graphics = [System.Drawing.Graphics]::FromImage($small)
        $graphics.Clear([System.Drawing.Color]::Black)
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.DrawImage($source, 0, 0, $newWidth, $newHeight)
        $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' } | Select-Object -First 1
        if ($null -eq $codec) { return $null }
        foreach ($quality in 75, 60, 45, 30) {
            $parameters = New-Object System.Drawing.Imaging.EncoderParameters 1
            $out = New-Object System.IO.MemoryStream
            try {
                $parameters.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), ([long] $quality)
                $small.Save($out, $codec, $parameters)
                if ($out.Length -le 24576) { return [Convert]::ToBase64String($out.ToArray()) }
            } finally {
                $out.Dispose()
                $parameters.Param[0].Dispose()
                $parameters.Dispose()
            }
        }
        return $null
    } catch {
        return $null
    } finally {
        if ($null -ne $graphics) { $graphics.Dispose() }
        if ($null -ne $small) { $small.Dispose() }
        if ($null -ne $source) { $source.Dispose() }
        if ($null -ne $in) { $in.Dispose() }
    }
}

function Get-ShortHash([byte[]] $bytes) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($bytes)) -replace '-', '').Substring(0, 16).ToLowerInvariant() } finally { $sha.Dispose() }
}

# Looks at the players' pictures: at most one picture is read each time this is called, and only for a song not read yet (or its one retry).
function Update-Art() {
    if (-not $artOk) { return }
    $now = $watch.ElapsedMilliseconds
    $seen = @{}
    foreach ($entry in $sessionsSeen) { $seen[$entry.id] = $true }
    foreach ($id in @($artStates.Keys)) { if (-not $seen.ContainsKey($id)) { $artStates.Remove($id) } }
    foreach ($id in @($pendingArt.Keys)) { if (-not $seen.ContainsKey($id)) { $pendingArt.Remove($id) } }
    foreach ($entry in $sessionsSeen) {
        $id = $entry.id
        if (-not $artStates.ContainsKey($id)) { $artStates[$id] = @{ key = $null; hash = ''; tries = 0; due = 0 } }
        $state = $artStates[$id]
        if ($state.key -ne $entry.key) { $state.key = $entry.key; $state.tries = 0; $state.due = 0 }
        if ($entry.key -eq "`n") {
            # No title and no artist: nothing to show a picture for.
            if ($state.hash -ne '') { $state.hash = ''; $pendingArt.Remove($id); $script:nextRead = 0 }
            $state.tries = 2
            continue
        }
        if ($state.tries -ge 2 -or $now -lt $state.due) { continue }
        $state.tries++
        $before = $state.hash
        $retry = $false
        $bytes = $null
        try { $bytes = Read-Thumbnail $entry.session } catch { $bytes = $null }
        if ($null -eq $bytes -or $bytes.Length -eq 0) {
            # Players publish the picture a moment after the title: one more look soon.
            $state.hash = ''
            $retry = $true
        } else {
            $hash = Get-ShortHash $bytes
            if ($hash -eq $before) {
                # The same picture as before: nothing to send, but it may be the last song's still (the next look tells).
                $retry = ($state.tries -lt 2)
            } else {
                $art = ConvertTo-SmallJpeg $bytes
                if ($null -eq $art) { $state.hash = '' } else { $state.hash = $hash; $pendingArt[$id] = $art }
            }
        }
        if ($retry -and $state.tries -lt 2) { $state.due = $now + 2000 } else { $state.tries = 2 }
        if ($state.hash -ne $before) { $script:nextRead = 0 }
        # One picture per call keeps the list and the controls answering.
        break
    }
}

# The list as Windows has it now, as one string of JSON. Titles and artists are text other people wrote: they are only copied.
function Read-List() {
    $currentId = ''
    $current = $manager.GetCurrentSession()
    if ($null -ne $current) { $currentId = $current.SourceAppUserModelId }
    $list = New-Object System.Collections.ArrayList
    $seenNow = New-Object System.Collections.ArrayList
    $withArt = $false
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
            [void] $seenNow.Add(@{ id = $id; key = ($title + "`n" + $artist); session = $session })
            if ($artStates.ContainsKey($id) -and $artStates[$id].hash -ne '') { $item['artHash'] = $artStates[$id].hash }
            [void] $list.Add($item)
        } catch {
            # One player that cannot be read is left out; the others still show.
        }
    }
    $script:sessionsSeen = @($seenNow.ToArray())
    $plain = ConvertTo-Json -InputObject ([ordered]@{ sessions = @($list.ToArray()) }) -Depth 6 -Compress
    # The picture itself goes on the one line after it was read, never on the next ones.
    foreach ($item in $list) {
        if ($pendingArt.ContainsKey($item.id) -and $item.Contains('artHash')) { $item['art'] = $pendingArt[$item.id]; $withArt = $true }
    }
    $full = $plain
    if ($withArt) { $full = ConvertTo-Json -InputObject ([ordered]@{ sessions = @($list.ToArray()) }) -Depth 6 -Compress }
    return @{ plain = $plain; full = $full; withArt = $withArt }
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
            $lists = Read-List
            if ($lists.withArt -or $lists.plain -ne $last) {
                Write-Line $lists.full
                $last = $lists.plain
                if ($lists.withArt) { $pendingArt.Clear() }
            }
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
    # After the controls were answered: at most one picture is read, and the list is looked at again at once when it changed something.
    try { Update-Art } catch {}
    Start-Sleep -Milliseconds 100
}
