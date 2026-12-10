// Every setting the person can change, described once.
//
// The interactive menus and `/mini-bot set <field> <value>` both read this
// table, so a setting is added in one place. A field either belongs to a bot
// (`profile`: it travels with that bot) or to the whole companion (`global`).
// Changes go through the same patch functions the floating UI's go through.

import { activeProfile, patchProfile, patchSettings } from './profiles'
import { defaultProfile } from './config'
import {
  ACCENTS,
  ANCHORS,
  appName,
  AVATARS,
  BRIEFING_DAYS,
  CARD_HOLDS,
  CONTROL_ACTIONS_RANGE,
  CONTROL_LEVELS,
  CONTROL_MINUTES_RANGE,
  CUSTOM_AVATAR,
  DEFAULT_HOTKEY,
  DEFAULT_LOOK_KEY,
  DEFAULT_STOP_KEY,
  DEFAULT_SUMMARIZE_KEY,
  DEFAULT_TALK_LIVE_KEY,
  DEFAULT_TALK_KEY,
  DEFAULT_TERMINAL_KEY,
  FOCUS_RANGE,
  HEADS_UP_RANGE,
  hexColor,
  IDLE_STYLES,
  MODEL_LABELS,
  modelName,
  PANEL_REPLY_RANGE,
  PANEL_WIDTH_RANGE,
  parseHotkey,
  SESSION_PERMISSIONS,
  SIZES,
  SKINS,
  SPEAK_MODES,
  SPEEDS,
  STARTUP_MODES,
  THEMES,
  TONES,
  VOICE_RATE_RANGE,
  type Config,
  type Profile,
  type ProfilePatch,
  type Result,
  type SettingsPatch,
} from './types'

export type GroupId =
  | 'name'
  | 'look'
  | 'animation'
  | 'size-position'
  | 'opacity'
  | 'sound'
  | 'notifications'
  | 'startup'
  | 'display'
  | 'shortcut'
  | 'computer'
  | 'assistant'
  | 'voice'
  | 'music'
  | 'personality'

export const GROUPS: { id: GroupId; label: string }[] = [
  { id: 'name', label: 'Bot name' },
  { id: 'look', label: 'Avatar, skin and accent' },
  { id: 'animation', label: 'Animation' },
  { id: 'size-position', label: 'Size and position' },
  { id: 'opacity', label: 'Opacity' },
  { id: 'sound', label: 'Voice and sound' },
  { id: 'notifications', label: 'Notifications' },
  { id: 'startup', label: 'Startup' },
  { id: 'display', label: 'Model label' },
  { id: 'shortcut', label: 'Shortcuts' },
  { id: 'computer', label: 'Computer control' },
  { id: 'assistant', label: 'Always-on assistant' },
  { id: 'voice', label: 'Gemini and helpers' },
  { id: 'music', label: 'Music' },
  { id: 'personality', label: 'Personality' },
]

/** The groups the Settings menu lists. Personality is reached through Change Bot. */
export const SETTINGS_GROUPS = GROUPS.filter(g => g.id !== 'personality')
/** The groups that belong to a single bot. */
export const PROFILE_GROUPS = GROUPS.filter(g =>
  ['name', 'look', 'animation', 'size-position', 'opacity', 'personality'].includes(g.id),
)

/** `patch` is the one change a global field makes, for the fields that travel to the companion as a named change (see `viaCompanion`). */
export type Applied = { config: Config; patch?: SettingsPatch } | { error: string }

export type Field = {
  id: string
  group: GroupId
  label: string
  scope: 'profile' | 'global'
  /** Another way to name it in /mini-bot set, as the setting is written in the configuration: "voice.quickChat". */
  path?: string
  /**
   * Set for the voice settings and the Talk live key: the companion keeps them as they stand when a whole copy of the settings
   * arrives (an older session's copy must not erase them), so a change to one is sent as its own named change (commitField).
   */
  viaCompanion?: true
  kind: 'choice' | 'bool' | 'number' | 'text' | 'position'
  /** Fixed choices; for numbers, the presets offered beside a typed value. */
  options?: readonly string[]
  range?: [number, number]
  show: (config: Config, profile: Profile) => string
  apply: (config: Config, profileId: string, raw: string) => Applied
}

