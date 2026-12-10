# Renders Mini Bot poses to one PNG contact sheet, offscreen, from a compiled overlay DLL.
#
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File render-poses.ps1 -Dll <overlay-check.dll> -Frames <frames.json> -Out <poses.png> [-Size small|medium|large] [-Scale 3] [-Avatar clawd]
#
# frames.json is an array of { "label": "...", "pose": { <PoseOverride field>: <value>, ... } }. A frame without "pose" is the
# plain resting bot. Field names are PoseOverride's (Painter.cs); unknown names stop the run with their name.
param(
  [Parameter(Mandatory = $true)][string]$Dll,
  [Parameter(Mandatory = $true)][string]$Frames,
  [Parameter(Mandatory = $true)][string]$Out,
  [string]$Size = 'medium',
  [int]$Scale = 3,
  [string]$Avatar = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Path $Dll
[MiniBot.Ui]::Init()

$list = Get-Content -Raw -Path $Frames | ConvertFrom-Json
function New-Look {
  $l = New-Object MiniBot.Look
  $l.Size = $Size
  $l.Idle = 'none'
  if ($Avatar -ne '') { $l.Avatar = $Avatar }
  return $l
}

$probe = [MiniBot.Painter]::RenderWindow((New-Look), 'idle', $false, 0.0, $false)
$w = $probe.Width; $h = $probe.Height; $probe.Dispose()
$cols = [Math]::Min(4, [Math]::Max(1, $list.Count))
$rows = [Math]::Ceiling($list.Count / $cols)
$cw = $w * $Scale; $ch = $h * $Scale + 22
$sheet = New-Object System.Drawing.Bitmap ($cols * $cw), ($rows * $ch)
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::FromArgb(40, 44, 52))
$g.InterpolationMode = 'NearestNeighbor'
$g.PixelOffsetMode = 'Half'
$font = New-Object System.Drawing.Font 'Segoe UI', 9
$i = 0
foreach ($f in $list) {
  $look = New-Look
  if ($null -ne $f.pose) {
    $p = New-Object MiniBot.PoseOverride
    foreach ($prop in $f.pose.PSObject.Properties) {
      if (-not ($p.GetType().GetField($prop.Name))) { throw "PoseOverride has no field '$($prop.Name)'" }
      $p.($prop.Name) = $prop.Value
    }
    $look.Override = $p
  }
  $bmp = [MiniBot.Painter]::RenderWindow($look, 'idle', $false, 0.0, $false)
  $x = ($i % $cols) * $cw
  $y = [Math]::Floor($i / $cols) * $ch
  $g.DrawImage($bmp, $x, $y + 20, $bmp.Width * $Scale, $bmp.Height * $Scale)
  $g.DrawString([string]$f.label, $font, [System.Drawing.Brushes]::White, $x + 4, $y + 2)
  $bmp.Dispose()
  $i++
}
$g.Dispose()
$sheet.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()
"saved $Out ($($list.Count) frames, ${w}x${h} each, size $Size)"
