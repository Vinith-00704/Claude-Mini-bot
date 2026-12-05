# One-time setup of offline speech recognition for Mini Bot (Whisper, run by whisper.cpp), and, on request, of
# voice ID (telling the owner's voice from anyone else's, run by sherpa-onnx).
#
# Downloads two files into %LOCALAPPDATA%\ClaudeMiniBot\speech and checks each against a SHA-256 that is
# pinned here; a file that does not match is deleted and nothing is installed:
#   - whisper-bin-x64.zip (whisper.cpp release b5454, about 9 MB) from github.com/ggml-org/whisper.cpp
#   - ggml-base.en.bin (the English "base" model, about 141 MB) from huggingface.co/ggerganov/whisper.cpp
#     or, with -Model small, ggml-small.en.bin (about 465 MB): slower to answer, noticeably better with accents
# With -VoiceId it installs voice ID instead, into %LOCALAPPDATA%\ClaudeMiniBot\speech\voiceid, the same way:
#   - sherpa-onnx v2.0.3's Windows x64 library archive (about 8 MB) from github.com/k2-fsa/sherpa-onnx, of which
#     only sherpa-onnx-c-api.dll and onnxruntime.dll are kept, each checked against its own pinned SHA-256
#   - 3D-Speaker's CAM++ English speaker model (about 30 MB) from the same project's speaker-recognition release
#   Everything is downloaded and checked first; only when all of it matches is anything put in place.
# Nothing is sent anywhere: these are plain downloads, and recognition afterwards runs on this computer.
#
# Usage: powershell -File install.ps1                  (install or repair)
#        powershell -File install.ps1 -Model small     (also get the bigger, more accurate model)
#        powershell -File install.ps1 -VoiceId         (install voice ID)
#        powershell -File install.ps1 -Check           (only say whether Whisper and voice ID are installed;
#                                                       the exit code is Whisper's, or voice ID's with -VoiceId)

param([switch]$Check, [ValidateSet('base', 'small')][string]$Model = 'base', [switch]$VoiceId)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$base = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { $env:TEMP }
$dir = Join-Path $base 'ClaudeMiniBot\speech'
$exe = Join-Path $dir 'whisper-cli.exe'
$modelFile = Join-Path $dir "ggml-$Model.en.bin"

