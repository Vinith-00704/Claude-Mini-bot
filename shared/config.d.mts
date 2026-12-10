export declare const AVATARS: readonly ['clawd', 'blob', 'robot', 'cat', 'ghost', 'bunny']
export declare const SKINS: readonly ['claude', 'sunrise', 'ocean', 'forest', 'berry', 'slate']
export declare const SIZES: readonly ['small', 'medium', 'large']
export declare const IDLE_STYLES: readonly ['none', 'subtle', 'lively']
export declare const SPEEDS: readonly ['slow', 'normal', 'fast']
export declare const TONES: readonly ['neutral', 'cheerful', 'calm', 'playful']
export declare const ANCHORS: readonly ['bottom-right', 'bottom-left', 'top-right', 'top-left']
export declare const STARTUP_MODES: readonly ['manual', 'restore', 'always']
export declare const MODEL_LABELS: readonly ['full', 'model', 'off']
export declare const DEFAULT_HOTKEY: 'Ctrl+Alt+B'
export declare const CONTROL_LEVELS: readonly ['step', 'important', 'free']
export declare const DEFAULT_STOP_KEY: 'Ctrl+Alt+Esc'
export declare const MAX_BLOCKED_APPS: number
export declare const CONTROL_ACTIONS_RANGE: readonly [number, number]
export declare const CONTROL_MINUTES_RANGE: readonly [number, number]
export declare const DEFAULT_TALK_KEY: 'Ctrl+Alt+Space'
export declare const DEFAULT_LOOK_KEY: 'Ctrl+Alt+Q'
export declare const DEFAULT_SUMMARIZE_KEY: 'Ctrl+Alt+P'
export declare const DEFAULT_TERMINAL_KEY: 'Ctrl+Alt+T'
export declare const DEFAULT_TALK_LIVE_KEY: 'off'
export declare const BRIEFING_DAYS: readonly ['off', 'daily', 'weekdays']
export declare const HEADS_UP_RANGE: readonly [number, number]
export declare const FOCUS_RANGE: readonly [number, number]
export declare const CUSTOM_AVATAR: 'custom'
export declare const SPRITE_SIZE_RANGE: readonly [number, number]
export declare const SPRITE_STATES: readonly ['idle', 'blink', 'listening', 'thinking', 'working', 'done', 'error']
export declare const MAX_SPRITE_COLORS: number
export declare const MAX_SPRITE_FRAMES: number
export declare const SPEAK_MODES: readonly ['spoken', 'always', 'off']
export declare const CARD_HOLDS: readonly ['change', 'always']
export declare const VOICE_RATE_RANGE: readonly [number, number]
export declare const SESSION_PERMISSIONS: readonly ['auto', 'acceptEdits', 'manual']
export declare const ACCENTS: readonly ['claude', 'blue', 'green', 'pink', 'orange', 'purple']
export declare const CONFIG_VERSION: 8
export declare const THEMES: readonly ['dark', 'light']
export declare const PANEL_WIDTH_RANGE: readonly [number, number]
export declare const PANEL_REPLY_RANGE: readonly [number, number]
export declare const MAX_PROFILES: number
export declare const MAX_NAME: number
export declare const MAX_NOTES: number
export declare const ADDON_SLOTS: readonly ['head', 'eyes', 'neck', 'feet', 'hand']
export declare const BUILTIN_ADDON_IDS: {
  readonly head: readonly ['cap', 'beanie', 'wizard-hat', 'crown', 'headphones']
  readonly eyes: readonly ['glasses', 'sunglasses']
  readonly neck: readonly ['scarf', 'bow-tie']
  readonly feet: readonly ['boots', 'sneakers']
  readonly hand: readonly ['mug', 'flag']
}
export declare const BUILTIN_CLIP_IDS: readonly ['droop', 'fan', 'shake', 'cheer', 'shiver', 'yawn', 'look-around', 'hop', 'stretch']
export declare const IDLE_HABIT_IDS: readonly ['walk-taskbar', 'sit-window', 'hang-title', 'peek-edge', 'nap', 'watch-cursor']
export declare const PC_TRIGGERS: readonly [
  'battery-low', 'charger-in', 'charger-out', 'cpu-busy', 'memory-high', 'hot', 'disk-low',
  'network-lost', 'network-back', 'welcome-back', 'late-night', 'window-gone',
]
export declare const CLAUDE_TRIGGERS: readonly ['thinking', 'working', 'done']
export declare const TRIGGERS: readonly ['idle', ...typeof CLAUDE_TRIGGERS, ...typeof PC_TRIGGERS]
/** One built-in reaction for each PC trigger: `react-<trigger>`. */
export declare const REACTION_IDS: readonly `react-${PcTrigger}`[]
export declare const STEPS: readonly ['play', 'walk', 'sit', 'hang', 'peek', 'nap', 'wave', 'look-at-cursor', 'say', 'wait', 'home']
export declare const PLACES: readonly ['taskbar', 'window-top', 'screen-edge', 'cursor', 'home']
export declare const OFTEN: readonly ['rarely', 'sometimes', 'often']
export declare const SKIN_HEX: Readonly<Record<(typeof SKINS)[number], HexColor>>
export declare const MAX_ADDON_COLORS: number
export declare const ADDON_MAX_WIDTH: number
export declare const ADDON_MAX_HEIGHT: number
export declare const MAX_CUSTOM_ADDONS: number
export declare const MAX_MOVES: number
export declare const MAX_CLIP_STEPS: number
export declare const MAX_CLIP_PICTURES: number
export declare const MAX_HABIT_STEPS: number
export declare const MAX_SAY: number

