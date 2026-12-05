// `/mini-bot` and its typed subcommands. With no arguments it opens the menu;
// everything the menu does can also be typed, which is also what works where
// no one can answer a dialog.

import { assistantCommand, autostartCommand, designCommand, fullAccessCommand, listenCommand, routinesCommand, addRoutineCommand, describeAssistant, summarizeCommand, teachCommand, terminalCommand } from './assistant'
import { botMenu, createBot } from './bot-menu'
import { isRuntimeOutdated } from './bridge'
import { connect, getState, request } from './client'
import { controlLog, stopControl } from './computer'
import { loadConfig } from './config'
import { commit, commitField, startRuntime, stopRuntime } from './lifecycle'
import { mainMenu } from './menu'
import { describeAccess, grantAccess, parseKind, revokeAccess, revokeAll } from './permissions'
import { permissionsMenu } from './permissions-menu'
import { notOnPhone } from './phone'
import { platformOf } from './platform'
import { activeProfile, createProfile, deleteProfile, findProfile, renameProfile, selectProfile, type Result } from './profiles'
import { confirm, pick } from './prompts'
import { currentValue, findField, FIELDS, GROUPS } from './fields'
import { settingsMenu } from './settings-menu'
import { speechCommand } from './speech'
import { refreshStatus } from './status'
import { updateCommand } from './update'
import { setVisible, toggleVisible } from './visibility'
import { MIN_RUNTIME_VERSION, type Engine } from './types'

export const tokenize = (input: string): string[] =>
  [...input.matchAll(/"([^"]*)"|(\S+)/g)].map(m => (m[1] ?? m[2])!)

const HELP = `Mini Bot: your floating character. Claude Code stays the intelligence.

  /mini-bot                         open the menu
  /mini-bot hide | show | toggle    hide or restore the character (Claude Code stays connected)
  /mini-bot on | off                turn Mini on, or off until you turn it on or the PC restarts (start and stop mean the same)
  /mini-bot autostart [on|off]      whether Mini starts with your PC
  /mini-bot assistant [on|off|restart|show]  Mini's own Claude Code session in the background
  /mini-bot listen [on|off]         listen for the bot's name ("Hey Mini")
  /mini-bot full-access [on|off]    let Claude use your mouse and keyboard in any app without asking about each step (it still asks before deleting, adding or sending)
  /mini-bot routines [remove <n>]   your reminders and routines
  /mini-bot remind "<when>" <text>  a reminder, e.g. remind "in 20 minutes" stretch
  /mini-bot routine "<when>" <text> a prompt for Claude at a time, e.g. routine "daily 09:00" brief me
  /mini-bot status                  what is running, which bot, what access is in use
  /mini-bot settings [list]         change settings in a menu, or list them
  /mini-bot set <field> <value>     e.g. set opacity 70, set size large, set position bottom-left, set panel-size 520x300
  /mini-bot permissions             see, grant or revoke screen, microphone and computer access
  /mini-bot permissions grant|revoke <screen|microphone|computer|all>
  /mini-bot screenshot              snip part of the screen and ask Claude about it
  /mini-bot summarize [what for]    have Claude read the page in front and sum it up
  /mini-bot design <description>    make a new bot from your words, e.g. design a sleepy blue owl, calm and brief
  /mini-bot teach <words>           teach Mini a move, e.g. teach moonwalk when you're bored
  /mini-bot terminal                open Claude Code's own window beside the bot (Mini's own session)
  /mini-bot speech [install [small | voiceid]]  check, or set up, offline speech recognition or voice ID
  /mini-bot update                  is a newer version out on GitHub, and how to install it
  /mini-bot control stop            take the mouse and keyboard back from Claude at once
  /mini-bot log                     what Claude did the last time it used your mouse and keyboard
  /mini-bot switch [name]           change to another bot (a list if no name)
  /mini-bot create [name]           make a new bot
  /mini-bot bot                     choose, create, rename, customize or delete bots
  /mini-bot bot list | use <name> | new <name> [--copy] | rename <name> <new> | customize <name> | delete <name>

The floating bot works without these: click it to type a prompt or use the
microphone, drag it to move it, right-click it for hide, settings and permissions.`