const BOOL_WORDS: Record<string, boolean> = { on: true, off: false, true: true, false: false, yes: true, no: false, '1': true, '0': false }

const done = (result: Result): Applied => ('error' in result ? result : { config: result.config })

type Scope = { scope: 'profile'; patch: (value: never) => ProfilePatch } | { scope: 'global'; patch: (value: never) => SettingsPatch }

const send = (config: Config, profileId: string, how: Scope, value: unknown): Applied => {
  if (how.scope === 'profile') return done(patchProfile(config, profileId, (how.patch as (v: unknown) => ProfilePatch)(value)))
  const patch = (how.patch as (v: unknown) => SettingsPatch)(value)
  const result = patchSettings(config, patch)
  return 'error' in result ? result : { config: result.config, patch }
}

function choiceField<T extends string>(
  id: string,
  group: GroupId,
  label: string,
  options: readonly T[],
  read: (config: Config, profile: Profile) => T,
  how: { scope: 'profile'; patch: (value: T) => ProfilePatch } | { scope: 'global'; patch: (value: T) => SettingsPatch },
): Field {
  return {
    id,
    group,
    label,
    scope: how.scope,
    kind: 'choice',
    options,
    show: read,
    apply: (config, profileId, raw) => {
      const value = options.find(o => o === raw.trim().toLowerCase())
      return value ? send(config, profileId, how as Scope, value) : { error: `${label} is one of: ${options.join(', ')}.` }
    },
  }
}

function boolField(
  id: string,
  group: GroupId,
  label: string,
  read: (config: Config, profile: Profile) => boolean,
  how: { scope: 'profile'; patch: (value: boolean) => ProfilePatch } | { scope: 'global'; patch: (value: boolean) => SettingsPatch },
): Field {
  return {
    id,
    group,
    label,
    scope: how.scope,
    kind: 'bool',
    options: ['on', 'off'],
    show: (config, profile) => (read(config, profile) ? 'on' : 'off'),
    apply: (config, profileId, raw) => {
      const value = BOOL_WORDS[raw.trim().toLowerCase()]
      return value === undefined ? { error: `${label} is on or off.` } : send(config, profileId, how as Scope, value)
    },
  }
}

function numberField(
  id: string,
  group: GroupId,
  label: string,
  range: [number, number],
  presets: readonly string[],
  read: (config: Config, profile: Profile) => number,
  how: { scope: 'profile'; patch: (value: number) => ProfilePatch } | { scope: 'global'; patch: (value: number) => SettingsPatch },
  unit = '%',
): Field {
  return {
    id,
    group,
    label,
    scope: how.scope,
    kind: 'number',
    options: presets,
    range,
    show: (config, profile) => `${read(config, profile)}${unit}`,
    apply: (config, profileId, raw) => {
      const value = Number(raw.trim().replace(/%$/, ''))
      if (!Number.isInteger(value) || value < range[0] || value > range[1]) {
        return { error: `${label} is a whole number from ${range[0]} to ${range[1]}.` }
      }
      return send(config, profileId, how as Scope, value)
    },
  }
}

/** A colour: one of the named ones, or any colour written "#3fa7d6". */
function colorField(id: string, label: string, options: readonly string[], read: (profile: Profile) => string, patch: (value: string) => ProfilePatch): Field {
  return {
    id,
    group: 'look',
    label,
    scope: 'profile',
    kind: 'choice',
    options,
    show: (_config, profile) => read(profile),
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const value = options.find(o => o === word) ?? hexColor(word)
      return value ? done(patchProfile(config, profileId, patch(value))) : { error: `${label} is one of: ${options.join(', ')}, or a colour written like #3fa7d6.` }
    },
  }
}

