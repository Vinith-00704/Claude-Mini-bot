// What the person has chosen, and the rules for changing it.
//
// Plain JavaScript with no imports, so the same file runs in Claude Code's mod
// environment and in the companion runtime's Node. Both sides change profiles
// through these functions, so a rename made in the floating UI and one typed as
// `/mini-bot bot rename` follow the same rules.
//
// Every function takes a configuration and returns a new one, as
// `{ config, message }`, or `{ error }` saying why not. Nothing here has side
// effects.

// 'clawd' is Claude Code's own mascot, drawn as the pixel art it is in the terminal.
export const AVATARS = ['clawd', 'blob', 'robot', 'cat', 'ghost', 'bunny']
// A bot drawn from its own pixel art (the profile's `sprite`), made by describing it to Claude. It is a choice only for a bot that has one.
export const CUSTOM_AVATAR = 'custom'
// The pixel art of such a bot: a grid of cells this many across and down, a few colours, and a picture (or a few, played in turn) for each state.
// 'idle' is the only one a sprite must have; a state without its own picture shows the idle one, moved a little.
export const SPRITE_SIZE_RANGE = [8, 24]
export const SPRITE_STATES = ['idle', 'blink', 'listening', 'thinking', 'working', 'done', 'error']
export const MAX_SPRITE_COLORS = 16
export const MAX_SPRITE_FRAMES = 3
// 'claude' is Claude Code's clawd_body colour, rgb(215,119,87).
export const SKINS = ['claude', 'sunrise', 'ocean', 'forest', 'berry', 'slate']
export const SIZES = ['small', 'medium', 'large']
export const IDLE_STYLES = ['none', 'subtle', 'lively']
export const SPEEDS = ['slow', 'normal', 'fast']
export const TONES = ['neutral', 'cheerful', 'calm', 'playful']
export const ANCHORS = ['bottom-right', 'bottom-left', 'top-right', 'top-left']
export const STARTUP_MODES = ['manual', 'restore', 'always']
// The label of the model and effort the session runs on, in the panel: both, the model alone, or nothing.
export const MODEL_LABELS = ['full', 'model', 'off']
// The keyboard shortcut that hides and shows the bot from any program.
export const DEFAULT_HOTKEY = 'Ctrl+Alt+B'
// Computer control: how much Claude may do without asking. 'step' asks before every action, 'important'
// only before actions that send, delete, buy, submit and the like, 'free' never within the allowed apps.
export const CONTROL_LEVELS = ['step', 'important', 'free']
// The key that ends computer control at once, from any program.
export const DEFAULT_STOP_KEY = 'Ctrl+Alt+Esc'
export const MAX_BLOCKED_APPS = 30
export const CONTROL_ACTIONS_RANGE = [10, 1000]
export const CONTROL_MINUTES_RANGE = [1, 120]
// Live talking: the key that starts talking and the key that shows Claude the window in front, from any program.
export const DEFAULT_TALK_KEY = 'Ctrl+Alt+Space'
export const DEFAULT_LOOK_KEY = 'Ctrl+Alt+Q'
// The key that has Claude summarize the page in front, and the key that opens the real Claude Code window of Mini's own session.
export const DEFAULT_SUMMARIZE_KEY = 'Ctrl+Alt+P'
export const DEFAULT_TERMINAL_KEY = 'Ctrl+Alt+T'
// Talking live to Gemini has no key until the person gives it one.
export const DEFAULT_TALK_LIVE_KEY = 'off'
// Gemini, and the helpers (heads-up before a meeting, the morning briefing, focus mode). The secrets they need (the Gemini key, the calendar
// link, the voiceprint) are never settings: they live in the encrypted store beside the runtime's data.
export const BRIEFING_DAYS = ['off', 'daily', 'weekdays']
export const HEADS_UP_RANGE = [0, 60]
export const FOCUS_RANGE = [1, 240]
// When a reply is said aloud: when the person spoke the prompt, always, or never.
export const SPEAK_MODES = ['spoken', 'always', 'off']
// How long the music card stays up: when a song starts or changes (about 10 seconds), or all the time while something is playing.
export const CARD_HOLDS = ['change', 'always']
export const VOICE_RATE_RANGE = [-5, 5]
// The permission mode Mini's own Claude Code session runs in, by Claude Code's names. Skipping permission checks is deliberately not one of them.
export const SESSION_PERMISSIONS = ['auto', 'acceptEdits', 'manual']
// 'claude' is Claude Code's own accent, the colour of its spinner and prompt marks.
export const ACCENTS = ['claude', 'blue', 'green', 'pink', 'orange', 'purple']
export const THEMES = ['dark', 'light']

// The chat panel's size, in pixels at 100% scaling. `replyHeight` is the reply area only: the rest of
// the panel (header, prompt, buttons) keeps its size, so the reply is what grows when the person drags.
export const PANEL_WIDTH_RANGE = [320, 900]
export const PANEL_REPLY_RANGE = [80, 600]

export const MAX_PROFILES = 12
export const MAX_NAME = 40
export const MAX_NOTES = 280

// ---- what the crab wears, and what it does ----

// Add-ons are small pieces of pixel art worn on Clawd, one in each slot. The art of the built-in ones is in
// wardrobe.mjs; here are only their ids, so this file needs no imports (a test proves the two agree).
export const ADDON_SLOTS = ['head', 'eyes', 'neck', 'feet', 'hand']
export const BUILTIN_ADDON_IDS = {
  head: ['cap', 'beanie', 'wizard-hat', 'crown', 'headphones'],
  eyes: ['glasses', 'sunglasses'],
  neck: ['scarf', 'bow-tie'],
  feet: ['boots', 'sneakers'],
  hand: ['mug', 'flag'],
}
// A clip is a short animation played on the spot. A habit says when Mini does something: one trigger and a few steps.
// A move is what a person makes and keeps: a name, a clip of its own if it needs one, and one habit.
export const BUILTIN_CLIP_IDS = ['droop', 'fan', 'shake', 'cheer', 'shiver', 'yawn', 'look-around', 'hop', 'stretch']
export const IDLE_HABIT_IDS = ['walk-taskbar', 'sit-window', 'hang-title', 'peek-edge', 'nap', 'watch-cursor']
// What the PC itself reports. Each fires once when it becomes true; the readings never leave the bot.
export const PC_TRIGGERS = ['battery-low', 'charger-in', 'charger-out', 'cpu-busy', 'memory-high', 'hot', 'disk-low',
  'network-lost', 'network-back', 'welcome-back', 'late-night', 'window-gone']
// What Claude is doing: a habit for one of these replaces the standard pose, on the spot.
export const CLAUDE_TRIGGERS = ['thinking', 'working', 'done']
export const TRIGGERS = ['idle', ...CLAUDE_TRIGGERS, ...PC_TRIGGERS]
// One built-in reaction for each thing the PC reports.
export const REACTION_IDS = PC_TRIGGERS.map(t => `react-${t}`)
// The whole list of steps. Nothing else is a step, so a move can only move the bot, pose it and show a few words.
export const STEPS = ['play', 'walk', 'sit', 'hang', 'peek', 'nap', 'wave', 'look-at-cursor', 'say', 'wait', 'home']
export const PLACES = ['taskbar', 'window-top', 'screen-edge', 'cursor', 'home']
// How often an idle habit plays: rarely, sometimes or often.
export const OFTEN = ['rarely', 'sometimes', 'often']
// The named skins as colours, for the look the runtime reports. 'claude' is rgb(215,119,87).
export const SKIN_HEX = { claude: '#d77757', sunrise: '#f4a259', ocean: '#5aa9e6', forest: '#62b77f', berry: '#b76bc9', slate: '#8e9aaf' }
export const MAX_ADDON_COLORS = 8
export const ADDON_MAX_WIDTH = 28
export const ADDON_MAX_HEIGHT = 21
export const MAX_CUSTOM_ADDONS = 24
export const MAX_MOVES = 32
export const MAX_CLIP_STEPS = 40
export const MAX_CLIP_PICTURES = 12
export const MAX_HABIT_STEPS = 12
export const MAX_SAY = 60

// The parts of Clawd a clip poses, as Claude Code poses its mascot.
const CLIP_EYES = ['open', 'left', 'right', 'closed', 'wink']
const CLIP_ARMS = ['down', 'up', 'one-up']
const CLIP_FEET = ['both', 'left', 'right']
const BUILTIN_HABIT_IDS = [...IDLE_HABIT_IDS, ...REACTION_IDS]
const MAX_PLAY_OFF = 64

export const defaultProfile = (id = 'default', name = 'Mini') => ({
  id,
  name,
  avatar: 'clawd',
  appearance: { skin: 'claude', size: 'medium', opacity: 100, accent: 'claude', theme: 'dark' },
  animation: { idle: 'subtle', speed: 'normal', reducedMotion: false },
  position: { anchor: 'bottom-right' },
  panel: { width: 380, replyHeight: 150, autoFit: false },
  personality: { tone: 'neutral', notes: '' },
  // The bot's own add-ons (ids "my-..."), what it wears in each slot, the moves it was taught, and whether it plays
  // around when nothing is happening, how often, and which built-in moves are switched off.
  addons: [],
  wearing: {},
  moves: [],
  play: { on: true, often: 'sometimes', off: [] },
})

// 2: Claude Code's own look is the default. A stored version 1 is migrated (see normalizeConfig).
// 3: sound effects mean something now (the chime when the bot hears its name), and are on unless the person turns them off.
// 4: a bot can have pixel art of its own and colours of its own, and there are two more shortcuts. A copy written by
//    an earlier version cannot hold these (see keepWhatACopyCannotHold).
// 5: add-ons, moves and play in each bot, the PC status beside them.
// 6: Gemini and the helpers: the voice group and the Talk live key. A copy written by an earlier version cannot hold them
//    (see keepWhatACopyCannotHold).
// 7: Music: the music group. A copy written by an earlier version cannot hold it (see keepWhatACopyCannotHold).
// 8: Music card: music.cardHold. A copy written by an earlier version cannot hold it (the music group is kept whole, see keepWhatACopyCannotHold).
export const CONFIG_VERSION = 8