/** One of the built-in characters, or 'custom' for a bot drawn from its own pixel art. */
export type Avatar = (typeof AVATARS)[number] | 'custom'
/** A colour written like "#3fa7d6". */
export type HexColor = `#${string}`
export type Skin = (typeof SKINS)[number] | HexColor
export type SpriteState = (typeof SPRITE_STATES)[number]
/** A bot's own pixel art: a grid of cells, a few colours, and one picture or a few for each state. Only idle is required. */
export type Sprite = {
  width: number
  height: number
  palette: Record<string, HexColor>
  frames: { idle: string[][] } & Partial<Record<SpriteState, string[][]>>
}
export type Size = (typeof SIZES)[number]
export type IdleStyle = (typeof IDLE_STYLES)[number]
export type Speed = (typeof SPEEDS)[number]
export type Tone = (typeof TONES)[number]
export type Anchor = (typeof ANCHORS)[number]
export type StartupMode = (typeof STARTUP_MODES)[number]
export type ModelLabel = (typeof MODEL_LABELS)[number]
export type ControlLevel = (typeof CONTROL_LEVELS)[number]
export type SpeakMode = (typeof SPEAK_MODES)[number]
export type SessionPermissions = (typeof SESSION_PERMISSIONS)[number]
export type Accent = (typeof ACCENTS)[number] | HexColor
export type Theme = (typeof THEMES)[number]
export type BriefingDays = (typeof BRIEFING_DAYS)[number]
export type CardHold = (typeof CARD_HOLDS)[number]

export type Position = { anchor: Anchor } | { anchor: 'custom'; x: number; y: number }

export type AddonSlot = (typeof ADDON_SLOTS)[number]
/**
 * A small piece of pixel art worn on Clawd. `art` is rows of palette keys ("." for nothing); `at` is where its top-left
 * cell goes, [column, row] on Clawd's 24 x 15 grid (head, eyes, neck), from the right arm's top-left (hand), or from each
 * leg's top-left (feet).
 */