async function describeStatus($: Engine): Promise<string> {
  const [config, state] = await Promise.all([loadConfig($), getState($)])
  const profile = activeProfile(config)
  const shown = state ? state.overlay.visible : config.visible
  const lines = [
    `Mini Bot is ${state ? 'running' : 'stopped'} and ${shown ? 'visible' : 'hidden'}. Active bot: ${profile.name} (${describeLook(profile)}).`,
    ...describeAccess(state),
  ]
  if (config.hotkey.toggle !== 'off') {
    // A companion started before the shortcut existed does not have it until it restarts.
    lines.push(
      state && !state.config.hotkey
        ? `Shortcut ${config.hotkey.toggle} works after /mini-bot stop and /mini-bot start.`
        : state?.hotkey?.ok === false
          ? `Hide/show shortcut ${config.hotkey.toggle} does not work: another program already uses it. Pick another with /mini-bot set hotkey ctrl+alt+j.`
          : `Hide/show shortcut: ${config.hotkey.toggle} (/mini-bot set hotkey changes it).`,
    )
  }
  for (const [name, what] of [['summarize', 'Summarize the page in front'], ['terminal', "Open Claude Code's own window"]] as const) {
    const key = config.hotkey[name]
    if (key === 'off') continue
    lines.push(state?.keys?.[name]?.ok === false ? `${what}: ${key} does not work, another program already uses it. Pick another with /mini-bot set ${name}-key ctrl+alt+j.` : `${what}: ${key} (/mini-bot set ${name}-key changes it).`)
  }
  lines.push(...describeAssistant(state))
  const control = state?.computer
  if (control && control.status !== 'off') {
    lines.push(
      control.status === 'asking'
        ? 'Computer control: Claude is asking for it in the bot.'
        : `Computer control: ${control.status === 'paused' ? 'paused (you took over)' : 'Claude is using your mouse and keyboard'} for "${control.task}" (${control.actions} steps so far). /mini-bot control stop ends it; so does ${config.computer.stopKey}.`,
    )
  } else if (control?.last) {
    lines.push(`Computer control: off. Last time: "${control.last.task}", ${control.last.actions} steps, ended because ${control.last.endedReason}. /mini-bot log has the steps.`)
  }
  if (state?.session) lines.push('Session model: ' + state.session.name + (state.session.effort ? ', effort ' + state.session.effort : '') + '.')
  if (state && (state.version < MIN_RUNTIME_VERSION || isRuntimeOutdated())) {
    lines.push('The companion is an older version and cannot carry prompts from the floating bot: /mini-bot stop, then /mini-bot start.')
  } else if (state) {
    lines.push(`Prompts from the floating bot: ${state.bridge.connected ? 'connected to this session' : 'not connected yet (give it a moment)'}.`)
  }
  if (state && state.version < 3) lines.push('The companion is from before the bot could list slash commands when you type /: /mini-bot stop, then /mini-bot start.')
  return lines.join('\n')
}

/** A bot's look in a few words, for lists. */
function describeLook(profile: { avatar: string; appearance: { skin: string } }): string {
  return profile.avatar === 'custom' ? 'its own pixel art' : `${profile.avatar}, ${profile.appearance.skin}`
}

async function listSettings($: Engine): Promise<string> {
  const config = await loadConfig($)
  const lines = GROUPS.map(group => {
    const fields = FIELDS.filter(f => f.group === group.id)
    return `${group.label}\n${fields.map(f => `  ${f.id}: ${currentValue(f, config)}${f.options ? `  [${f.options.join(' | ')}]` : ''}`).join('\n')}`
  })
  return `Settings for ${activeProfile(config).name}:\n${lines.join('\n')}`
}

async function setField($: Engine, args: string[]): Promise<string> {
  // A setting's name may be typed as it is said, in words: "summarize key" is summarize-key. The longest name that fits is taken.
  let named = 0
  for (let n = Math.min(args.length, 3); n >= 1 && named === 0; n--) if (findField(args.slice(0, n).join('-'))) named = n
  const field = named ? findField(args.slice(0, named).join('-')) : undefined
  if (!field) return `No setting called "${args[0] ?? ''}". /mini-bot settings list shows them.`
  const value = args.slice(named).join(' ')
  if (!value) return `Give ${field.id} a value${field.id.endsWith('-key') ? ', like ctrl+alt+g' : ''}. /mini-bot settings list shows the choices.`
  const config = await loadConfig($)
  const applied = field.apply(config, config.activeProfileId, value)
  if ('error' in applied) return applied.error
  const refused = await commitField($, field, applied)
  if (refused) return refused
  return `${field.label} is now ${currentValue(field, applied.config)}.`
}

async function permissions($: Engine, args: string[]): Promise<string> {
  const [verb, what] = args
  if (verb === undefined) {
    await permissionsMenu($)
    return describeAccess(await getState($)).join('\n')
  }
  if (verb === 'status') return describeAccess(await getState($)).join('\n')
  if (verb !== 'grant' && verb !== 'revoke') return 'Use: /mini-bot permissions [status | grant <kind> | revoke <kind|all>]'
  if (verb === 'revoke' && what === 'all') return revokeAll($)
  const kind = parseKind(what ?? '')
  if (!kind) return `Which access? screen, microphone or computer${verb === 'revoke' ? ', or all' : ''}.`
  return verb === 'grant' ? grantAccess($, kind) : revokeAccess($, kind)
}

async function finish($: Engine, result: Result): Promise<string> {
  if ('error' in result) return result.error
  await commit($, result.config)
  return result.message
}