export const defaultConfig = () => ({
  version: CONFIG_VERSION,
  // Counts accepted changes. The runtime and the mod compare it to notice that
  // the other side changed something.
  revision: 0,
  activeProfileId: 'default',
  profiles: [defaultProfile()],
  visible: true,
  onboarded: false,
  sound: { voice: false, effects: true, volume: 70 },
  notifications: { enabled: true, onTurnComplete: false, onAccessChange: true },
  startup: { mode: 'restore', stopWithSession: false },
  display: { modelLabel: 'full' },
  hotkey: { toggle: DEFAULT_HOTKEY, talk: DEFAULT_TALK_KEY, look: DEFAULT_LOOK_KEY, summarize: DEFAULT_SUMMARIZE_KEY, terminal: DEFAULT_TERMINAL_KEY, talkLive: DEFAULT_TALK_LIVE_KEY },
  // Live talking: when replies are said aloud, whether it goes on listening for a moment after a reply without its
  // name, whether what was heard waits to be checked before it is sent, and the Windows voice and its speed.
  live: { speak: 'spoken', followUp: true, review: false, voice: '', rate: 0 },
  // Mini's own Claude Code session, which the companion keeps running in the background once the person asks for it.
  // `offered` says the person has been asked once; `model` is empty for Claude Code's default.
  assistant: { session: false, offered: false, model: '', permissions: 'auto' },
  // The limits of computer control. Each task still needs the person's own yes in the bot.
  computer: { level: 'step', stopKey: DEFAULT_STOP_KEY, blockedApps: [], maxActions: 150, maxMinutes: 20 },
  // The PC's status: the small strip of numbers beside the bot (off until asked for), and whether the bot reacts to
  // what the PC reports. The readings themselves are never stored, sent or logged.
  status: { strip: false, react: true },
  // Gemini and the helpers. Quick chat sends what is typed in the bot to Gemini first; it is off, and behaves as off until the
  // person has allowed Gemini (the `gemini` trust), whatever it says here. Headphones let the person talk over Mini. Voice ID is
  // whether only the owner's voice may hand work to Claude. Heads-up is how many minutes before a meeting (0 is never), the briefing
  // is when and on which days, and each can be said aloud. Focus is the length a focus session has unless told another.
  voice: { quickChat: false, headphones: false, voiceId: true, headsUpMinutes: 10, headsUpSay: false, briefing: { days: 'off', time: '08:00' }, briefingSay: false, focusMinutes: 25 },
  // Music. Show puts the song that is playing on this PC in the bot, and Control lets Mini pause, skip and play songs; both are off, and
  // behave as off until the person has allowed it (the `music` trust), whatever they say here. The Spotify client id is the person's own
  // (letters and digits only); it is a public id, not a secret. What is playing is never stored. `cardHold` is how long the card the bot
  // holds up stays: 'change' (about 10 seconds after a song starts or changes) or 'always' (while something is playing).
  music: { show: false, control: false, spotifyClientId: '', cardHold: 'change' },
  // Whether the companion was running when the person last started or stopped it.
  wasRunning: false,
})

const rec = value => (typeof value === 'object' && value !== null && !Array.isArray(value) ? value : {})
const pick = (value, allowed, fallback) => (allowed.includes(value) ? value : fallback)
const bool = (value, fallback) => (typeof value === 'boolean' ? value : fallback)
const num = (value, min, max, fallback) =>
  typeof value === 'number' && Number.isFinite(value) ? Math.min(max, Math.max(min, Math.round(value))) : fallback
const text = (value, max, fallback) => (typeof value === 'string' ? value.slice(0, max) : fallback)
const TIME_OF_DAY = /^([01]\d|2[0-3]):[0-5]\d$/
// The Spotify client id: the person's own, letters and digits only, 100 at most (empty is none).
const SPOTIFY_ID = /^[A-Za-z0-9]{0,100}$/

/** A colour written "#3fa7d6", in its one spelling, or null. */
export const hexColor = raw => {
  const match = /^#([0-9a-f]{6})$/i.exec(String(raw ?? '').trim())
  return match ? '#' + match[1].toLowerCase() : null
}
// A colour setting is one of the named ones or any colour written as hex.
const pickColor = (value, allowed, fallback) => (allowed.includes(value) ? value : hexColor(value) ?? fallback)

/**
 * The pixel art of a bot, checked: `{ sprite }` in its one form, or `{ error }` saying exactly what is wrong, so
 * whoever drew it can put it right.
 *
 *   width, height   cells across and down (SPRITE_SIZE_RANGE)
 *   palette         { a: '#d77757', b: '#121212', ... }: one letter or digit per colour, MAX_SPRITE_COLORS at most
 *   frames          { idle: [...], blink: [...], listening: [...], thinking: [...], working: [...], done: [...], error: [...] }
 *                   Each is one picture (`height` strings of `width` characters) or up to MAX_SPRITE_FRAMES of them, played in
 *                   turn. A character is a palette key, or "." (or a space) for nothing there. Only idle is required.
 */
export const checkSprite = raw => {
  const s = rec(raw)
  const [min, max] = SPRITE_SIZE_RANGE
  const { width, height } = s
  if (!Number.isInteger(width) || width < min || width > max) return { error: `sprite.width is a whole number from ${min} to ${max}.` }
  if (!Number.isInteger(height) || height < min || height > max) return { error: `sprite.height is a whole number from ${min} to ${max}.` }
  const palette = {}
  const entries = Object.entries(rec(s.palette))
  if (entries.length === 0) return { error: 'sprite.palette names at least one colour, such as { "a": "#d77757" }.' }
  if (entries.length > MAX_SPRITE_COLORS) return { error: `sprite.palette has ${MAX_SPRITE_COLORS} colours at most.` }
  for (const [key, value] of entries) {
    if (!/^[A-Za-z0-9]$/.test(key)) return { error: `A palette key is one letter or digit, not "${String(key).slice(0, 12)}".` }
    const colour = hexColor(value)
    if (!colour) return { error: `Palette colour "${key}" must be written like #3fa7d6.` }
    palette[key] = colour
  }
  const given = rec(s.frames)
  const unknown = Object.keys(given).find(k => !SPRITE_STATES.includes(k))
  if (unknown) return { error: `"${String(unknown).slice(0, 20)}" is not a state. The states are: ${SPRITE_STATES.join(', ')}.` }
  if (!('idle' in given)) return { error: 'sprite.frames needs "idle": the picture of the bot at rest.' }
  const frames = {}
  for (const state of SPRITE_STATES) {
    if (!(state in given)) continue
    const value = given[state]
    if (!Array.isArray(value) || value.length === 0) return { error: `frames.${state} is a picture: ${height} strings of ${width} characters.` }
    // One picture (its rows), or a few pictures.
    const pictures = typeof value[0] === 'string' ? [value] : value
    if (pictures.length > MAX_SPRITE_FRAMES) return { error: `frames.${state} has ${MAX_SPRITE_FRAMES} pictures at most.` }
    frames[state] = []
    for (const [n, picture] of pictures.entries()) {
      const where = pictures.length > 1 ? `frames.${state}[${n}]` : `frames.${state}`
      if (!Array.isArray(picture) || picture.length !== height) return { error: `${where} has ${Array.isArray(picture) ? picture.length : 0} rows; every picture has ${height} (the sprite's height).` }
      const rows = []
      for (const [y, row] of picture.entries()) {
        if (typeof row !== 'string' || row.length !== width) return { error: `${where} row ${y + 1} is ${typeof row === 'string' ? row.length : 0} characters; every row is ${width} (the sprite's width).` }
        const clean = row.replace(/ /g, '.')
        const bad = [...clean].find(ch => ch !== '.' && !(ch in palette))
        if (bad) return { error: `${where} row ${y + 1} uses "${bad}", which is not in the palette. Use a palette key, or "." for nothing.` }
        rows.push(clean)
      }
      frames[state].push(rows)
    }
  }
  const filled = frames.idle[0].join('').replace(/\./g, '').length
  if (filled < 12) return { error: 'The idle picture is almost empty. Draw the bot with palette keys; "." is nothing.' }
  return { sprite: { width, height, palette, frames } }
}

const isRec = value => typeof value === 'object' && value !== null && !Array.isArray(value)
const whole = (value, min, max) => Number.isInteger(value) && value >= min && value <= max
const extraKey = (value, allowed) => Object.keys(value).find(k => !allowed.includes(k))
const quoted = value => String(value).slice(0, 20)
const ID = /^[a-z0-9-]{1,40}$/
const ID_RULE = 'id is 1 to 40 lowercase letters, digits or "-".'
// What plain text never holds: control characters (line breaks and tabs among them), the line and paragraph separators,
// < and > (no markup), and the invisible characters that turn text round or hide in it.
const NOT_PLAIN = /[\u0000-\u001f\u007f-\u009f<>\u061c\u200b-\u200f\u2028-\u202e\u2060-\u2069\ufeff]/
/** Plain text on one line, 1 to `max` characters after trimming (runs of spaces made one), or null. Refused, never stripped. */
export const plainText = (raw, max) => {
  if (typeof raw !== 'string' || NOT_PLAIN.test(raw)) return null
  const value = raw.replace(/\s+/g, ' ').trim()
  return value !== '' && value.length <= max ? value : null
}
const NAME_RULE = `name is plain text of 1 to ${MAX_NAME} characters on one line, with no < or >.`

/** Where an add-on reaches past the canvas: Clawd's grid with 6 rows of headroom above and 2 cells either side (columns -2..25, rows -6..14). */
const overhang = (slot, [x, y], w, h) => {
  // head, eyes, neck from the grid's top-left; hand from the right arm's top-left, (21, 2) up and (21, 6) down;
  // feet from each leg's top-left, (4|7|15|18, 12).
  const [left, top, right, bottom] =
    slot === 'hand' ? [21 + x, 2 + y, 21 + x + w, 6 + y + h] : slot === 'feet' ? [4 + x, 12 + y, 18 + x + w, 12 + y + h] : [x, y, x + w, y + h]
  if (top < -6) return 'reaches above the 6 rows of headroom: move "at" down or make the art shorter.'
  if (bottom > 15) return 'reaches below Clawd\'s feet: move "at" up or make the art shorter.'
  if (left < -2) return 'reaches more than 2 cells past Clawd\'s left side: move "at" right or make the art narrower.'
  if (right > 26) return 'reaches more than 2 cells past Clawd\'s right side: move "at" left or make the art narrower.'
  return null
}

/**
 * An add-on, checked: `{ addon }` in its one form, or `{ error }` saying exactly what is wrong.
 *
 *   id        ^[a-z0-9-]{1,40}$ (a person's own start "my-")      name   1 to 40 characters
 *   slot      head, eyes, neck, feet or hand                       palette   1 to 8 colours, as a sprite's
 *   art       rows of palette keys ("." or a space for nothing), all as long as the first, 28 wide and 21 high at most
 *   at        [column, row] of its top-left cell on Clawd's grid (see overhang for what it is measured from)
 */