$engine = @{
  Url    = 'https://github.com/ggml-org/whisper.cpp/releases/download/b5454/whisper-bin-x64.zip'
  Sha256 = '6ba69e3482d7826214f90a6a9c84ca07782aec1e1d0c6a7c30c994fd5d816ccb'
}
$models = @{
  base  = @{ Url = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.en.bin'; Sha256 = 'a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002' }
  small = @{ Url = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.en.bin'; Sha256 = 'c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d' }
}
$weights = $models[$Model]

# Voice ID. The overlay (runtime/overlay/VoiceId.cs) loads these three files by these names.
$voiceDir = Join-Path $dir 'voiceid'
$voiceEngine = @{
  Url    = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/v2.0.3/sherpa-onnx-v2.0.3-win-x64-shared-MT-Release-no-tts-lib.tar.bz2'
  Sha256 = '06bfa330d96cba1963fc7f43df1049db785e0662724a15ff8eb8467d3086db16'
  Folder = 'sherpa-onnx-v2.0.3-win-x64-shared-MT-Release-no-tts-lib/lib'
}
$voiceLibs = [ordered]@{
  'sherpa-onnx-c-api.dll' = '8c1dcee0f9a43defa55c3f7792f664d2766259da097ca47783c161825b5f6b04'
  'onnxruntime.dll'       = '7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25'
}
$voiceModel = @{
  Url    = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx'
  Sha256 = '98daf9bcf1c8abf3db374fec4c27a5eda7c58705bb3f180d057b085a72a88bb5'
  Name   = '3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx'
}

function Test-Installed { (Test-Path $exe) -and (Test-Path $modelFile) }

function Test-VoiceId {
  $names = @($voiceLibs.Keys) + $voiceModel.Name
  @($names | Where-Object { -not (Test-Path (Join-Path $voiceDir $_)) }).Count -eq 0
}

if ($Check) {
  $voiceLine = if (Test-VoiceId) { "voice ID: installed: $voiceDir" } else { 'voice ID: not installed' }
  if ($VoiceId) { $voiceLine; if (Test-VoiceId) { exit 0 } else { exit 1 } }
  $have = @('base', 'small' | Where-Object { Test-Path (Join-Path $dir "ggml-$_.en.bin") })
  if ((Test-Path $exe) -and $have.Count -gt 0) { "installed: $dir (model: $($have -join ', '))"; $voiceLine; exit 0 } else { "not installed"; $voiceLine; exit 1 }
}

function Test-Sha256($file, $expected) {
  $actual = (Get-FileHash -Algorithm SHA256 -Path $file).Hash.ToLowerInvariant()
  if ($actual -ne $expected) {
    Remove-Item $file -Force -ErrorAction SilentlyContinue
    throw "The download does not match the expected checksum ($actual), so it was deleted. Nothing was installed."
  }
}

function Get-Verified($spec, $target) {
  Write-Host "Downloading $($spec.Url)"
  Invoke-WebRequest -Uri $spec.Url -OutFile $target -UseBasicParsing
  Test-Sha256 $target $spec.Sha256
}

if ($VoiceId) {
  if (Test-VoiceId) { Write-Host "Voice ID is installed in $voiceDir"; exit 0 }
  $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
  if (-not (Test-Path $tar)) { throw 'Windows'' own tar.exe was not found, so the engine cannot be unpacked. Nothing was installed.' }
  New-Item -ItemType Directory -Force -Path $voiceDir | Out-Null
  $work = Join-Path $voiceDir 'download'
  if (Test-Path $work) { Remove-Item $work -Recurse -Force }
  New-Item -ItemType Directory -Force -Path $work | Out-Null
  try {
    $archive = Join-Path $work 'engine.tar.bz2'
    Get-Verified $voiceEngine $archive
    $unpacked = Join-Path $work 'engine'
    New-Item -ItemType Directory -Force -Path $unpacked | Out-Null
    # Only the two libraries are taken out of the archive; it carries other programs that are not needed.
    $members = @($voiceLibs.Keys | ForEach-Object { "$($voiceEngine.Folder)/$_" })
    & $tar -xf $archive -C $unpacked @members
    if ($LASTEXITCODE -ne 0) { throw 'The engine archive could not be unpacked. Nothing was installed.' }
    $staged = @()
    foreach ($name in $voiceLibs.Keys) {
      $file = Join-Path $unpacked (($voiceEngine.Folder -replace '/', '\') + "\$name")
      if (-not (Test-Path $file)) { throw "The engine archive does not contain $name. Nothing was installed." }
      Test-Sha256 $file $voiceLibs[$name]
      $staged += @{ From = $file; Name = $name }
    }
    $part = Join-Path $work 'model.onnx'
    Get-Verified $voiceModel $part
    $staged += @{ From = $part; Name = $voiceModel.Name }
    # Everything matched: only now is anything put in place.
    foreach ($item in $staged) { Move-Item $item.From (Join-Path $voiceDir $item.Name) -Force }
  } finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
  }
  if (-not (Test-VoiceId)) { throw 'Voice ID setup did not finish.' }
  Write-Host "Voice ID is installed in $voiceDir"
  exit 0
}

New-Item -ItemType Directory -Force -Path $dir | Out-Null
$work = Join-Path $dir 'download'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $work | Out-Null
try {
  if (-not (Test-Path $exe)) {
    $zip = Join-Path $work 'engine.zip'
    Get-Verified $engine $zip
    $unpacked = Join-Path $work 'engine'
    Expand-Archive -Path $zip -DestinationPath $unpacked -Force
    $found = Get-ChildItem -Path $unpacked -Recurse -Filter 'whisper-cli.exe' | Select-Object -First 1
    if (-not $found) { throw 'The engine archive does not contain whisper-cli.exe.' }
    # Only the command-line program and the libraries beside it; the archive carries many other tools.
    Get-ChildItem -Path $found.DirectoryName -File | Where-Object { $_.Extension -eq '.dll' -or $_.Name -eq 'whisper-cli.exe' } | ForEach-Object {
      Copy-Item $_.FullName -Destination $dir -Force
    }
  }
  if (-not (Test-Path $modelFile)) {
    $part = Join-Path $work 'model.bin'
    Get-Verified $weights $part
    Move-Item $part $modelFile -Force
  }
} finally {
  Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Installed)) { throw 'Setup did not finish.' }
Write-Host "Offline speech recognition is installed in $dir"