async function bots($: Engine, args: string[]): Promise<string> {
  const [verb, ...rest] = args
  const config = await loadConfig($)
  if (verb === undefined) {
    await botMenu($)
    return 'Bot menu closed.'
  }
  if (verb === 'list') return config.profiles.map(p => `${p.id === config.activeProfileId ? '* ' : '  '}${p.name} (${describeLook(p)})`).join('\n')
  if (verb === 'new') {
    const copy = rest.includes('--copy')
    const name = rest.filter(w => w !== '--copy').join(' ')
    if (name === '') {
      await createBot($, config)
      return 'Done.'
    }
    return finish($, createProfile(config, name, copy ? config.activeProfileId : undefined))
  }
  const target = findProfile(config, rest[0] ?? '')
  if (!target) return `No bot called "${rest[0] ?? ''}". /mini-bot bot list shows them.`
  if (verb === 'use') return finish($, selectProfile(config, target.id))
  if (verb === 'rename') return finish($, renameProfile(config, target.id, rest.slice(1).join(' ')))
  if (verb === 'customize') {
    await settingsMenu($, { profileId: target.id, groups: GROUPS.filter(g => ['name', 'look', 'animation', 'size-position', 'opacity', 'personality'].includes(g.id)) })
    return `Finished customizing ${target.name}.`
  }
  if (verb === 'delete') {
    const sure = await confirm($, `Delete ${target.name}? This cannot be undone. Your Claude Code session is not affected.`, `Delete ${target.name}`, 'Keep it', 'Delete bot')
    if (sure === undefined) return 'Deleting needs someone at the prompt to confirm, so nothing was deleted.'
    return sure ? finish($, deleteProfile(config, target.id)) : `Kept ${target.name}.`
  }
  return 'Use: /mini-bot bot [list | use | new | rename | customize | delete]'
}

async function askForScreenshot($: Engine): Promise<string> {
  const link = await connect($)
  if (!link) return 'Mini Bot is not running, so it cannot take a screenshot. Start it first: /mini-bot start.'
  const reply = await request($, link, 'POST', '/v1/overlay/request', { action: 'screenshot' })
  if (!reply.ok) {
    return reply.status === 404
      ? 'The companion is an older version without screenshots: /mini-bot stop, then /mini-bot start.'
      : `Could not ask for a screenshot: ${reply.error}.`
  }
  return 'Select an area on screen (or click a window, or press Enter for the whole screen). Choose Ask Claude to send it here.'
}

async function switchBot($: Engine, args: string[]): Promise<string> {
  if (args.length > 0) return bots($, ['use', ...args])
  const config = await loadConfig($)
  const picked = await pick(
    $,
    'Switch to which bot?',
    config.profiles.map(p => ({ label: p.name + (p.id === config.activeProfileId ? ' (active)' : ''), value: p.id })),
    'Switch bot',
  )
  if (!picked || 'typed' in picked) return 'No bot chosen, so nothing changed.'
  return finish($, selectProfile(config, picked.value))
}

export async function runCommand($: Engine, input: string): Promise<string> {
  const [verb = '', ...args] = tokenize(input)
  // On the phone, what has no use there says so in one line; everything else works as on the PC.
  if ((await platformOf($)) === 'android') {
    const refused = notOnPhone(verb)
    if (refused !== null) return refused
  }
  const text = await (async () => {
    switch (verb.toLowerCase()) {
      case '':
        return mainMenu($)
      case 'help':
        return HELP
      case 'status':
        return describeStatus($)
      case 'hide':
        return setVisible($, false)
      case 'show':
      case 'unhide':
        return setVisible($, true)
      case 'toggle':
        return toggleVisible($)
      case 'screenshot':
      case 'snip':
        return askForScreenshot($)
      case 'summarize':
      case 'summarise':
      case 'summary':
        return summarizeCommand($, args)
      case 'design':
        return designCommand($, args)
      case 'teach':
        return teachCommand($, args)
      case 'terminal':
      case 'claude':
      case 'cli':
        return terminalCommand($)
      case 'speech':
      case 'voice':
        return speechCommand($, args)
      case 'update':
      case 'version':
        return updateCommand($)
      case 'control':
        return args[0] === 'stop' || args[0] === 'off' ? stopControl($) : 'Computer control starts when you ask Claude to do something on your PC and allow it in the bot. /mini-bot control stop ends it, /mini-bot log shows what was done.'
      case 'log':
        return controlLog($)
      case 'start':
      case 'on':
        return (await startRuntime($)).message
      case 'stop':
      case 'off':
        return (await stopRuntime($)).message
      case 'autostart':
      case 'pc-start':
        return autostartCommand($, args)
      case 'assistant':
      case 'session':
        return assistantCommand($, args)
      case 'listen':
      case 'wake':
        return listenCommand($, args)
      case 'full-access':
      case 'fullaccess':
        return fullAccessCommand($, args)
      case 'routines':
        return routinesCommand($, args)
      case 'remind':
        return addRoutineCommand($, 'say', args)
      case 'routine':
        return addRoutineCommand($, 'ask', args)
      case 'settings':
        if (args[0] === 'list') return listSettings($)
        await settingsMenu($)
        return 'Settings closed.'
      case 'set':
        return setField($, args)
      case 'permissions':
      case 'permission':
        return permissions($, args)
      case 'bot':
      case 'profile':
        return bots($, args)
      case 'switch':
      case 'use':
        return switchBot($, args)
      case 'create':
      case 'new':
        return bots($, ['new', ...args])
      default:
        return `Unknown option "${verb}".\n\n${HELP}`
    }
  })()
  await refreshStatus($)
  return text
}