export const checkAddon = raw => {
  if (!isRec(raw)) return { error: 'An add-on is { id, name, slot, palette, art, at }.' }
  const extra = extraKey(raw, ['id', 'name', 'slot', 'palette', 'art', 'at'])
  if (extra !== undefined) return { error: `An add-on has "${quoted(extra)}", which is not part of an add-on.` }
  const { id, slot, art, at } = raw
  if (typeof id !== 'string' || !ID.test(id)) return { error: ID_RULE }
  const name = plainText(raw.name, MAX_NAME)
  if (name === null) return { error: NAME_RULE }
  if (!ADDON_SLOTS.includes(slot)) return { error: `slot is one of: ${ADDON_SLOTS.join(', ')}.` }
  const entries = Object.entries(rec(raw.palette))
  if (entries.length === 0) return { error: 'palette names at least one colour, such as { "a": "#2f6fdf" }.' }
  if (entries.length > MAX_ADDON_COLORS) return { error: `An add-on has ${MAX_ADDON_COLORS} colours at most.` }
  const palette = {}
  for (const [key, value] of entries) {
    if (!/^[A-Za-z0-9]$/.test(key)) return { error: `A palette key is one letter or digit, not "${quoted(key)}".` }
    const colour = hexColor(value)
    if (!colour) return { error: `Palette colour "${key}" must be written like #3fa7d6.` }
    palette[key] = colour
  }
  if (!Array.isArray(art) || art.length === 0) return { error: `art is a picture: 1 to ${ADDON_MAX_HEIGHT} rows of palette keys, all the same length.` }
  if (art.length > ADDON_MAX_HEIGHT) return { error: `art has ${art.length} rows; an add-on is ${ADDON_MAX_HEIGHT} high at most.` }
  const rows = []
  for (const [y, row] of art.entries()) {
    if (typeof row !== 'string' || row.length === 0) return { error: `art row ${y + 1} is not a row of palette keys.` }
    if (row.length > ADDON_MAX_WIDTH) return { error: `art row ${y + 1} is ${row.length} characters; an add-on is ${ADDON_MAX_WIDTH} wide at most.` }
    if (row.length !== art[0].length) return { error: `art row ${y + 1} is ${row.length} characters; every row is ${art[0].length} (the first row's length).` }
    const clean = row.replace(/ /g, '.')
    const bad = [...clean].find(ch => ch !== '.' && !(ch in palette))
    if (bad) return { error: `art row ${y + 1} uses "${bad}", which is not in the palette. Use a palette key, or "." for nothing.` }
    rows.push(clean)
  }
  if (rows.join('').replace(/\./g, '') === '') return { error: 'The art is empty. Draw the add-on with palette keys; "." is nothing.' }
  if (!Array.isArray(at) || at.length !== 2 || !at.every(n => Number.isInteger(n))) return { error: 'at is [column, row]: two whole numbers, where the top-left cell of the art goes.' }
  const off = overhang(slot, at, rows[0].length, rows.length)
  if (off) return { error: `The ${name.toLowerCase()} ${off}` }
  return { addon: { id, name, slot, palette, art: rows, at: [at[0], at[1]] } }
}

/** A clip of a bot with its own sprite: pictures in that sprite's grid and palette. */
const checkPictures = (raw, sprite) => {
  const extra = extraKey(raw, ['pictures'])
  if (extra === 'steps') return { error: 'This bot has its own sprite: its clip is "pictures" in its own grid, not "steps".' }
  if (extra !== undefined) return { error: `clip has "${quoted(extra)}", which is not part of a clip.` }
  const { pictures } = raw
  if (!Array.isArray(pictures) || pictures.length === 0) return { error: `clip.pictures is a list of 1 to ${MAX_CLIP_PICTURES} pictures.` }
  if (pictures.length > MAX_CLIP_PICTURES) return { error: `A clip has ${MAX_CLIP_PICTURES} pictures at most.` }
  const { width, height, palette } = sprite
  const out = []
  for (const [n, picture] of pictures.entries()) {
    const where = `clip.pictures[${n + 1}]`
    if (!isRec(picture)) return { error: `${where} is { "rows": [...], "ms": 200 }.` }
    const extra = extraKey(picture, ['rows', 'ms'])
    if (extra !== undefined) return { error: `${where} has "${quoted(extra)}", which is not part of a picture.` }
    const given = picture.rows
    if (!Array.isArray(given) || given.length !== height) return { error: `${where} has ${Array.isArray(given) ? given.length : 0} rows; every picture has ${height} (the sprite's height).` }
    const rows = []
    for (const [y, row] of given.entries()) {
      if (typeof row !== 'string' || row.length !== width) return { error: `${where} row ${y + 1} is ${typeof row === 'string' ? row.length : 0} characters; every row is ${width} (the sprite's width).` }
      const clean = row.replace(/ /g, '.')
      const bad = [...clean].find(ch => ch !== '.' && !(ch in palette))
      if (bad) return { error: `${where} row ${y + 1} uses "${bad}", which is not in the palette. Use a palette key, or "." for nothing.` }
      rows.push(clean)
    }
    if (!whole(picture.ms, 60, 2000)) return { error: `${where}.ms is a whole number from 60 to 2000.` }
    out.push({ rows, ms: picture.ms })
  }
  return { clip: { pictures: out } }
}

/**
 * A clip, checked: `{ clip }` in its one form, or `{ error }`. For Clawd (no sprite) it is poses made of Clawd's parts:
 *
 *   { "steps": [ { "eyes": "left", "arms": "down", "feet": "left", "lift": 0, "lean": -1, "ms": 150 }, ... ] }
 *   eyes open, left, right, closed, wink;  arms down, up, one-up;  feet both, left, right;  lift 0..3;  lean -2..2 (cells);
 *   ms 60..2000. Every key but ms may be left out (open, down, both, 0, 0). 40 steps at most.
 *
 * For a bot with its own sprite it is up to 12 pictures in that sprite's grid: { "pictures": [ { "rows": [...], "ms": 200 } ] }.
 */
export const checkClip = (raw, sprite) => {
  if (!isRec(raw)) return { error: sprite ? 'clip is { "pictures": [ { "rows": [...], "ms": 200 } ] }.' : 'clip is { "steps": [ { "eyes": "open", "arms": "down", "feet": "both", "lift": 0, "lean": 0, "ms": 150 } ] }.' }
  if (sprite) return checkPictures(raw, sprite)
  const extra = extraKey(raw, ['steps'])
  if (extra === 'pictures') return { error: 'This bot is Clawd: its clip is "steps", poses made of its parts, not "pictures".' }
  if (extra !== undefined) return { error: `clip has "${quoted(extra)}", which is not part of a clip.` }
  const { steps } = raw
  if (!Array.isArray(steps) || steps.length === 0) return { error: `clip.steps is a list of 1 to ${MAX_CLIP_STEPS} poses.` }
  if (steps.length > MAX_CLIP_STEPS) return { error: `A clip has ${MAX_CLIP_STEPS} steps at most.` }
  const out = []
  for (const [n, step] of steps.entries()) {
    const where = `clip.steps[${n + 1}]`
    if (!isRec(step)) return { error: `${where} is a pose, such as { "eyes": "left", "ms": 150 }.` }
    const extra = extraKey(step, ['eyes', 'arms', 'feet', 'lift', 'lean', 'ms'])
    if (extra !== undefined) return { error: `${where} has "${quoted(extra)}", which is not part of a step.` }
    const pose = { eyes: step.eyes ?? 'open', arms: step.arms ?? 'down', feet: step.feet ?? 'both', lift: step.lift ?? 0, lean: step.lean ?? 0, ms: step.ms }
    const bad = oneOf(`${where}.eyes`, pose.eyes, CLIP_EYES) ?? oneOf(`${where}.arms`, pose.arms, CLIP_ARMS) ?? oneOf(`${where}.feet`, pose.feet, CLIP_FEET)
    if (bad) return { error: bad }
    if (!whole(pose.lift, 0, 3)) return { error: `${where}.lift is a whole number from 0 to 3.` }
    if (!whole(pose.lean, -2, 2)) return { error: `${where}.lean is a whole number from -2 to 2.` }
    if (!whole(pose.ms, 60, 2000)) return { error: `${where}.ms is a whole number from 60 to 2000.` }
    out.push(pose)
  }
  return { clip: { steps: out } }
}

const SAY_RULE = `say is plain text of 1 to ${MAX_SAY} characters on one line.`

/** One step of a habit, checked. `n` counts from 1. */
const checkStep = (step, n, hasOwnClip) => {
  const where = `steps[${n}]`
  if (!isRec(step)) return { error: `${where} is a step, such as { "do": "wait", "ms": 1000 }.` }
  if (typeof step.do !== 'string') return { error: `${where} needs "do": one of ${STEPS.join(', ')}.` }
  if (!STEPS.includes(step.do)) return { error: `"${quoted(step.do)}" is not a step. The steps are: ${STEPS.join(', ')}.` }
  const allowed = step.do === 'play' ? ['do', 'clip', 'times'] : step.do === 'walk' ? ['do', 'to'] : step.do === 'say' ? ['do', 'text'] : step.do === 'home' ? ['do'] : ['do', 'ms']
  const extra = extraKey(step, allowed)
  if (extra !== undefined) return { error: `${where} has "${quoted(extra)}", which is not part of a step.` }
  switch (step.do) {
    case 'play': {
      if (step.clip === 'own' && !hasOwnClip) return { error: `This move has no clip of its own: add "clip", or play a built-in one (${BUILTIN_CLIP_IDS.join(', ')}).` }
      if (step.clip !== 'own' && !BUILTIN_CLIP_IDS.includes(step.clip)) return { error: `play.clip is "own" (the move's own clip) or a built-in one: ${BUILTIN_CLIP_IDS.join(', ')}.` }
      const times = step.times ?? 1
      if (!whole(times, 1, 10)) return { error: 'play.times is a whole number from 1 to 10.' }
      return { step: { do: 'play', clip: step.clip, times } }
    }
    case 'walk': {
      const bad = oneOf('walk.to', step.to, PLACES)
      return bad ? { error: bad } : { step: { do: 'walk', to: step.to } }
    }
    case 'say': {
      const said = plainText(step.text, MAX_SAY)
      return said === null ? { error: SAY_RULE } : { step: { do: 'say', text: said } }
    }
    case 'wait':
      return whole(step.ms, 100, 15000) ? { step: { do: 'wait', ms: step.ms } } : { error: 'wait.ms is a whole number from 100 to 15000.' }
    case 'home':
      return { step: { do: 'home' } }
    default: {
      // sit, hang, peek, nap, wave, look-at-cursor: a pose held for a time.
      const ms = step.ms ?? 3000
      return whole(ms, 500, 15000) ? { step: { do: step.do, ms } } : { error: `${step.do}.ms is a whole number from 500 to 15000.` }
    }
  }
}

/**
 * A habit, checked: `{ habit }` in its one form, or `{ error }`. One trigger (TRIGGERS) and 1 to 12 steps (STEPS):
 *
 *   { "trigger": "idle", "steps": [ { "do": "walk", "to": "taskbar" }, { "do": "play", "clip": "own", "times": 2 },
 *                                   { "do": "say", "text": "Smooth." }, { "do": "wait", "ms": 1500 }, { "do": "home" } ] }
 *
 * A habit for thinking, working or done has exactly one step, play. `hasOwnClip` says whether "own" names a clip.
 */