export type Addon = { id: string; name: string; slot: AddonSlot; palette: Record<string, HexColor>; art: string[]; at: [number, number] }
/** One pose of a Clawd clip. Checked clips have every key; a key left out of what is sent is open, down, both, 0, 0. */
export type ClipStep = {
  eyes: 'open' | 'left' | 'right' | 'closed' | 'wink'
  arms: 'down' | 'up' | 'one-up'
  feet: 'both' | 'left' | 'right'
  lift: number
  lean: number
  ms: number
}
/** A short animation played on the spot: Clawd's poses, or pictures in the grid of a bot with its own sprite. */
export type Clip = { steps: ClipStep[] } | { pictures: { rows: string[]; ms: number }[] }
export type PcTrigger = (typeof PC_TRIGGERS)[number]
export type Trigger = (typeof TRIGGERS)[number]
export type Place = (typeof PLACES)[number]
export type Often = (typeof OFTEN)[number]
/** One step of a habit. Nothing else is a step. */
export type Step =
  | { do: 'play'; clip: string; times: number }
  | { do: 'walk'; to: Place }
  | { do: 'sit' | 'hang' | 'peek' | 'nap' | 'wave' | 'look-at-cursor'; ms: number }
  | { do: 'say'; text: string }
  | { do: 'wait'; ms: number }
  | { do: 'home' }
/** When Mini does something, and what. */
export type Habit = { trigger: Trigger; steps: Step[] }
/** What a person makes and keeps: a name, its own clip if it plays one, and one habit. */
export type Move = { id: string; name: string; on: boolean; clip?: Clip; habit: Habit }
/** A built-in move, in wardrobe.mjs: always on unless switched off in `play.off`. */
export type BuiltinMove = { id: string; name: string; clip?: Clip; habit: Habit }
/** Play around, how often, and the built-in moves switched off. */
export type Play = { on: boolean; often: Often; off: string[] }
/** The PC's status: the strip beside the bot, and reacting to what the PC reports. */
export type Status = { strip: boolean; react: boolean }
/**
 * Gemini and the helpers. Quick chat sends what is typed in the bot to Gemini first and behaves as off until Gemini is allowed (the `gemini` trust).
 * `headsUpMinutes` is how long before a meeting (0 is never), `briefing.time` is "HH:MM" on a 24-hour clock, `focusMinutes` the default focus length.
 * The Gemini key, the calendar link and the voiceprint are never settings.
 */
export type Voice = {
  quickChat: boolean
  headphones: boolean
  voiceId: boolean
  headsUpMinutes: number
  headsUpSay: boolean
  briefing: { days: BriefingDays; time: string }
  briefingSay: boolean
  focusMinutes: number
}
/**
 * Music. `show` puts the song playing on this PC in the bot and `control` lets Mini pause, skip and play songs; both behave as off until
 * the person has allowed it (the `music` trust). `spotifyClientId` is the person's own Spotify client id (letters and digits only, 100 at
 * most; empty is none). `cardHold` is how long the card the bot holds up stays: 'change' (about 10 seconds after a song starts or changes) or
 * 'always' (while something is playing). What is playing is never a setting.
 */
export type Music = { show: boolean; control: boolean; spotifyClientId: string; cardHold: CardHold }
/** The look the runtime reports with its state, ready to draw. Only Clawd wears add-ons. */
export type Look = { avatar: Avatar; skin: HexColor; sprite?: Sprite; worn: Addon[] }

/** What one bot looks like, how it moves and how it talks. Only the personality reaches Claude, with what is sent from the bot. */
export type Profile = {
  id: string
  name: string
  avatar: Avatar
  /** Its own pixel art, if it was given any. Kept while it wears another avatar. */
  sprite?: Sprite
  appearance: { skin: Skin; size: Size; opacity: number; accent: Accent; theme: Theme }
  /** `idle` is the animation intensity. */
  animation: { idle: IdleStyle; speed: Speed; reducedMotion: boolean }
  position: Position
  /** The chat panel's size at 100% scaling; `replyHeight` is the reply area only. `autoFit` lets it grow for long replies. */
  panel: { width: number; replyHeight: number; autoFit: boolean }
  /** How the bot talks. A tone other than neutral, and the notes, go to Claude as a short note with what is sent from the bot. */
  personality: { tone: Tone; notes: string }
  /** Its own add-ons (ids "my-..."), 24 at most. */
  addons: Addon[]
  /** What it wears, by slot: a built-in add-on's id or one of its own. Only Clawd shows them. */
  wearing: Partial<Record<AddonSlot, string>>
  /** The moves it was taught, 32 at most. */
  moves: Move[]
  play: Play
}

