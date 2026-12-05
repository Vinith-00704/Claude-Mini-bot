// `/mini-bot speech`: offline speech recognition (Whisper) for the microphone, and voice ID.
//
// The bot works without it, with Windows' own recognizer, which is far less accurate.
// Setting it up is a one-time download of a small program and a model, checked against
// fixed checksums (runtime/speech/install.ps1). Nothing is downloaded without a yes.
// `/mini-bot speech install voiceid` adds voice ID (sherpa-onnx and a speaker model), which
// lets Mini tell the owner's voice from anyone else's, the same way.

import { confirm } from './prompts'
import type { Engine } from './types'

const HINTS = 'Ask for more accuracy with a bigger model: /mini-bot speech install small (465 MB).'

async function runInstaller($: Engine, extra: string[], timeoutMs: number) {
  const script = `${$.plugin.root}/runtime/speech/install.ps1`
  return $.process.run(['powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script, ...extra], { timeoutMs })
}

function lastLines(text: string | undefined, count: number): string {
  return (text ?? '').trim().split(/\r?\n/).slice(-count).join('\n')
}

/** The line of `install.ps1 -Check` output that starts with `prefix`, or ''. */
function lineStarting(text: string | undefined, prefix: string): string {
  return (text ?? '').split(/\r?\n/).map(line => line.trim()).find(line => line.startsWith(prefix)) ?? ''
}

const VOICE_ID_OFF = 'Voice ID (telling your voice from other people\'s) is not set up: /mini-bot speech install voiceid (about 40 MB, one time).'

function voiceIdLine(stdout: string | undefined): string {
  return lineStarting(stdout, 'voice ID: installed') !== '' ? 'Voice ID is set up.' : VOICE_ID_OFF
}

async function installVoiceId($: Engine): Promise<string> {
  const sure = await confirm(
    $,
    'Download voice ID? This fetches the sherpa-onnx engine (8 MB, from github.com/k2-fsa) and an English speaker model (30 MB, from the same project), checks them against fixed checksums, and keeps them in %LOCALAPPDATA%\\ClaudeMiniBot\\speech\\voiceid. It lets Mini tell your voice from other people\'s; your voice never leaves this computer for it.',
    'Download',
    'Not now',
    'Voice ID setup',
  )
  if (sure === undefined) return 'Setting up voice ID needs someone at the prompt to say yes, so nothing was downloaded.'
  if (!sure) return 'Nothing was downloaded.'
  try {
    const done = await runInstaller($, ['-VoiceId'], 600_000)
    if (done.exitCode !== 0) return `Voice ID setup did not finish:\n${lastLines(done.stderr || done.stdout, 4)}`
    return `Voice ID is ready. Teach it your voice on the Voice page of the bot's Customize window.\n${lastLines(done.stdout, 1)}`
  } catch {
    return 'Voice ID setup did not finish: it took too long or PowerShell could not run it. Try again, or run runtime/speech/install.ps1 -VoiceId yourself.'
  }
}

export async function speechCommand($: Engine, args: string[]): Promise<string> {
  const [verb, size] = args
  if (verb === undefined || verb === 'status') {
    try {
      const checked = await runInstaller($, ['-Check'], 20_000)
      const voiceId = voiceIdLine(checked.stdout)
      if (checked.exitCode === 0) return `Offline speech recognition (Whisper) is set up.\n${lineStarting(checked.stdout, 'installed:')}\n${HINTS}\n${voiceId}`
      return `The microphone is using Windows' basic recognizer, which is not very accurate.\nFor much better results, set up offline Whisper: /mini-bot speech install (about 150 MB, one time; the audio never leaves this computer).\n${voiceId}`
    } catch {
      return 'Could not check speech recognition: PowerShell did not run.'
    }
  }
  if (verb !== 'install') return 'Use: /mini-bot speech [status | install [small | voiceid]]'
  if (size === 'voiceid') return installVoiceId($)
  if (size !== undefined && size !== 'small' && size !== 'base') return 'Use: /mini-bot speech install [base | small | voiceid]'
  const model = size === 'small' ? 'small' : 'base'
  const megabytes = model === 'small' ? '465 MB' : '141 MB'
  const sure = await confirm(
    $,
    `Download offline speech recognition? This fetches whisper.cpp (9 MB, from github.com/ggml-org) and the English "${model}" model (${megabytes}, from huggingface.co/ggerganov), checks both against fixed checksums, and keeps them in %LOCALAPPDATA%\\ClaudeMiniBot\\speech. After that the microphone is recognized on this computer and nothing is sent anywhere.`,
    'Download',
    'Not now',
    'Speech setup',
  )
  if (sure === undefined) return 'Setting up speech needs someone at the prompt to say yes, so nothing was downloaded.'
  if (!sure) return 'Nothing was downloaded.'
  try {
    const done = await runInstaller($, ['-Model', model], 600_000)
    if (done.exitCode !== 0) return `Speech setup did not finish:\n${lastLines(done.stderr || done.stdout, 4)}`
    return `Offline speech recognition is ready. It is used from the next time you use the microphone; no restart is needed.\n${lastLines(done.stdout, 1)}`
  } catch {
    return 'Speech setup did not finish: it took too long or PowerShell could not run it. Try again, or run runtime/speech/install.ps1 yourself.'
  }
}