export const checkHabit = (raw, { hasOwnClip = false } = {}) => {
  if (!isRec(raw)) return { error: 'habit is { "trigger": "idle", "steps": [ ... ] }.' }
  const extra = extraKey(raw, ['trigger', 'steps'])
  if (extra !== undefined) return { error: `habit has "${quoted(extra)}", which is not part of a habit.` }
  const bad = oneOf('habit.trigger', raw.trigger, TRIGGERS)
  if (bad) return { error: bad }
  const { steps } = raw
  if (!Array.isArray(steps) || steps.length === 0) return { error: `habit.steps is a list of 1 to ${MAX_HABIT_STEPS} steps.` }
  if (steps.length > MAX_HABIT_STEPS) return { error: `A habit has ${MAX_HABIT_STEPS} steps at most.` }
  if (CLAUDE_TRIGGERS.includes(raw.trigger) && (steps.length !== 1 || rec(steps[0]).do !== 'play')) return { error: `A habit for ${raw.trigger} has exactly one step: play.` }
  const out = []
  for (const [i, step] of steps.entries()) {
    const checked = checkStep(step, i + 1, hasOwnClip)
    if ('error' in checked) return checked
    out.push(checked.step)
  }
  return { habit: { trigger: raw.trigger, steps: out } }
}

/**
 * A move, checked against the bot that keeps it: `{ move }` or `{ error }`. A move is a name, whether it is on, a clip of its
 * own if it plays one (Clawd's poses, or pictures in the bot's own grid when it is drawn from its own sprite), and a habit.
 */
export const checkMove = (raw, profile) => {
  if (!isRec(raw)) return { error: 'A move is { name, clip, habit }.' }
  const extra = extraKey(raw, ['id', 'name', 'on', 'clip', 'habit'])
  if (extra !== undefined) return { error: `A move has "${quoted(extra)}", which is not part of a move.` }
  if ('id' in raw && (typeof raw.id !== 'string' || !ID.test(raw.id))) return { error: ID_RULE }
  const name = plainText(raw.name, MAX_NAME)
  if (name === null) return { error: NAME_RULE }
  const on = raw.on ?? true
  if (typeof on !== 'boolean') return { error: 'on is true or false.' }
  let clip
  if (raw.clip !== undefined && raw.clip !== null) {
    const checked = checkClip(raw.clip, rec(profile).avatar === CUSTOM_AVATAR ? rec(profile).sprite : undefined)
    if ('error' in checked) return checked
    clip = checked.clip
  }
  if (raw.habit === undefined || raw.habit === null) return { error: 'A move needs "habit": when it plays, and its steps.' }
  const checked = checkHabit(raw.habit, { hasOwnClip: clip !== undefined })
  if ('error' in checked) return checked
  return { move: { ...('id' in raw ? { id: raw.id } : {}), name, on, ...(clip ? { clip } : {}), habit: checked.habit } }
}

/**
 * The look the runtime reports with its state, ready to draw: the character, its body colour as a hex, the bot's own sprite
 * if it is drawn from one, and the full art of what Clawd wears (at most one per slot, in slot order). Only Clawd wears add-ons.
 */
export const lookFor = (profile, builtinAddons) => {
  const skin = SKIN_HEX[profile.appearance?.skin] ?? hexColor(profile.appearance?.skin) ?? SKIN_HEX.claude
  if (profile.avatar === CUSTOM_AVATAR && profile.sprite) return { avatar: CUSTOM_AVATAR, skin, sprite: profile.sprite, worn: [] }
  if (profile.avatar !== 'clawd') return { avatar: profile.avatar, skin, worn: [] }
  const wearing = rec(profile.wearing)
  const all = [...(Array.isArray(builtinAddons) ? builtinAddons : []), ...(Array.isArray(profile.addons) ? profile.addons : [])]
  const worn = ADDON_SLOTS.map(slot => all.find(a => a.slot === slot && a.id === wearing[slot])).filter(a => a !== undefined)
  return { avatar: 'clawd', skin, worn }
}

const MODIFIER_NAMES = { ctrl: 'Ctrl', control: 'Ctrl', alt: 'Alt', option: 'Alt', shift: 'Shift', win: 'Win', windows: 'Win', super: 'Win', meta: 'Win' }
const MODIFIER_ORDER = ['Ctrl', 'Alt', 'Shift', 'Win']

/**
 * A shortcut as written ("ctrl + alt + m") in its one spelling ("Ctrl+Alt+M"), 'off' for none, or null when it
 * cannot be used. It needs a letter, a digit or F1-F12, and Ctrl, Alt or Win with it: Shift alone would
 * take over capital letters in every program.
 */
export const parseHotkey = raw => {
  const word = String(raw ?? '').trim().toLowerCase()
  if (word === 'off' || word === 'none' || word === 'disabled') return 'off'
  const parts = word.split('+').map(part => part.trim())
  const typed = parts.pop() ?? ''
  const key = typed === 'escape' ? 'esc' : typed
  if (!/^([a-z0-9]|f([1-9]|1[0-2])|esc|pause|space)$/.test(key)) return null
  const modifiers = new Set()
  for (const part of parts) {
    if (!(part in MODIFIER_NAMES)) return null
    modifiers.add(MODIFIER_NAMES[part])
  }
  if (!modifiers.has('Ctrl') && !modifiers.has('Alt') && !modifiers.has('Win')) return null
  const name = key === 'esc' || key === 'pause' || key === 'space' ? key[0].toUpperCase() + key.slice(1) : key.toUpperCase()
  return [...MODIFIER_ORDER.filter(m => modifiers.has(m)), name].join('+')
}

/** A program's name as the bot compares them: "EXCEL.EXE" and "excel" are the same app. Null when it is not a usable name. */
export const appName = raw => {
  const name = String(raw ?? '').trim().toLowerCase().replace(/\.exe$/, '')
  return /^[a-z0-9][a-z0-9 ._-]{0,39}$/.test(name) ? name : null
}

/** A model name as Claude Code takes it after --model ("sonnet", "claude-sonnet-5-5"), or null. It goes on a command line, so only these characters. */
export const modelName = raw => {
  const name = String(raw ?? '').trim()
  return /^[A-Za-z0-9][A-Za-z0-9._\-[\]]{0,59}$/.test(name) ? name : null
}

const normalizeComputer = (raw, base) => {
  const c = rec(raw)
  const stopKey = parseHotkey(c.stopKey)
  const apps = Array.isArray(c.blockedApps) ? c.blockedApps.map(appName).filter(a => a !== null) : []
  return {
    level: pick(c.level, CONTROL_LEVELS, base.level),
    // The stop key cannot be turned off: it is how the person ends control without reaching the mouse.
    stopKey: stopKey && stopKey !== 'off' ? stopKey : base.stopKey,
    blockedApps: [...new Set(apps)].slice(0, MAX_BLOCKED_APPS),
    maxActions: num(c.maxActions, ...CONTROL_ACTIONS_RANGE, base.maxActions),
    maxMinutes: num(c.maxMinutes, ...CONTROL_MINUTES_RANGE, base.maxMinutes),
  }
}

const normalizePosition = raw => {
  const p = rec(raw)
  return p.anchor === 'custom' && Number.isFinite(p.x) && Number.isFinite(p.y)
    ? { anchor: 'custom', x: Math.round(p.x), y: Math.round(p.y) }
    : { anchor: pick(p.anchor, ANCHORS, 'bottom-right') }
}

export const normalizeProfile = (raw, index = 0, legacyPosition) => {
  const base = defaultProfile()
  const p = rec(raw)
  const appearance = rec(p.appearance)
  const animation = rec(p.animation)
  const personality = rec(p.personality)
  const panel = rec(p.panel)
  const checked = p.sprite === undefined || p.sprite === null ? {} : checkSprite(p.sprite)
  const sprite = 'sprite' in checked ? checked.sprite : null
  return {
    id: text(p.id, 64, '') || `profile-${index + 1}`,
    name: text(p.name, MAX_NAME, '').replace(/\s+/g, ' ').trim() || base.name,
    // A bot keeps the pixel art it was given even while it wears another avatar, so the person can go back to it.
    avatar: p.avatar === CUSTOM_AVATAR && sprite ? CUSTOM_AVATAR : pick(p.avatar, AVATARS, base.avatar),
    ...(sprite ? { sprite } : {}),
    appearance: {
      skin: pickColor(appearance.skin, SKINS, base.appearance.skin),
      size: pick(appearance.size, SIZES, base.appearance.size),
      opacity: num(appearance.opacity, 20, 100, base.appearance.opacity),
      accent: pickColor(appearance.accent, ACCENTS, base.appearance.accent),
      theme: pick(appearance.theme, THEMES, base.appearance.theme),
    },
    animation: {
      idle: pick(animation.idle, IDLE_STYLES, base.animation.idle),
      speed: pick(animation.speed, SPEEDS, base.animation.speed),
      reducedMotion: bool(animation.reducedMotion, base.animation.reducedMotion),
    },
    // Earlier versions kept one position for every bot; it moves into each bot.
    position: normalizePosition(p.position ?? legacyPosition),
    panel: {
      width: num(panel.width, ...PANEL_WIDTH_RANGE, base.panel.width),
      replyHeight: num(panel.replyHeight, ...PANEL_REPLY_RANGE, base.panel.replyHeight),
      autoFit: bool(panel.autoFit, base.panel.autoFit),
    },
    personality: {
      tone: pick(personality.tone, TONES, base.personality.tone),
      notes: text(personality.notes, MAX_NOTES, ''),
    },
    ...normalizeWardrobe(p, sprite),
  }
}

/** Whether a bot can wear this add-on in this slot: a built-in one made for the slot, or one of its own. */
const canWear = (addons, slot, id) => (BUILTIN_ADDON_IDS[slot] ?? []).includes(id) || addons.some(a => a.id === id && a.slot === slot)

/** A bot's add-ons, what it wears, its moves and its play, as stored: whatever fails its checker is dropped, quietly, as bad pixel art is. */
const normalizeWardrobe = (p, sprite) => {
  const addons = []
  for (const raw of Array.isArray(p.addons) ? p.addons : []) {
    if (addons.length === MAX_CUSTOM_ADDONS) break
    const checked = checkAddon(raw)
    if ('addon' in checked && checked.addon.id.startsWith('my-') && !addons.some(a => a.id === checked.addon.id)) addons.push(checked.addon)
  }
  const given = rec(p.wearing)
  const wearing = {}
  for (const slot of ADDON_SLOTS) if (typeof given[slot] === 'string' && canWear(addons, slot, given[slot])) wearing[slot] = given[slot]
  const moves = []
  for (const raw of Array.isArray(p.moves) ? p.moves : []) {
    if (moves.length === MAX_MOVES) break
    // A move is checked against the grid its clip was made for, so one taught to the bot's own sprite is kept while the
    // bot wears another character (it keeps its sprite then too).
    const pictures = rec(rec(raw).clip).pictures !== undefined
    const checked = checkMove(raw, pictures && sprite ? { avatar: CUSTOM_AVATAR, sprite } : { avatar: 'clawd' })
    const id = 'move' in checked ? checked.move.id : undefined
    if (id !== undefined && !BUILTIN_HABIT_IDS.includes(id) && !moves.some(m => m.id === id)) moves.push(checked.move)
  }
  const play = rec(p.play)
  const off = Array.isArray(play.off) ? [...new Set(play.off.filter(id => BUILTIN_HABIT_IDS.includes(id)))].slice(0, MAX_PLAY_OFF) : []
  return { addons, wearing, moves, play: { on: bool(play.on, true), often: pick(play.often, OFTEN, 'sometimes'), off } }
}