export type Config = {
  version: 8
  revision: number
  activeProfileId: string
  profiles: Profile[]
  visible: boolean
  onboarded: boolean
  sound: { voice: boolean; effects: boolean; volume: number }
  notifications: { enabled: boolean; onTurnComplete: boolean; onAccessChange: boolean }
  startup: { mode: StartupMode; stopWithSession: boolean }
  display: { modelLabel: ModelLabel }
  /** Shortcuts that work from any program, written like "Ctrl+Alt+M", or "off": hide and show the bot, talk, show Claude the window in front, summarize the page in front, open Claude Code's own window, talk live to Gemini ("off" by default). */
  hotkey: { toggle: string; talk: string; look: string; summarize: string; terminal: string; talkLive: string }
  /** Live talking: when replies are said aloud, listening on after a reply, checking what was heard before it goes, the Windows voice (empty for its default) and speed. */
  live: { speak: SpeakMode; followUp: boolean; review: boolean; voice: string; rate: number }
  /** Mini's own Claude Code session: whether the companion keeps one running, whether the person has been offered it, its model (empty for the default) and permission mode. */
  assistant: { session: boolean; offered: boolean; model: string; permissions: SessionPermissions }
  /** Computer control's limits. `blockedApps` are program names ("outlook"), added to the ones always blocked. */
  computer: { level: ControlLevel; stopKey: string; blockedApps: string[]; maxActions: number; maxMinutes: number }
  /** Show PC status (the strip, off by default) and React to my PC (on by default). */
  status: Status
  /** Gemini and the helpers. */
  voice: Voice
  /** Music. */
  music: Music
  wasRunning: boolean
}

export type ProfilePatch = {
  name?: string
  avatar?: Avatar
  /** New pixel art, or null to take it away. */
  sprite?: Sprite | null
  appearance?: Partial<Profile['appearance']>
  animation?: Partial<Profile['animation']>
  position?: Position
  panel?: Partial<Profile['panel']>
  personality?: Partial<Profile['personality']>
  /** Play around and how often. */
  play?: Partial<Pick<Play, 'on' | 'often'>>
  /** An add-on id for a slot, or null to take it off. */
  wearing?: Partial<Record<AddonSlot, string | null>>
}

export type SettingsPatch = {
  sound?: Partial<Config['sound']>
  notifications?: Partial<Config['notifications']>
  startup?: Partial<Config['startup']>
  display?: Partial<Config['display']>
  hotkey?: Partial<Config['hotkey']>
  computer?: Partial<Config['computer']>
  live?: Partial<Config['live']>
  assistant?: Partial<Config['assistant']>
  status?: Partial<Status>
  voice?: Partial<Omit<Voice, 'briefing'>> & { briefing?: Partial<Voice['briefing']> }
  music?: Partial<Music>
  onboarded?: boolean
  visible?: boolean
}

export type Result = { config: Config; message: string } | { error: string }

export type Op =
  | { op: 'create'; name: string; copyOf?: string }
  | { op: 'select'; id: string }
  | { op: 'rename'; id: string; name: string }
  | { op: 'delete'; id: string }
  | { op: 'update'; id?: string; patch: ProfilePatch }
  | { op: 'settings'; patch: SettingsPatch }
  | { op: 'move'; x: number; y: number }
  | { op: 'resize'; width: number; replyHeight: number }
  | { op: 'wear'; slot: AddonSlot; id: string | null }
  | { op: 'switch-move'; id: string; on: boolean }
  | { op: 'delete-move'; id: string }
  | { op: 'delete-addon'; id: string }