/** A shortcut that works from any program: "off" turns it off, "reset" puts its first key back. */
function keyField(id: string, label: string, name: 'talk' | 'look' | 'summarize' | 'terminal' | 'talkLive', first: string): Field {
  return {
    id,
    ...(name === 'talkLive' ? { path: 'hotkey.talkLive', viaCompanion: true as const } : {}),
    group: 'shortcut',
    label,
    scope: 'global',
    kind: 'text',
    show: c => c.hotkey[name],
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const key = word === 'reset' || word === 'default' ? first : raw.trim()
      return send(config, profileId, { scope: 'global', patch: () => ({ hotkey: { [name]: key } }) }, key)
    },
  }
}

/**
 * A voice or music setting that only the owner's own click in the bot may switch on (it widens what leaves the PC, what the microphone
 * may hear, or what Mini may see and do on this PC): asking Claude Code's side to turn it on is refused with a plain sentence. Switching
 * it off goes through as any other.
 */
const ownerSwitchesOn = (path: 'voice.quickChat' | 'voice.headphones' | 'music.show' | 'music.control', what: string, field: Field): Field => {
  const [group, key] = path.split('.') as ['voice' | 'music', string]
  const page = group === 'voice' ? 'Voice' : 'Music'
  const on = (config: Config) => (config[group] as Record<string, unknown>)[key] === true
  return {
    ...field,
    apply: (config, profileId, raw) => {
      const applied = field.apply(config, profileId, raw)
      if ('error' in applied) return applied
      if (on(applied.config) && !on(config)) return { error: `Only you can switch ${what} on: open Customize > ${page} in the bot and use the switch there. Switching it off works from here.` }
      return applied
    },
  }
}

/** A voice field: it can also be named as it is written in the configuration, and its change goes to the companion as a named change. */
const at = (path: string, field: Field): Field => ({ ...field, path, viaCompanion: true })