/**
 * Before version 2 the factory bot was a round orange blob with a blue accent.
 * A bot still wearing exactly that look has never been customized, so it takes
 * the new default (Claude Code's mascot). Anything the person changed is kept.
 */
const upgradeFactoryLook = (raw, version) => {
  const p = rec(raw)
  // From version 2 on, that look was chosen by the person.
  if (Number(version) >= 2) return raw
  const a = rec(p.appearance)
  const isFactory = p.avatar === 'blob' && a.skin === 'sunrise' && (a.accent === 'blue' || a.accent === undefined)
  return isFactory ? { ...p, avatar: 'clawd', appearance: { ...a, skin: 'claude', accent: 'claude' } } : raw
}

/** Reads whatever was stored, or sent, as a complete and valid configuration. */
export const normalizeConfig = raw => {
  const base = defaultConfig()
  const c = rec(raw)
  const seen = new Set()
  const profiles = (Array.isArray(c.profiles) ? c.profiles : [])
    .slice(0, MAX_PROFILES)
    .map((p, i) => upgradeFactoryLook(p, c.version))
    .map((p, i) => normalizeProfile(p, i, c.position))
    .filter(p => !seen.has(p.id) && seen.add(p.id))
  if (profiles.length === 0) profiles.push(base.profiles[0])
  const sound = rec(c.sound)
  const notifications = rec(c.notifications)
  const startup = rec(c.startup)
  const display = rec(c.display)
  const hotkey = rec(c.hotkey)
  const live = rec(c.live)
  const assistant = rec(c.assistant)
  const status = rec(c.status)
  const voice = rec(c.voice)
  const briefing = rec(voice.briefing)
  const music = rec(c.music)
  return {
    version: CONFIG_VERSION,
    revision: num(c.revision, 0, Number.MAX_SAFE_INTEGER, 0),
    activeProfileId: profiles.some(p => p.id === c.activeProfileId) ? c.activeProfileId : profiles[0].id,
    profiles,
    visible: bool(c.visible, base.visible),
    onboarded: bool(c.onboarded, base.onboarded),
    sound: {
      voice: bool(sound.voice, base.sound.voice),
      // Before version 3 this setting did nothing, so a stored "off" was never a choice.
      effects: (c.version ?? 0) < 3 ? base.sound.effects : bool(sound.effects, base.sound.effects),
      volume: num(sound.volume, 0, 100, base.sound.volume),
    },
    notifications: {
      enabled: bool(notifications.enabled, base.notifications.enabled),
      onTurnComplete: bool(notifications.onTurnComplete, base.notifications.onTurnComplete),
      onAccessChange: bool(notifications.onAccessChange, base.notifications.onAccessChange),
    },
    startup: {
      mode: pick(startup.mode, STARTUP_MODES, base.startup.mode),
      stopWithSession: bool(startup.stopWithSession, base.startup.stopWithSession),
    },
    display: { modelLabel: pick(display.modelLabel, MODEL_LABELS, base.display.modelLabel) },
    hotkey: {
      toggle: parseHotkey(hotkey.toggle) ?? base.hotkey.toggle,
      talk: parseHotkey(hotkey.talk) ?? base.hotkey.talk,
      look: parseHotkey(hotkey.look) ?? base.hotkey.look,
      summarize: parseHotkey(hotkey.summarize) ?? base.hotkey.summarize,
      terminal: parseHotkey(hotkey.terminal) ?? base.hotkey.terminal,
      talkLive: parseHotkey(hotkey.talkLive) ?? base.hotkey.talkLive,
    },
    live: {
      speak: pick(live.speak, SPEAK_MODES, base.live.speak),
      followUp: bool(live.followUp, base.live.followUp),
      review: bool(live.review, base.live.review),
      voice: text(live.voice, 60, base.live.voice),
      rate: num(live.rate, ...VOICE_RATE_RANGE, base.live.rate),
    },
    assistant: {
      session: bool(assistant.session, base.assistant.session),
      offered: bool(assistant.offered, base.assistant.offered),
      model: modelName(assistant.model) ?? base.assistant.model,
      permissions: pick(assistant.permissions, SESSION_PERMISSIONS, base.assistant.permissions),
    },
    computer: normalizeComputer(c.computer, base.computer),
    status: { strip: bool(status.strip, base.status.strip), react: bool(status.react, base.status.react) },
    voice: {
      quickChat: bool(voice.quickChat, base.voice.quickChat),
      headphones: bool(voice.headphones, base.voice.headphones),
      voiceId: bool(voice.voiceId, base.voice.voiceId),
      headsUpMinutes: num(voice.headsUpMinutes, ...HEADS_UP_RANGE, base.voice.headsUpMinutes),
      headsUpSay: bool(voice.headsUpSay, base.voice.headsUpSay),
      briefing: {
        days: pick(briefing.days, BRIEFING_DAYS, base.voice.briefing.days),
        time: typeof briefing.time === 'string' && TIME_OF_DAY.test(briefing.time) ? briefing.time : base.voice.briefing.time,
      },
      briefingSay: bool(voice.briefingSay, base.voice.briefingSay),
      focusMinutes: num(voice.focusMinutes, ...FOCUS_RANGE, base.voice.focusMinutes),
    },
    music: {
      show: bool(music.show, base.music.show),
      control: bool(music.control, base.music.control),
      spotifyClientId: typeof music.spotifyClientId === 'string' && SPOTIFY_ID.test(music.spotifyClientId) ? music.spotifyClientId : base.music.spotifyClientId,
      cardHold: pick(music.cardHold, CARD_HOLDS, base.music.cardHold),
    },
    wasRunning: bool(c.wasRunning, base.wasRunning),
  }
}

/**
 * A whole copy of the settings, as Claude Code's side sends it, with what that copy cannot hold kept from the settings
 * as they stand. A Claude Code session that was opened before an update still runs the older code, shares the stored
 * settings with newer sessions, and writes them back without a bot's own art, its own colours, the newer shortcuts, a
 * bot's add-ons, clothes, moves and play, the PC status, the voice settings, or the music settings.
 * Its silence about those is not a wish to remove them.
 *
 * Pixel art is only ever removed with its bot (or by a change asked for in the bot itself), so a copy that lacks the art
 * of a bot that has some is taken for such a copy, whatever version it says it is.
 *
 * Nothing on Claude Code's side changes a bot's add-ons, clothes, moves or play, or the PC status: only the bot does
 * (and a design's Use it, there). So for every bot these settings already have, those, the PC status, the voice settings, the
 * music settings and the Talk live key are kept as they stand whatever version the copy says it is (Claude Code's side changes the voice
 * settings and the Talk live key through the apply route's own settings change, never through a whole copy): an older
 * session's copy can reach here through the shared store
 * marked as the current version. The one exception is settings that have never taken a change (revision 0: the
 * runtime started without its file), which hold nothing of the person's yet and are filled from the copy.
 */
export const keepWhatACopyCannotHold = (incoming, current) => {
  const c = rec(incoming)
  const isOld = !(Number(c.version) >= CONFIG_VERSION)
  const keepOwn = isOld || current.revision > 0
  const base = defaultProfile()
  const profiles = (Array.isArray(c.profiles) ? c.profiles : []).map(raw => {
    const p = rec(raw)
    const mine = current.profiles.find(q => q.id === p.id)
    if (!mine) return raw
    const own = keepOwn ? { addons: mine.addons, wearing: mine.wearing, moves: mine.moves, play: mine.play } : {}
    const isLossy = isOld || (mine.sprite !== undefined && (p.sprite === undefined || p.sprite === null))
    if (!isLossy) return keepOwn ? { ...p, ...own } : raw
    const a = rec(p.appearance)
    const kept = (now, was, fallback) => (hexColor(was) && now === fallback ? was : now)
    return {
      ...p,
      ...(mine.sprite ? { sprite: mine.sprite } : {}),
      // The older code reads "custom" as the default character, so that is what it sends back.
      avatar: mine.avatar === CUSTOM_AVATAR && p.avatar === base.avatar ? CUSTOM_AVATAR : p.avatar,
      appearance: { ...a, skin: kept(a.skin, mine.appearance.skin, base.appearance.skin), accent: kept(a.accent, mine.appearance.accent, base.appearance.accent) },
      ...own,
    }
  })
  const keys = rec(c.hotkey)
  return {
    ...c,
    profiles,
    hotkey: {
      ...keys,
      talkLive: keepOwn || keys.talkLive === undefined ? current.hotkey.talkLive : keys.talkLive,
      ...(isOld ? { summarize: keys.summarize ?? current.hotkey.summarize, terminal: keys.terminal ?? current.hotkey.terminal } : {}),
    },
    // Nor the PC status; a copy that has none at all says nothing about it either.
    ...(keepOwn || !isRec(c.status) ? { status: current.status } : {}),
    // Nor the voice settings, on the same terms as the PC status.
    ...(keepOwn || !isRec(c.voice) ? { voice: current.voice } : {}),
    // Nor the music settings, on the same terms.
    ...(keepOwn || !isRec(c.music) ? { music: current.music } : {}),
  }
}

/** A short mark of what the settings say (not their revision), for telling whether two copies are the same without sending either. */
export const configKey = config => {
  const text = JSON.stringify({ ...config, revision: 0, wasRunning: false })
  let hash = 5381
  for (let i = 0; i < text.length; i++) hash = ((hash << 5) + hash + text.charCodeAt(i)) | 0
  return `${text.length}:${hash >>> 0}`
}

/** The same choices ignoring the revision counter, for noticing a real change. */
export const sameChoices = (a, b) => JSON.stringify({ ...a, revision: 0 }) === JSON.stringify({ ...b, revision: 0 })

export const activeProfile = config => config.profiles.find(p => p.id === config.activeProfileId) ?? config.profiles[0]

export const findProfile = (config, query) => {
  const q = String(query ?? '').trim()
  return config.profiles.find(p => p.id === q) ?? config.profiles.find(p => p.name.toLowerCase() === q.toLowerCase())
}

/** A usable name, or the reason it is not. Names are unique ignoring case. */
export const checkName = (config, name, exceptId) => {
  const clean = String(name ?? '').replace(/\s+/g, ' ').trim()
  if (clean === '') return { error: 'A bot needs a name.' }
  if (clean.length > MAX_NAME) return { error: `Names are ${MAX_NAME} characters at most.` }
  const clash = config.profiles.find(p => p.id !== exceptId && p.name.toLowerCase() === clean.toLowerCase())
  if (clash) return { error: `There is already a bot called "${clash.name}".` }
  return { name: clean }
}

const slug = (name, fallback = 'bot') =>
  name
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '')
    .slice(0, 24) || fallback

/** `base`, or `base-2`, `base-3` … whichever is not taken yet. */
const freshAmong = (base, taken) => {
  let id = base
  for (let n = 2; taken.includes(id); n++) id = `${base}-${n}`
  return id
}

const freshId = (config, name) => {
  let id = slug(name)
  for (let n = 2; config.profiles.some(p => p.id === id); n++) id = `${slug(name)}-${n}`
  return id
}