export declare function defaultProfile(id?: string, name?: string): Profile
export declare function defaultConfig(): Config
export declare function normalizeProfile(raw: unknown, index?: number, legacyPosition?: unknown): Profile
export declare function normalizeConfig(raw: unknown): Config
/** A shortcut in its one spelling ("Ctrl+Alt+M"), 'off', or null when it cannot be used. */
export declare function parseHotkey(raw: unknown): string | null
/** A colour written "#3fa7d6" in its one spelling, or null. */
export declare function hexColor(raw: unknown): HexColor | null
/** A bot's pixel art, checked: the sprite in its one form, or what is wrong with it. */
export declare function checkSprite(raw: unknown): { sprite: Sprite } | { error: string }
/** A program's name as compared ("EXCEL.EXE" is "excel"), or null when it is not a usable name. */
export declare function appName(raw: unknown): string | null
/** A model name as Claude Code takes it after --model, or null. */
export declare function modelName(raw: unknown): string | null
export declare function sameChoices(a: Config, b: Config): boolean
/** A whole copy of the settings from Claude Code's side, with what that copy cannot hold (a bot's own art and colours, the newer shortcuts) kept from the current settings. */
export declare function keepWhatACopyCannotHold(incoming: unknown, current: Config): unknown
/** A short mark of what the settings say, ignoring their revision. */
export declare function configKey(config: Config): string
export declare function activeProfile(config: Config): Profile
export declare function findProfile(config: Config, query: string): Profile | undefined
export declare function checkName(config: Config, name: string, exceptId?: string): { name: string } | { error: string }
export declare function selectProfile(config: Config, id: string): Result
export declare function createProfile(config: Config, name: string, copyOf?: string): Result
export declare function renameProfile(config: Config, id: string, name: string): Result
export declare function deleteProfile(config: Config, id: string): Result
export declare function checkPatch(patch: unknown): string | null
export declare function patchProfile(config: Config, id: string, patch: ProfilePatch): Result
export declare function patchSettings(config: Config, patch: SettingsPatch): Result
export declare function applyOp(config: Config, op: unknown): Result
/** A bot designed from a description, checked: the profile it would be, or what is wrong with the design. */
export declare function designBot(config: Config, spec: unknown): { profile: Profile; isNew: boolean } | { error: string }
/** Adds a designed bot, or changes the one it redesigns, and switches to it. */
export declare function adoptBot(config: Config, profile: Profile): Result
/** Plain text on one line, 1 to `max` characters after trimming (runs of spaces made one), or null: no control or invisible characters, no < or >. */
export declare function plainText(raw: unknown, max: number): string | null
/** An add-on, checked: in its one form, or exactly what is wrong with it (shape, then each field, then where it sits). */
export declare function checkAddon(raw: unknown): { addon: Addon } | { error: string }
/** A clip, checked: Clawd's poses (no sprite), or pictures in the grid of the bot's own sprite. */
export declare function checkClip(raw: unknown, sprite: Sprite | undefined): { clip: Clip } | { error: string }
/** A habit, checked. `hasOwnClip` says whether a `play` step may name "own". */
export declare function checkHabit(raw: unknown, options: { hasOwnClip: boolean }): { habit: Habit } | { error: string }
/** A move, checked against the bot that keeps it (its clip is pictures when that bot is drawn from its own sprite). `id` is kept only if given. */
export declare function checkMove(raw: unknown, profile: Pick<Profile, 'avatar' | 'sprite'>): { move: Omit<Move, 'id'> & { id?: string } } | { error: string }
/** A move designed from the person's words, checked: the move it would be, for which bot, and whether it is new. Nothing changes yet. */
export declare function designMove(config: Config, spec: unknown): { move: Move; profileId: string; isNew: boolean } | { error: string }
/** Keeps a designed move with its bot. */
export declare function adoptMove(config: Config, profileId: string, move: Move): Result
/** An add-on designed from the person's words, checked. Only Clawd wears add-ons. Nothing changes yet. */
export declare function designAddon(config: Config, spec: unknown): { addon: Addon; profileId: string; isNew: boolean } | { error: string }
/** Keeps a designed add-on with its bot, and puts it on in its slot. */
export declare function adoptAddon(config: Config, profileId: string, addon: Addon): Result
/** The look of a bot, ready to draw, with the full art of what Clawd wears. */
export declare function lookFor(profile: Profile, builtinAddons: readonly Addon[]): Look