export const FIELDS: Field[] = [
  {
    id: 'name',
    group: 'name',
    label: 'Bot name',
    scope: 'profile',
    kind: 'text',
    show: (_config, profile) => profile.name,
    apply: (config, profileId, raw) => done(patchProfile(config, profileId, { name: raw })),
  },
  {
    id: 'avatar',
    group: 'look',
    label: 'Avatar',
    scope: 'profile',
    kind: 'choice',
    options: AVATARS,
    show: (_config, profile) => (profile.avatar === CUSTOM_AVATAR ? 'custom (its own pixel art)' : profile.avatar),
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const avatar = [...AVATARS, CUSTOM_AVATAR].find(a => a === word)
      if (!avatar) return { error: `Avatar is one of: ${AVATARS.join(', ')}, or custom for a bot that has pixel art of its own (/mini-bot design makes one).` }
      return done(patchProfile(config, profileId, { avatar }))
    },
  },
  colorField('skin', 'Skin', SKINS, p => p.appearance.skin, skin => ({ appearance: { skin: skin as Profile['appearance']['skin'] } })),
  colorField('accent', 'Accent colour', ACCENTS, p => p.appearance.accent, accent => ({ appearance: { accent: accent as Profile['appearance']['accent'] } })),
  choiceField('theme', 'look', 'Panel theme', THEMES, (_c, p) => p.appearance.theme, { scope: 'profile', patch: theme => ({ appearance: { theme } }) }),
  choiceField('idle', 'animation', 'Animation intensity', IDLE_STYLES, (_c, p) => p.animation.idle, { scope: 'profile', patch: idle => ({ animation: { idle } }) }),
  choiceField('speed', 'animation', 'Animation speed', SPEEDS, (_c, p) => p.animation.speed, { scope: 'profile', patch: speed => ({ animation: { speed } }) }),
  boolField('reduced-motion', 'animation', 'Reduced motion', (_c, p) => p.animation.reducedMotion, { scope: 'profile', patch: reducedMotion => ({ animation: { reducedMotion } }) }),
  choiceField('size', 'size-position', 'Size', SIZES, (_c, p) => p.appearance.size, { scope: 'profile', patch: size => ({ appearance: { size } }) }),
  {
    id: 'position',
    group: 'size-position',
    label: 'Position',
    scope: 'profile',
    kind: 'position',
    options: ANCHORS,
    show: (_config, profile) => (profile.position.anchor === 'custom' ? `${profile.position.x}, ${profile.position.y}` : profile.position.anchor),
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const anchor = ANCHORS.find(a => a === word)
      if (anchor) return done(patchProfile(config, profileId, { position: { anchor } }))
      const match = /^(-?\d{1,5})\s*[, ]\s*(-?\d{1,5})$/.exec(word)
      if (match) return done(patchProfile(config, profileId, { position: { anchor: 'custom', x: Number(match[1]), y: Number(match[2]) } }))
      return { error: `Position is a corner (${ANCHORS.join(', ')}) or "x,y" in pixels.` }
    },
  },
  {
    id: 'panel-size',
    group: 'size-position',
    label: 'Chat panel size',
    scope: 'profile',
    kind: 'text',
    show: (_config, profile) => `${profile.panel.width} x ${profile.panel.replyHeight} (width x reply height)`,
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const fresh = defaultProfile().panel
      if (word === 'reset' || word === 'default') {
        return done(patchProfile(config, profileId, { panel: { width: fresh.width, replyHeight: fresh.replyHeight } }))
      }
      const match = /^(\d{1,4})\s*[x, ]\s*(\d{1,4})$/.exec(word)
      if (match) return done(patchProfile(config, profileId, { panel: { width: Number(match[1]), replyHeight: Number(match[2]) } }))
      return {
        error: `Chat panel size is "width x reply height" in pixels (width ${PANEL_WIDTH_RANGE.join('-')}, reply height ${PANEL_REPLY_RANGE.join('-')}), or "reset". You can also drag its edge.`,
      }
    },
  },
  boolField('grow-replies', 'size-position', 'Grow the panel for long replies', (_c, p) => p.panel.autoFit, { scope: 'profile', patch: autoFit => ({ panel: { autoFit } }) }),
  numberField('opacity', 'opacity', 'Opacity', [20, 100], ['100', '85', '70', '50'], (_c, p) => p.appearance.opacity, { scope: 'profile', patch: opacity => ({ appearance: { opacity } }) }),
  choiceField('speak-replies', 'sound', 'Say replies aloud', SPEAK_MODES, c => c.live.speak, { scope: 'global', patch: speak => ({ live: { speak } }) }),
  boolField('follow-up', 'sound', 'Keep listening for a moment after a reply', c => c.live.followUp, { scope: 'global', patch: followUp => ({ live: { followUp } }) }),
  boolField('review-voice', 'sound', 'Check what was heard before it is sent', c => c.live.review, { scope: 'global', patch: review => ({ live: { review } }) }),
  {
    id: 'voice-name',
    group: 'sound',
    label: 'Voice',
    scope: 'global',
    kind: 'text',
    show: c => c.live.voice || "(Windows' default)",
    apply: (config, profileId, raw) => {
      const word = raw.trim()
      const voice = ['reset', 'default', 'none'].includes(word.toLowerCase()) ? '' : word
      return send(config, profileId, { scope: 'global', patch: () => ({ live: { voice } }) }, voice)
    },
  },
  {
    id: 'voice-speed',
    group: 'sound',
    label: 'Speaking speed',
    scope: 'global',
    kind: 'text',
    show: c => String(c.live.rate),
    apply: (config, profileId, raw) => {
      const rate = Number(raw.trim())
      if (!Number.isInteger(rate) || rate < VOICE_RATE_RANGE[0] || rate > VOICE_RATE_RANGE[1]) return { error: `The speaking speed is a whole number from ${VOICE_RATE_RANGE[0]} to ${VOICE_RATE_RANGE[1]}; 0 is normal.` }
      return send(config, profileId, { scope: 'global', patch: () => ({ live: { rate } }) }, rate)
    },
  },
  boolField('sound-effects', 'sound', 'Chime when the bot hears its name', c => c.sound.effects, { scope: 'global', patch: effects => ({ sound: { effects } }) }),
  numberField('volume', 'sound', 'Volume', [0, 100], ['0', '25', '50', '75'], c => c.sound.volume, { scope: 'global', patch: volume => ({ sound: { volume } }) }),
  boolField('notifications', 'notifications', 'Notifications', c => c.notifications.enabled, { scope: 'global', patch: enabled => ({ notifications: { enabled } }) }),
  boolField('notify-turn-complete', 'notifications', 'Notify when a turn finishes', c => c.notifications.onTurnComplete, { scope: 'global', patch: onTurnComplete => ({ notifications: { onTurnComplete } }) }),
  boolField('notify-access-change', 'notifications', 'Notify when access changes', c => c.notifications.onAccessChange, { scope: 'global', patch: onAccessChange => ({ notifications: { onAccessChange } }) }),
  choiceField('startup', 'startup', 'Startup', STARTUP_MODES, c => c.startup.mode, { scope: 'global', patch: mode => ({ startup: { mode } }) }),
  boolField('stop-with-session', 'startup', 'Stop when Claude Code exits', c => c.startup.stopWithSession, { scope: 'global', patch: stopWithSession => ({ startup: { stopWithSession } }) }),
  choiceField('model-label', 'display', 'Model and effort label', MODEL_LABELS, c => c.display.modelLabel, { scope: 'global', patch: modelLabel => ({ display: { modelLabel } }) }),
  {
    id: 'hotkey',
    group: 'shortcut',
    label: 'Hide/show shortcut',
    scope: 'global',
    kind: 'text',
    show: c => (c.hotkey.toggle === 'off' ? 'off' : c.hotkey.toggle),
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const toggle = word === 'reset' || word === 'default' ? DEFAULT_HOTKEY : parseHotkey(raw)
      if (toggle === null) {
        return { error: `The shortcut is Ctrl, Alt or Win with a letter, a digit or F1-F12, for example ${DEFAULT_HOTKEY}. "off" turns it off, "reset" restores ${DEFAULT_HOTKEY}.` }
      }
      return send(config, profileId, { scope: 'global', patch: () => ({ hotkey: { toggle } }) }, toggle)
    },
  },
  keyField('talk-key', 'Talk key', 'talk', DEFAULT_TALK_KEY),
  keyField('look-key', 'Key that shows Claude the window in front', 'look', DEFAULT_LOOK_KEY),
  keyField('summarize-key', 'Key that summarizes the page in front', 'summarize', DEFAULT_SUMMARIZE_KEY),
  keyField('terminal-key', "Key that opens Claude Code's own window", 'terminal', DEFAULT_TERMINAL_KEY),
  keyField('talk-live-key', 'Key that starts and stops Talk live (Gemini)', 'talkLive', DEFAULT_TALK_LIVE_KEY),
  // Gemini and the helpers. The labels are the ones the checks in shared/config.mjs use in their sentences. The Gemini key, the calendar link
  // and the voiceprint are not here: they are never settings. Nor is voice ID: switching it off lets every voice ask for anything, so only
  // the owner's own click in the bot changes it (the runtime refuses it from anywhere else). Quick chat and headphones are here, but
  // switching either on is the owner's click in the bot too (ownerSwitchesOn; the runtime refuses it from anywhere else as well).
  at('voice.quickChat', ownerSwitchesOn('voice.quickChat', 'Quick chat', boolField('quick-chat', 'voice', 'Quick chat by Gemini', c => c.voice.quickChat, { scope: 'global', patch: quickChat => ({ voice: { quickChat } }) }))),
  at('voice.headphones', ownerSwitchesOn('voice.headphones', '"I use headphones"', boolField('headphones', 'voice', 'Headphones', c => c.voice.headphones, { scope: 'global', patch: headphones => ({ voice: { headphones } }) }))),
  at('voice.headsUpMinutes', numberField('heads-up-minutes', 'voice', 'Heads-up minutes', [...HEADS_UP_RANGE], ['0', '5', '10', '15'], c => c.voice.headsUpMinutes, { scope: 'global', patch: headsUpMinutes => ({ voice: { headsUpMinutes } }) }, ' minutes')),
  at('voice.headsUpSay', boolField('heads-up-say', 'voice', 'Say the heads-up aloud', c => c.voice.headsUpSay, { scope: 'global', patch: headsUpSay => ({ voice: { headsUpSay } }) })),
  at('voice.briefing.days', choiceField('briefing-days', 'voice', 'Briefing days', BRIEFING_DAYS, c => c.voice.briefing.days, { scope: 'global', patch: days => ({ voice: { briefing: { days } } }) })),
  {
    id: 'briefing-time',
    path: 'voice.briefing.time',
    viaCompanion: true,
    group: 'voice',
    label: 'Briefing time',
    scope: 'global',
    kind: 'text',
    show: c => c.voice.briefing.time,
    apply: (config, profileId, raw) => {
      // "8:00" is 08:00, and "reset" is 08:00 too.
      const word = raw.trim()
      const time = ['reset', 'default'].includes(word.toLowerCase()) ? '08:00' : /^\d:[0-5]\d$/.test(word) ? `0${word}` : word
      return send(config, profileId, { scope: 'global', patch: () => ({ voice: { briefing: { time } } }) }, time)
    },
  },
  at('voice.briefingSay', boolField('briefing-say', 'voice', 'Say the briefing aloud', c => c.voice.briefingSay, { scope: 'global', patch: briefingSay => ({ voice: { briefingSay } }) })),
  at('voice.focusMinutes', numberField('focus-minutes', 'voice', 'Focus minutes', [...FOCUS_RANGE], ['25', '50', '90'], c => c.voice.focusMinutes, { scope: 'global', patch: focusMinutes => ({ voice: { focusMinutes } }) }, ' minutes')),
  // Music. Show and Control are the owner's own click in the bot to switch on (the runtime refuses it from anywhere else as well, and
  // until the person has said yes to music). The Spotify client id is the person's own public id, letters and digits only; "none" clears it.
  at('music.show', ownerSwitchesOn('music.show', 'Show what is playing', boolField('music-show', 'music', 'Show what is playing', c => c.music.show, { scope: 'global', patch: show => ({ music: { show } }) }))),
  at('music.control', ownerSwitchesOn('music.control', 'Let Mini control the music', boolField('music-control', 'music', 'Let Mini control the music', c => c.music.control, { scope: 'global', patch: control => ({ music: { control } }) }))),
  at('music.cardHold', choiceField('card-hold', 'music', 'Show the track card', CARD_HOLDS, c => c.music.cardHold, { scope: 'global', patch: cardHold => ({ music: { cardHold } }) })),
  {
    id: 'spotify-client-id',
    path: 'music.spotifyClientId',
    viaCompanion: true,
    group: 'music',
    label: 'Spotify client id',
    scope: 'global',
    kind: 'text',
    show: c => c.music.spotifyClientId || '(none)',
    apply: (config, profileId, raw) => {
      const word = raw.trim()
      const spotifyClientId = ['reset', 'default', 'none'].includes(word.toLowerCase()) ? '' : word
      return send(config, profileId, { scope: 'global', patch: () => ({ music: { spotifyClientId } }) }, spotifyClientId)
    },
  },
  {
    id: 'assistant-model',
    group: 'assistant',
    label: "The model of Mini's own session",
    scope: 'global',
    kind: 'text',
    show: c => c.assistant.model || "(Claude Code's default)",
    apply: (config, profileId, raw) => {
      const word = raw.trim()
      const model = ['default', 'reset', 'none'].includes(word.toLowerCase()) ? '' : word
      if (model !== '' && modelName(model) === null) return { error: 'The model is a name Claude Code knows, such as sonnet, opus or haiku, or "default".' }
      return send(config, profileId, { scope: 'global', patch: () => ({ assistant: { model } }) }, model)
    },
  },
  choiceField('assistant-permissions', 'assistant', "The permission mode of Mini's own session", SESSION_PERMISSIONS, c => c.assistant.permissions, { scope: 'global', patch: permissions => ({ assistant: { permissions } }) }),
  choiceField('computer-level', 'computer', 'What Claude may do without asking', CONTROL_LEVELS, c => c.computer.level, { scope: 'global', patch: level => ({ computer: { level } }) }),
  {
    id: 'computer-stop-key',
    group: 'computer',
    label: 'Key that stops computer control',
    scope: 'global',
    kind: 'text',
    show: c => c.computer.stopKey,
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const stopKey = word === 'reset' || word === 'default' ? DEFAULT_STOP_KEY : raw.trim()
      return send(config, profileId, { scope: 'global', patch: () => ({ computer: { stopKey } }) }, stopKey)
    },
  },
  {
    id: 'computer-blocked-apps',
    group: 'computer',
    label: 'Apps Claude may never control',
    scope: 'global',
    kind: 'text',
    show: c => (c.computer.blockedApps.length ? c.computer.blockedApps.join(', ') : '(only the ones always blocked)'),
    apply: (config, profileId, raw) => {
      const word = raw.trim().toLowerCase()
      const names = word === '' || word === 'none' || word === 'reset' ? [] : raw.split(',').map(a => a.trim()).filter(Boolean)
      const bad = names.find(n => appName(n) === null)
      if (bad !== undefined) return { error: `"${bad}" is not a program name. Give names such as outlook, chrome, msedge, separated by commas, or "none".` }
      return send(config, profileId, { scope: 'global', patch: () => ({ computer: { blockedApps: names.map(n => appName(n)!) } }) }, names)
    },
  },
  {
    id: 'computer-limits',
    group: 'computer',
    label: 'Steps and minutes before Claude must ask to go on',
    scope: 'global',
    kind: 'text',
    show: c => `${c.computer.maxActions} steps, ${c.computer.maxMinutes} minutes`,
    apply: (config, profileId, raw) => {
      const match = /^(\d{1,4})\s*(?:steps?)?\s*[, ]\s*(\d{1,3})\s*(?:min(?:utes?)?)?$/i.exec(raw.trim())
      if (!match) {
        return { error: `Give steps and minutes, for example "150 20" (steps ${CONTROL_ACTIONS_RANGE.join('-')}, minutes ${CONTROL_MINUTES_RANGE.join('-')}).` }
      }
      return send(config, profileId, { scope: 'global', patch: () => ({ computer: { maxActions: Number(match[1]), maxMinutes: Number(match[2]) } }) }, raw)
    },
  },
  choiceField('tone', 'personality', 'Tone', TONES, (_c, p) => p.personality.tone, { scope: 'profile', patch: tone => ({ personality: { tone } }) }),
  {
    id: 'notes',
    group: 'personality',
    label: 'Personality notes (how the bot talks; sent to Claude with what you send from the bot)',
    scope: 'profile',
    kind: 'text',
    show: (_c, p) => (p.personality.notes === '' ? '(none)' : p.personality.notes),
    apply: (config, profileId, raw) => done(patchProfile(config, profileId, { personality: { notes: raw.trim().slice(0, 280) } })),
  },
]

export const findField = (id: string) => {
  const word = id.trim().toLowerCase()
  return FIELDS.find(f => f.id === word || f.path?.toLowerCase() === word)
}
export const fieldsIn = (group: GroupId) => FIELDS.filter(f => f.group === group)

/** The current value of a field, for the bot a profile id names (default: the active one). */
export const currentValue = (field: Field, config: Config, profileId = config.activeProfileId) =>
  field.show(config, config.profiles.find(p => p.id === profileId) ?? activeProfile(config))