export const selectProfile = (config, id) => {
  const profile = config.profiles.find(p => p.id === id)
  if (!profile) return { error: 'No such bot.' }
  return { config: { ...config, activeProfileId: id }, message: `Switched to ${profile.name}.` }
}

/** A new profile, from the defaults or as a copy of an existing one. It becomes the active bot. */
export const createProfile = (config, name, copyOf) => {
  if (config.profiles.length >= MAX_PROFILES) return { error: `At most ${MAX_PROFILES} bots.` }
  const checked = checkName(config, name)
  if ('error' in checked) return checked
  const source = copyOf ? config.profiles.find(p => p.id === copyOf) : undefined
  const profile = { ...JSON.parse(JSON.stringify(source ?? defaultProfile())), id: freshId(config, checked.name), name: checked.name }
  return {
    config: { ...config, profiles: [...config.profiles, profile], activeProfileId: profile.id },
    message: `Created ${profile.name} and switched to it.`,
  }
}

export const renameProfile = (config, id, name) => {
  const profile = config.profiles.find(p => p.id === id)
  if (!profile) return { error: 'No such bot.' }
  const checked = checkName(config, name, id)
  if ('error' in checked) return checked
  return {
    config: { ...config, profiles: config.profiles.map(p => (p.id === id ? { ...p, name: checked.name } : p)) },
    message: `Renamed ${profile.name} to ${checked.name}.`,
  }
}

/** Removes a profile. The caller asks for confirmation first. The last one stays. */
export const deleteProfile = (config, id) => {
  const profile = config.profiles.find(p => p.id === id)
  if (!profile) return { error: 'No such bot.' }
  if (config.profiles.length === 1) return { error: 'That is your only bot, so it cannot be deleted.' }
  const profiles = config.profiles.filter(p => p.id !== id)
  return {
    config: { ...config, profiles, activeProfileId: config.activeProfileId === id ? profiles[0].id : config.activeProfileId },
    message: `Deleted ${profile.name}.`,
  }
}

const oneOf = (label, value, allowed) => (allowed.includes(value) ? null : `${label} is one of: ${allowed.join(', ')}.`)

/**
 * A bot as it was designed from the person's description, checked: `{ profile, isNew }`, the bot it would be (for the
 * preview they are shown before anything changes), or `{ error }`. Nothing is changed here; adoptBot does that.
 *
 *   name       what it is called (a new bot needs one)
 *   replace    the name of an existing bot to redesign; without it the design is a new bot
 *   sprite     its own pixel art (checkSprite), or avatar: one of the built-in characters
 *   skin, accent   a named colour or "#rrggbb";  theme, size, idle, tone, notes   as in a profile
 */
export const designBot = (config, spec) => {
  const s = rec(spec)
  const replace = typeof s.replace === 'string' ? s.replace.trim() : ''
  const target = replace === '' ? undefined : findProfile(config, replace)
  if (replace !== '' && !target) return { error: `There is no bot called "${replace.slice(0, MAX_NAME)}" to change. The bots are: ${config.profiles.map(p => p.name).join(', ')}.` }
  if (!target && config.profiles.length >= MAX_PROFILES) return { error: `There are already ${MAX_PROFILES} bots. Redesign one of them (replace), or the person can delete one first.` }
  const named = checkName(config, s.name ?? target?.name, target?.id)
  if ('error' in named) return named
  const patch = {}
  if (s.sprite !== undefined && s.sprite !== null) {
    const checked = checkSprite(s.sprite)
    if ('error' in checked) return checked
    patch.sprite = checked.sprite
    patch.avatar = CUSTOM_AVATAR
  } else if (s.avatar !== undefined && s.avatar !== null) {
    patch.avatar = typeof s.avatar === 'string' ? s.avatar.trim().toLowerCase() : s.avatar
    if (patch.avatar === CUSTOM_AVATAR && !target?.sprite) return { error: 'avatar "custom" needs sprite: the bot\'s own pixel art.' }
  } else if (!target) return { error: `Give the bot a look: sprite (its own pixel art), or avatar (one of ${AVATARS.join(', ')}).` }
  const word = value => (typeof value === 'string' ? value.trim().toLowerCase() : value)
  const appearance = {}
  for (const key of ['skin', 'accent', 'theme', 'size']) if (s[key] !== undefined && s[key] !== null) appearance[key] = word(s[key])
  if (Object.keys(appearance).length > 0) patch.appearance = appearance
  if (s.idle !== undefined && s.idle !== null) patch.animation = { idle: word(s.idle) }
  const personality = {}
  if (s.tone !== undefined && s.tone !== null) personality.tone = word(s.tone)
  if (s.notes !== undefined && s.notes !== null) personality.notes = typeof s.notes === 'string' ? s.notes.replace(/\s+/g, ' ').trim() : s.notes
  if (Object.keys(personality).length > 0) patch.personality = personality
  const bad = checkPatch(patch)
  if (bad) return { error: bad }
  // A new bot stands where the one on the screen stands, at its size, with the same panel.
  const active = activeProfile(config)
  const base = target ?? {
    ...defaultProfile(freshId(config, named.name), named.name),
    appearance: { ...defaultProfile().appearance, size: active.appearance.size, opacity: active.appearance.opacity },
    animation: { ...active.animation },
    position: active.position,
    panel: { ...active.panel },
  }
  const profile = normalizeProfile({
    ...base,
    name: named.name,
    avatar: patch.avatar ?? base.avatar,
    sprite: patch.sprite ?? base.sprite,
    appearance: { ...base.appearance, ...appearance },
    animation: { ...base.animation, ...rec(patch.animation) },
    personality: { ...base.personality, ...personality },
  })
  return { profile, isNew: !target }
}

/** Makes a designed bot real: it is added, or takes the place of the one it redesigns, and becomes the bot on the screen. */
export const adoptBot = (config, profile) => {
  const made = normalizeProfile(profile)
  const existing = config.profiles.find(p => p.id === made.id)
  if (!existing && config.profiles.length >= MAX_PROFILES) return { error: `At most ${MAX_PROFILES} bots.` }
  const named = checkName(config, made.name, existing?.id)
  if ('error' in named) return named
  const profiles = existing ? config.profiles.map(p => (p.id === made.id ? made : p)) : [...config.profiles, made]
  return { config: { ...config, profiles, activeProfileId: made.id }, message: existing ? `${made.name} has its new look.` : `Created ${made.name} and switched to it.` }
}

// ---- moves and add-ons designed from the person's words ----

const MOVES_FULL = `A bot keeps ${MAX_MOVES} moves at most. The person can delete one in Customize > Moves.`
const ADDONS_FULL = `A bot keeps ${MAX_CUSTOM_ADDONS} add-ons of its own at most. The person can delete one in Customize > Dress up.`
const FOR_THE_CRAB = 'Add-ons are for the crab. This bot has its own look: describe the hat in its design instead (design_bot).'

/** The bot a design is for: the one named, or the bot on the screen. */
const botFor = (config, name) => {
  const query = typeof name === 'string' ? name.trim() : ''
  if (query === '') return { profile: activeProfile(config) }
  const profile = findProfile(config, query)
  return profile ? { profile } : { error: `There is no bot called "${query.slice(0, MAX_NAME)}". The bots are: ${config.profiles.map(p => p.name).join(', ')}.` }
}

/** One of a bot's own moves or add-ons, by its name (any case) or its id. */
const ownNamed = (list, query) => list.find(item => item.id === query || item.name.toLowerCase() === query.toLowerCase())
const ownList = (list, what) => (list.length ? `Its own ${what} are: ${list.map(item => item.name).join(', ')}.` : 'It has none yet.')

/** A profile changed by `change`, read back through the same rules as stored settings. */
const withProfile = (config, id, change) => ({ ...config, profiles: config.profiles.map(p => (p.id === id ? normalizeProfile(change(p)) : p)) })

/**
 * A move as it was designed from the person's words, checked: `{ move, profileId, isNew }`, or `{ error }`. Nothing is
 * changed here; adoptMove does that, after the person has seen it played.
 *
 *   bot       the name of the bot it is for (default: the one on the screen)
 *   name      what it is called;  replace   the name of one of that bot's own moves, to change it
 *   clip      its own clip, if it plays one (checkClip);  habit   when it plays, and its steps (checkHabit)
 */
export const designMove = (config, spec) => {
  const s = rec(spec)
  const found = botFor(config, s.bot)
  if ('error' in found) return found
  const { profile } = found
  const replace = typeof s.replace === 'string' ? s.replace.trim() : ''
  const target = replace === '' ? undefined : ownNamed(profile.moves, replace)
  if (replace !== '' && !target) return { error: `${profile.name} has no move of its own called "${replace.slice(0, MAX_NAME)}". ${ownList(profile.moves, 'moves')}` }
  if (!target && profile.moves.length >= MAX_MOVES) return { error: MOVES_FULL }
  const name = s.name ?? target?.name
  const id = target?.id ?? freshAmong(slug(typeof name === 'string' ? name : '', 'move'), [...profile.moves.map(m => m.id), ...BUILTIN_HABIT_IDS])
  const checked = checkMove({ id, name, on: target?.on ?? true, ...(s.clip !== undefined && s.clip !== null ? { clip: s.clip } : {}), habit: s.habit }, profile)
  if ('error' in checked) return checked
  return { move: checked.move, profileId: profile.id, isNew: !target }
}

/** Keeps a designed move with its bot: it is added, or takes the place of the one with its id. */
export const adoptMove = (config, profileId, move) => {
  const profile = config.profiles.find(p => p.id === profileId)
  if (!profile) return { error: 'No such bot.' }
  const checked = checkMove(move, profile)
  if ('error' in checked) return checked
  const made = checked.move
  if (made.id === undefined) return { error: ID_RULE }
  if (BUILTIN_HABIT_IDS.includes(made.id)) return { error: `"${made.id}" is a built-in move. Give this one an id of its own.` }
  const existing = profile.moves.some(m => m.id === made.id)
  if (!existing && profile.moves.length >= MAX_MOVES) return { error: MOVES_FULL }
  const moves = existing ? profile.moves.map(m => (m.id === made.id ? made : m)) : [...profile.moves, made]
  return {
    config: withProfile(config, profile.id, p => ({ ...p, moves })),
    message: existing ? `${profile.name}'s move ${made.name} is changed.` : `${profile.name} learned a new move: ${made.name}.`,
  }
}

/**
 * An add-on as it was designed from the person's words, checked: `{ addon, profileId, isNew }`, or `{ error }`. Its id is
 * "my-" and its name. Only Clawd wears add-ons.
 *
 *   bot, name, replace   as for a move;  slot, palette, art, at   as checkAddon takes them
 */
export const designAddon = (config, spec) => {
  const s = rec(spec)
  const found = botFor(config, s.bot)
  if ('error' in found) return found
  const { profile } = found
  if (profile.avatar !== 'clawd') return { error: FOR_THE_CRAB }
  const replace = typeof s.replace === 'string' ? s.replace.trim() : ''
  const target = replace === '' ? undefined : ownNamed(profile.addons, replace)
  if (replace !== '' && !target) return { error: `${profile.name} has no add-on of its own called "${replace.slice(0, MAX_NAME)}". ${ownList(profile.addons, 'add-ons')}` }
  if (!target && profile.addons.length >= MAX_CUSTOM_ADDONS) return { error: ADDONS_FULL }
  const name = s.name ?? target?.name
  const id = target?.id ?? freshAmong(`my-${slug(typeof name === 'string' ? name : '', 'addon')}`, profile.addons.map(a => a.id))
  const checked = checkAddon({ id, name, slot: s.slot, palette: s.palette, art: s.art, at: s.at })
  if ('error' in checked) return checked
  return { addon: checked.addon, profileId: profile.id, isNew: !target }
}

/** Keeps a designed add-on with its bot, and puts it on, in its slot. */
export const adoptAddon = (config, profileId, addon) => {
  const profile = config.profiles.find(p => p.id === profileId)
  if (!profile) return { error: 'No such bot.' }
  if (profile.avatar !== 'clawd') return { error: FOR_THE_CRAB }
  const checked = checkAddon(addon)
  if ('error' in checked) return checked
  const made = checked.addon
  if (!made.id.startsWith('my-')) return { error: 'The id of an add-on of the person\'s own starts with "my-".' }
  const existing = profile.addons.some(a => a.id === made.id)
  if (!existing && profile.addons.length >= MAX_CUSTOM_ADDONS) return { error: ADDONS_FULL }
  const addons = existing ? profile.addons.map(a => (a.id === made.id ? made : a)) : [...profile.addons, made]
  return {
    config: withProfile(config, profile.id, p => ({ ...p, addons, wearing: { ...p.wearing, [made.slot]: made.id } })),
    message: `${profile.name} is wearing the ${made.name.toLowerCase()}.`,
  }
}

// ---- dressing up, and switching moves, one change at a time ----

const addonName = (profile, id) => profile.addons.find(a => a.id === id)?.name.toLowerCase() ?? id.replace(/-/g, ' ')

const wearAddon = (config, slot, id) => {
  if (!ADDON_SLOTS.includes(slot)) return { error: `slot is one of: ${ADDON_SLOTS.join(', ')}.` }
  const profile = activeProfile(config)
  if (id === null || id === undefined) {
    const was = profile.wearing[slot]
    const { [slot]: _gone, ...rest } = profile.wearing
    return { config: withProfile(config, profile.id, p => ({ ...p, wearing: rest })), message: was ? `Took off the ${addonName(profile, was)}.` : 'Nothing was worn there.' }
  }
  if (typeof id !== 'string' || !canWear(profile.addons, slot, id)) return { error: `There is no ${slot} add-on called "${quoted(id)}".` }
  return { config: withProfile(config, profile.id, p => ({ ...p, wearing: { ...p.wearing, [slot]: id } })), message: `${profile.name} is wearing the ${addonName(profile, id)}.` }
}

/** A built-in move is switched off by its id in `play.off`; a move of the person's own has its own `on`. */
const switchMove = (config, id, on) => {
  if (typeof on !== 'boolean') return { error: 'on is true or false.' }
  const profile = activeProfile(config)
  if (BUILTIN_HABIT_IDS.includes(id)) {
    const off = on ? profile.play.off.filter(x => x !== id) : [...new Set([...profile.play.off, id])]
    return { config: withProfile(config, profile.id, p => ({ ...p, play: { ...p.play, off } })), message: `The built-in move ${id} is ${on ? 'on' : 'off'}.` }
  }
  const move = profile.moves.find(m => m.id === id)
  if (!move) return { error: `${profile.name} has no move "${quoted(id)}".` }
  return { config: withProfile(config, profile.id, p => ({ ...p, moves: p.moves.map(m => (m.id === id ? { ...m, on } : m)) })), message: `${move.name} is ${on ? 'on' : 'off'}.` }
}

const deleteMove = (config, id) => {
  if (BUILTIN_HABIT_IDS.includes(id)) return { error: 'A built-in move cannot be deleted. Switch it off instead.' }
  const profile = activeProfile(config)
  const move = profile.moves.find(m => m.id === id)
  if (!move) return { error: `${profile.name} has no move "${quoted(id)}".` }
  return { config: withProfile(config, profile.id, p => ({ ...p, moves: p.moves.filter(m => m.id !== id) })), message: `Deleted the move ${move.name}.` }
}

/** Deleting an add-on of the person's own also takes it off. */
const deleteAddon = (config, id) => {
  const profile = activeProfile(config)
  if (Object.values(BUILTIN_ADDON_IDS).some(ids => ids.includes(id))) return { error: 'A built-in add-on cannot be deleted.' }
  const addon = profile.addons.find(a => a.id === id)
  if (!addon) return { error: `${profile.name} has no add-on of its own called "${quoted(id)}".` }
  const wearing = Object.fromEntries(Object.entries(profile.wearing).filter(([, worn]) => worn !== id))
  return { config: withProfile(config, profile.id, p => ({ ...p, addons: p.addons.filter(a => a.id !== id), wearing })), message: `Deleted the ${addon.name.toLowerCase()}.` }
}

/** Why a profile patch is not acceptable, or null. A patch names only what changes. */
export const checkPatch = patch => {
  const p = rec(patch)
  const known = ['name', 'avatar', 'sprite', 'appearance', 'animation', 'position', 'panel', 'personality', 'play', 'wearing']
  const extra = Object.keys(p).find(k => !known.includes(k))
  if (extra) return `Unknown setting "${extra}".`
  if ('name' in p && typeof p.name !== 'string') return 'Name must be text.'
  if ('sprite' in p && p.sprite !== null) {
    const checked = checkSprite(p.sprite)
    if ('error' in checked) return checked.error
  }
  if ('avatar' in p && p.avatar !== CUSTOM_AVATAR) {
    const bad = oneOf('Avatar', p.avatar, AVATARS)
    if (bad) return bad
  }
  const a = rec(p.appearance)
  for (const [key, allowed] of [['size', SIZES], ['theme', THEMES]]) {
    if (key in a) {
      const bad = oneOf(key[0].toUpperCase() + key.slice(1), a[key], allowed)
      if (bad) return bad
    }
  }
  for (const [key, allowed] of [['skin', SKINS], ['accent', ACCENTS]]) {
    if (key in a && !allowed.includes(a[key]) && !hexColor(a[key])) return `${key[0].toUpperCase() + key.slice(1)} is one of: ${allowed.join(', ')}, or a colour written like #3fa7d6.`
  }
  if ('opacity' in a && !(Number.isInteger(a.opacity) && a.opacity >= 20 && a.opacity <= 100)) return 'Opacity is a whole number from 20 to 100.'
  const n = rec(p.animation)
  for (const [key, allowed] of [['idle', IDLE_STYLES], ['speed', SPEEDS]]) {
    if (key in n) {
      const bad = oneOf(`Animation ${key}`, n[key], allowed)
      if (bad) return bad
    }
  }
  if ('reducedMotion' in n && typeof n.reducedMotion !== 'boolean') return 'Reduced motion is on or off.'
  if ('position' in p) {
    const pos = rec(p.position)
    const isCustom = pos.anchor === 'custom' && Number.isFinite(pos.x) && Number.isFinite(pos.y)
    if (!isCustom && !ANCHORS.includes(pos.anchor)) return `Position is a corner (${ANCHORS.join(', ')}) or custom x and y.`
  }
  const pn = rec(p.panel)
  for (const [key, [min, max], label] of [['width', PANEL_WIDTH_RANGE, 'Panel width'], ['replyHeight', PANEL_REPLY_RANGE, 'Reply height']]) {
    if (key in pn && !(Number.isInteger(pn[key]) && pn[key] >= min && pn[key] <= max)) return `${label} is a whole number from ${min} to ${max}.`
  }
  if ('autoFit' in pn && typeof pn.autoFit !== 'boolean') return 'Growing for long replies is on or off.'
  const s = rec(p.personality)
  if ('tone' in s) {
    const bad = oneOf('Tone', s.tone, TONES)
    if (bad) return bad
  }
  if ('notes' in s && (typeof s.notes !== 'string' || s.notes.length > MAX_NOTES)) return `Notes are text of ${MAX_NOTES} characters at most.`
  if ('play' in p) {
    if (!isRec(p.play)) return 'play is { "on": true, "often": "sometimes" }.'
    const extra = extraKey(p.play, ['on', 'often'])
    if (extra !== undefined) return `Unknown setting "play.${quoted(extra)}".`
    if ('on' in p.play && typeof p.play.on !== 'boolean') return 'Play around is on or off.'
    if ('often' in p.play) {
      const bad = oneOf('How often', p.play.often, OFTEN)
      if (bad) return bad
    }
  }
  if ('wearing' in p) {
    if (!isRec(p.wearing)) return 'wearing is an add-on id for each slot, or null for none, such as { "head": "cap" }.'
    for (const [slot, id] of Object.entries(p.wearing)) {
      if (!ADDON_SLOTS.includes(slot)) return `slot is one of: ${ADDON_SLOTS.join(', ')}.`
      if (id !== null && (typeof id !== 'string' || !ID.test(id))) return `wearing.${slot} is the id of an add-on, or null for none.`
    }
  }
  return null
}

/** Applies a patch to one profile: renames go through the name rules, the rest merges in. */
export const patchProfile = (config, id, patch) => {
  const profile = config.profiles.find(p => p.id === id)
  if (!profile) return { error: 'No such bot.' }
  const bad = checkPatch(patch)
  if (bad) return { error: bad }
  // What it is to wear has to be one of the add-ons made for that slot.
  for (const [slot, id] of Object.entries(rec(patch.wearing))) {
    if (id !== null && !canWear(profile.addons, slot, id)) return { error: `There is no ${slot} add-on called "${quoted(id)}".` }
  }
  let next = config
  if (typeof patch.name === 'string' && patch.name.trim() !== profile.name) {
    const renamed = renameProfile(config, id, patch.name)
    if ('error' in renamed) return renamed
    next = renamed.config
  }
  // The pixel art comes with the patch, is taken away by it (null), or stays as it was.
  const sprite = 'sprite' in patch ? patch.sprite : profile.sprite
  if (patch.avatar === CUSTOM_AVATAR && !sprite) return { error: 'This bot has no pixel art of its own yet. Ask Claude to design one: /mini-bot design <what it should look like>.' }
  const merged = {
    ...next.profiles.find(p => p.id === id),
    avatar: patch.avatar ?? (sprite ? profile.avatar : profile.avatar === CUSTOM_AVATAR ? defaultProfile().avatar : profile.avatar),
    sprite: sprite ?? undefined,
    appearance: { ...profile.appearance, ...rec(patch.appearance) },
    animation: { ...profile.animation, ...rec(patch.animation) },
    position: patch.position ?? profile.position,
    panel: { ...profile.panel, ...rec(patch.panel) },
    personality: { ...profile.personality, ...rec(patch.personality) },
    // null takes a slot off.
    wearing: Object.fromEntries(Object.entries({ ...profile.wearing, ...rec(patch.wearing) }).filter(([, worn]) => worn !== null)),
    play: { ...profile.play, ...rec(patch.play) },
  }
  return {
    config: { ...next, profiles: next.profiles.map(p => (p.id === id ? normalizeProfile(merged) : p)) },
    message: `Updated ${merged.name}.`,
  }
}

const SETTINGS_KEYS = ['sound', 'notifications', 'startup', 'display', 'hotkey', 'computer', 'live', 'assistant', 'status', 'voice', 'music', 'onboarded', 'visible']

/** Why a change to Gemini and the helpers cannot be made, or null. These sentences are the ones /mini-bot set gives (fields.ts says the same). */
const checkVoice = patch => {
  const v = rec(patch)
  const extra = extraKey(v, ['quickChat', 'headphones', 'voiceId', 'headsUpMinutes', 'headsUpSay', 'briefing', 'briefingSay', 'focusMinutes'])
  if (extra !== undefined) return `Unknown setting "voice.${quoted(extra)}".`
  for (const [key, label] of [['quickChat', 'Quick chat by Gemini'], ['headphones', 'Headphones'], ['voiceId', 'Voice ID'], ['headsUpSay', 'Say the heads-up aloud'], ['briefingSay', 'Say the briefing aloud']]) {
    if (key in v && typeof v[key] !== 'boolean') return `${label} is on or off.`
  }
  for (const [key, [min, max], label] of [['headsUpMinutes', HEADS_UP_RANGE, 'Heads-up minutes'], ['focusMinutes', FOCUS_RANGE, 'Focus minutes']]) {
    if (key in v && !whole(v[key], min, max)) return `${label} is a whole number from ${min} to ${max}.`
  }
  if ('briefing' in v) {
    if (!isRec(v.briefing)) return 'The briefing is { "days": "weekdays", "time": "08:00" }.'
    const b = v.briefing
    const wrong = extraKey(b, ['days', 'time'])
    if (wrong !== undefined) return `Unknown setting "voice.briefing.${quoted(wrong)}".`
    if ('days' in b && !BRIEFING_DAYS.includes(b.days)) return `Briefing days is one of: ${BRIEFING_DAYS.join(', ')}.`
    if ('time' in b && !(typeof b.time === 'string' && TIME_OF_DAY.test(b.time))) return 'The briefing time is a time of day written HH:MM on a 24-hour clock, such as 08:00.'
  }
  return null
}

/** Why a change to the music settings cannot be made, or null. These sentences are the ones /mini-bot set gives (fields.ts says the same). */
const checkMusic = patch => {
  const m = rec(patch)
  const extra = extraKey(m, ['show', 'control', 'spotifyClientId', 'cardHold'])
  if (extra !== undefined) return `Unknown setting "music.${quoted(extra)}".`
  for (const [key, label] of [['show', 'Show what is playing'], ['control', 'Let Mini control the music']]) {
    if (key in m && typeof m[key] !== 'boolean') return `${label} is on or off.`
  }
  if ('spotifyClientId' in m && !(typeof m.spotifyClientId === 'string' && SPOTIFY_ID.test(m.spotifyClientId))) return 'The Spotify client id is letters and digits only, 100 at most.'
  if ('cardHold' in m && !CARD_HOLDS.includes(m.cardHold)) return `Hold the card is one of: ${CARD_HOLDS.join(', ')}.`
  return null
}

/** Why a change to the PC status cannot be made, or null. */
const checkStatus = patch => {
  const s = rec(patch)
  if ('strip' in s && typeof s.strip !== 'boolean') return 'Show PC status is on or off.'
  if ('react' in s && typeof s.react !== 'boolean') return 'React to my PC is on or off.'
  return null
}

const HOTKEY_LABELS = {
  toggle: 'the hide/show shortcut',
  talk: 'the talk key',
  look: 'the key that shows Claude your window',
  summarize: 'the key that summarizes the page in front',
  terminal: "the key that opens Claude Code's own window",
  talkLive: 'the Talk live key',
}

/** Why changed shortcuts cannot be used, or null. No two of them may be the same key, and none may be the key that stops computer control. */
const checkHotkeys = (config, patch) => {
  const p = rec(patch)
  const wanted = { ...config.hotkey }
  for (const name of Object.keys(HOTKEY_LABELS)) {
    if (!(name in p)) continue
    const key = parseHotkey(p[name])
    if (key === null) return 'A shortcut is Ctrl, Alt or Win with a letter, a digit, Space or F1-F12, for example Ctrl+Alt+M. "off" turns it off.'
    wanted[name] = key
  }
  for (const name of Object.keys(p).filter(n => n in HOTKEY_LABELS)) {
    if (wanted[name] === 'off') continue
    if (wanted[name] === config.computer.stopKey) return `${config.computer.stopKey} is the key that stops computer control.`
    const clash = Object.keys(HOTKEY_LABELS).find(other => other !== name && wanted[other] === wanted[name])
    if (clash) return `${wanted[name]} is already ${HOTKEY_LABELS[clash]}.`
  }
  return null
}

/** Why a change to how the bot talks cannot be made, or null. */
const checkLive = patch => {
  const l = rec(patch)
  if ('speak' in l && !SPEAK_MODES.includes(l.speak)) return `Speaking replies is one of: ${SPEAK_MODES.join(', ')}.`
  for (const key of ['followUp', 'review']) if (key in l && typeof l[key] !== 'boolean') return `${key} is on or off.`
  if ('voice' in l && (typeof l.voice !== 'string' || l.voice.length > 60)) return 'The voice is the name of a Windows voice, such as Microsoft Zira Desktop.'
  if ('rate' in l && !(Number.isInteger(l.rate) && l.rate >= VOICE_RATE_RANGE[0] && l.rate <= VOICE_RATE_RANGE[1])) return `The speaking speed is a whole number from ${VOICE_RATE_RANGE[0]} to ${VOICE_RATE_RANGE[1]}.`
  return null
}

/** Why a change to Mini's own session cannot be made, or null. */
const checkAssistant = patch => {
  const a = rec(patch)
  for (const key of ['session', 'offered']) if (key in a && typeof a[key] !== 'boolean') return `${key} is on or off.`
  if ('model' in a && a.model !== '' && modelName(a.model) === null) return 'The model is a name Claude Code knows, such as sonnet, opus or haiku, or "default".'
  if ('permissions' in a && !SESSION_PERMISSIONS.includes(a.permissions)) return `The session's permission mode is one of: ${SESSION_PERMISSIONS.join(', ')}.`
  return null
}

/** Why a change to the computer-control settings cannot be made, or null. */
const checkComputer = (config, patch) => {
  const c = rec(patch)
  if ('level' in c && !CONTROL_LEVELS.includes(c.level)) return `The control level is one of: ${CONTROL_LEVELS.join(', ')}.`
  if ('stopKey' in c) {
    const key = parseHotkey(c.stopKey)
    if (key === null || key === 'off') return 'The stop key is Ctrl, Alt or Win with a letter, a digit, F1-F12, Esc or Pause, for example Ctrl+Alt+Esc. It cannot be turned off.'
    for (const [name, label] of Object.entries(HOTKEY_LABELS)) if (key === config.hotkey[name]) return `${key} is already ${label}.`
  }
  if ('blockedApps' in c && !(Array.isArray(c.blockedApps) && c.blockedApps.length <= MAX_BLOCKED_APPS && c.blockedApps.every(a => appName(a) !== null))) {
    return `Blocked apps are program names such as "chrome" or "outlook", ${MAX_BLOCKED_APPS} at most.`
  }
  for (const [key, [min, max], label] of [['maxActions', CONTROL_ACTIONS_RANGE, 'The action limit'], ['maxMinutes', CONTROL_MINUTES_RANGE, 'The time limit']]) {
    if (key in c && !(Number.isInteger(c[key]) && c[key] >= min && c[key] <= max)) return `${label} is a whole number from ${min} to ${max}.`
  }
  return null
}

/** Applies changes that belong to the whole companion rather than one bot. */
export const patchSettings = (config, patch) => {
  const p = rec(patch)
  const extra = Object.keys(p).find(k => !SETTINGS_KEYS.includes(k))
  if (extra) return { error: `Unknown setting "${extra}".` }
  const bad = checkHotkeys(config, p.hotkey) ?? checkComputer(config, p.computer) ?? checkLive(p.live) ?? checkAssistant(p.assistant) ?? checkStatus(p.status) ?? checkVoice(p.voice) ?? checkMusic(p.music)
  if (bad) return { error: bad }
  const merged = {
    ...config,
    ...('onboarded' in p ? { onboarded: p.onboarded } : {}),
    ...('visible' in p ? { visible: p.visible } : {}),
    sound: { ...config.sound, ...rec(p.sound) },
    notifications: { ...config.notifications, ...rec(p.notifications) },
    startup: { ...config.startup, ...rec(p.startup) },
    display: { ...config.display, ...rec(p.display) },
    hotkey: { ...config.hotkey, ...rec(p.hotkey) },
    computer: { ...config.computer, ...rec(p.computer) },
    live: { ...config.live, ...rec(p.live) },
    assistant: { ...config.assistant, ...rec(p.assistant) },
    status: { ...config.status, ...rec(p.status) },
    voice: { ...config.voice, ...rec(p.voice), briefing: { ...config.voice.briefing, ...rec(rec(p.voice).briefing) } },
    music: { ...config.music, ...rec(p.music) },
  }
  return { config: normalizeConfig(merged), message: 'Settings updated.' }
}

/**
 * One change asked for over the runtime's interface (`POST /v1/config/apply`),
 * by the floating UI: { op: 'create' | 'select' | 'rename' | 'delete' | 'update' | 'settings' | 'move' | 'resize', ... }.
 * For the bot on the screen: { op: 'wear', slot, id } (id null takes the slot off), { op: 'switch-move', id, on },
 * { op: 'delete-move', id }, { op: 'delete-addon', id } (which also takes it off).
 */
export const applyOp = (config, op) => {
  const o = rec(op)
  switch (o.op) {
    case 'create':
      return createProfile(config, o.name, o.copyOf)
    case 'select':
      return selectProfile(config, o.id)
    case 'rename':
      return renameProfile(config, o.id, o.name)
    case 'delete':
      return deleteProfile(config, o.id)
    case 'update':
      return patchProfile(config, o.id ?? config.activeProfileId, o.patch)
    case 'settings':
      return patchSettings(config, o.patch)
    case 'move':
      return patchProfile(config, config.activeProfileId, { position: { anchor: 'custom', x: o.x, y: o.y } })
    case 'resize':
      return patchProfile(config, config.activeProfileId, { panel: { width: o.width, replyHeight: o.replyHeight } })
    case 'wear':
      return wearAddon(config, o.slot, o.id)
    case 'switch-move':
      return switchMove(config, o.id, o.on)
    case 'delete-move':
      return deleteMove(config, o.id)
    case 'delete-addon':
      return deleteAddon(config, o.id)
    default:
      return { error: 'Unknown change.' }
  }
}
