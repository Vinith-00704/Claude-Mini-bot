// Undo for Mini's own changes: a small journal of the last few, each with the change that takes it back. The journal is kept
// on disk, so it survives a restart. It never holds a secret: only settings the person can see, the look of the bot,
// reminders and to-dos.
//
// Undo never loosens a gate. A change to what Mini or Claude is allowed to do (the session's permissions, computer control,
// the shortcuts, Quick chat, voice ID, anything the person allowed for good) is never given an inverse: it is noted as
// something undo cannot take back, so that "undo" says so instead of quietly undoing something older. A recorded inverse is
// applied through the same checks as any change (`applyOp`), and only a few kinds of change can be an inverse at all.

import { createHash, randomBytes } from 'node:crypto'
import { readFile, rename, writeFile } from 'node:fs/promises'
import { activeProfile, adoptAddon, adoptMove, applyOp, sameChoices } from '../../shared/config.mjs'

export const MAX_UNDO = 10
const MAX_LABEL = 90

/** What undo says when the newest thing is a change it will not take back. */
export const CANNOT_UNDO = "I can't undo changes to permissions, computer control or listening."
/** What undo says about a removed routine that gives Claude a prompt: only the person's own yes brings one back. */
export const ASK_AGAIN = 'Add the routine again; I need your yes for that.'
export const NOTHING_TO_UNDO = 'There is nothing to undo.'
const GONE = "That can't be undone any more."
/** What undo says when the bot it would change is no longer as the change left it: it never destroys work it did not note. */
export const BOT_CHANGED = "That bot has changed since, so I can't undo that safely."

const isRec = value => typeof value === 'object' && value !== null && !Array.isArray(value)
const rec = value => (isRec(value) ? value : {})
const clone = value => (value === undefined ? undefined : JSON.parse(JSON.stringify(value)))
const cut = (text, max) => (text.length > max ? `${text.slice(0, max - 1)}…` : text)
const clean = text => cut(String(text).replace(/\s+/g, ' ').replace(/\.$/, '').trim(), MAX_LABEL)

export class Undo {
  #file
  #now
  #items = []
  #chain = Promise.resolve()

  constructor({ file, now = Date.now }) {
    this.#file = file
    this.#now = now
  }

  async load() {
    try {
      const stored = JSON.parse(await readFile(this.#file, 'utf8'))
      this.#items = (Array.isArray(stored) ? stored : [])
        .filter(item => isRec(item) && typeof item.id === 'string' && typeof item.label === 'string' && typeof item.kind === 'string' && (item.inverse === null || isRec(item.inverse)))
        .map(item => ({ id: item.id, label: cut(item.label, MAX_LABEL), kind: item.kind, inverse: item.inverse, at: Number.isFinite(item.at) ? item.at : 0 }))
        .slice(-MAX_UNDO)
    } catch {
      this.#items = []
    }
  }

  /** Writes the journal as it is now. Writes go one after another, each to a temporary file that then takes the place of the real one. */
  #save() {
    const text = JSON.stringify(this.#items)
    const temp = `${this.#file}.${process.pid}.tmp`
    this.#chain = this.#chain
      .then(() => writeFile(temp, text))
      .then(() => rename(temp, this.#file))
      .catch(() => {})
  }

  /** Resolves when everything asked to be written has been. */
  settled() {
    return this.#chain
  }

  /** `kind` says who takes it back; `inverse` is what it takes (null for a change that cannot be taken back). The oldest beyond ten go. */
  record({ label, inverse, kind }) {
    if (typeof label !== 'string' || label.trim() === '' || typeof kind !== 'string' || !(inverse === null || isRec(inverse))) return
    this.#items.push({ id: randomBytes(4).toString('hex'), label: cut(label.trim(), MAX_LABEL), kind, inverse, at: this.#now() })
    if (this.#items.length > MAX_UNDO) this.#items = this.#items.slice(-MAX_UNDO)
    this.#save()
  }

  /** Newest first. `undoable` is false for a note of something undo will not take back (it has no inverse). */
  list() {
    return [...this.#items].reverse().map(({ id, label, at, inverse }) => ({ id, label, at, undoable: inverse !== null }))
  }

  /** Takes the newest out of the journal and hands it over, or null when there is none. */
  pop() {
    const item = this.#items.pop()
    if (!item) return null
    this.#save()
    return { id: item.id, label: item.label, kind: item.kind, inverse: item.inverse }
  }
}

// ---- which settings may be undone ----

// The settings that can be given back. Everything else is either a gate or not undone.
const PLAIN_SETTINGS = ['display', 'sound', 'status', 'live', 'notifications']
const HARMLESS_VOICE = ['headsUpMinutes', 'headsUpSay', 'briefing', 'briefingSay', 'focusMinutes']
const SETTING_WORDS = {
  display: 'the display',
  sound: 'sound',
  status: 'the PC status',
  live: 'live talking',
  notifications: 'notifications',
}
const VOICE_WORDS = { headsUpMinutes: 'the heads-up', headsUpSay: 'the heads-up', briefing: 'the briefing', briefingSay: 'the briefing', focusMinutes: 'the focus length' }
/**
 * Whether a settings patch touches what Mini or Claude is allowed to do, what the microphone may hear or what leaves the PC, or a
 * safety switch: the session's permissions, computer control, the shortcuts, startup (what starts the companion, and when it stops),
 * Quick chat, "I use headphones", voice ID, the music settings, what makes the bot listen or talk (live.followUp, live.review, live.speak) and the notices
 * about access (notifications.enabled, notifications.onAccessChange). Only the voice's name and speed in `live` are left to undo.
 */
const touchesAGate = patch =>
  'hotkey' in patch || 'computer' in patch || 'startup' in patch || 'permissions' in rec(patch.assistant) || 'session' in rec(patch.assistant) ||
  'quickChat' in rec(patch.voice) || 'headphones' in rec(patch.voice) || 'voiceId' in rec(patch.voice) || 'music' in patch ||
  'followUp' in rec(patch.live) || 'review' in rec(patch.live) || 'speak' in rec(patch.live) ||
  'enabled' in rec(patch.notifications) || 'onAccessChange' in rec(patch.notifications)

/** The part of a settings patch that undo can give back. */
const harmlessPart = patch => {
  const part = {}
  for (const key of PLAIN_SETTINGS) if (isRec(patch[key])) part[key] = patch[key]
  const voice = Object.fromEntries(Object.entries(rec(patch.voice)).filter(([key]) => HARMLESS_VOICE.includes(key)))
  if (Object.keys(voice).length > 0) part.voice = voice
  return part
}

/** Whether a settings patch is nothing but what undo can give back (checked again when an inverse is applied). */
const isHarmless = patch =>
  isRec(patch) && !touchesAGate(patch) && Object.entries(patch).every(([key, value]) => (key === 'voice' ? isRec(value) && Object.keys(value).every(k => HARMLESS_VOICE.includes(k)) : PLAIN_SETTINGS.includes(key) && isRec(value)))

/** The values a patch replaces, in the shape of the patch: patching with them puts things back. */
const previousOf = (patch, current) => {
  const out = {}
  for (const [key, value] of Object.entries(patch)) {
    const was = rec(current)[key]
    if (isRec(value) && isRec(was)) out[key] = previousOf(value, was)
    else if (was !== undefined) out[key] = clone(was)
  }
  return out
}

/** The patch that puts a bot's own settings back, for one that changed `patch` of it. */
const previousOfProfile = (patch, profile) => {
  const out = {}
  if ('name' in patch) out.name = profile.name
  // The art and the character go together: taking the art away changes the character.
  if ('avatar' in patch || 'sprite' in patch) out.avatar = profile.avatar
  if ('sprite' in patch) out.sprite = clone(profile.sprite) ?? null
  if ('position' in patch) out.position = clone(profile.position)
  for (const key of ['appearance', 'animation', 'panel', 'personality', 'play']) {
    if (isRec(patch[key])) out[key] = previousOf(patch[key], profile[key])
  }
  if (isRec(patch.wearing)) out.wearing = Object.fromEntries(Object.keys(patch.wearing).map(slot => [slot, profile.wearing[slot] ?? null]))
  return out
}

const byId = (a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0)
const canonical = value => (Array.isArray(value) ? value.map(canonical) : isRec(value) ? Object.fromEntries(Object.keys(value).sort().map(key => [key, canonical(value[key])])) : value)

/**
 * A short fingerprint of what a bot is, to know that it is still as a change left it. Where the bot sits and how big its panel is
 * are left out (dragging it is not work), and so is the order of its moves, add-ons and switched-off moves (taking a change back
 * can put them in another order).
 */
export const fingerprint = profile => {
  if (!isRec(profile)) return null
  const { position: _position, panel: _panel, ...rest } = profile
  const view = { ...rest, moves: [...(rest.moves ?? [])].sort(byId), addons: [...(rest.addons ?? [])].sort(byId), play: { ...rest.play, off: [...(rest.play?.off ?? [])].sort() } }
  return createHash('sha256').update(JSON.stringify(canonical(view))).digest('hex').slice(0, 24)
}

/**
 * The notes for the to-do list. Their labels never hold the to-do's words (what undo says back may be passed on to Gemini, and a
 * to-do's text never goes to Google); the inverse of a removal does, kept on this PC only.
 */
export const todoAddedEntry = todo => ({ label: 'Added a to-do', kind: 'todo', inverse: { remove: todo.id } })
export const todoDoneEntry = todo => ({ label: 'Ticked off a to-do', kind: 'todo', inverse: { reopen: todo.id } })
export const todoRemovedEntry = raw => ({
  label: 'Removed a to-do',
  kind: 'todo',
  inverse: { add: { id: raw.id, text: raw.text, due: raw.due, doneAt: raw.doneAt, createdAt: raw.createdAt, announced: raw.announced === true } },
})

/**
 * The notes for the calendar link. The link opens the person's whole calendar, so the journal never holds it, or any part of it, or
 * where it points: the label says only that it was set or removed. Undoing "set" removes the link; undoing "removed" is refused (the
 * person pastes it again), because bringing it back would mean keeping it here.
 */
export const calendarLinkSetEntry = () => ({ label: 'Set the calendar link', kind: 'calendar-link', inverse: { remove: true } })
export const calendarLinkRemovedEntry = () => ({ label: 'Removed the calendar link', kind: 'calendar-link', inverse: { refuse: true } })
/** What undo says about a removed calendar link. */
export const PASTE_AGAIN = "I can't bring the calendar link back. Paste it again."

/**
 * The notes for focus mode. Starting it is taken back by stopping it (or, when it was started over, by putting back the time it had);
 * stopping it is taken back by starting it again for the time that was left, only while that time is still ahead. They hold only times.
 */
export const focusStartedEntry = before => ({ label: 'Started focus mode', kind: 'focus', inverse: before ? { start: { until: before.until } } : { stop: true } })
export const focusStoppedEntry = until => ({ label: 'Ended focus mode', kind: 'focus', inverse: { start: { until } } })

/** A note that something happened which undo will not take back. It holds nothing. */
export const cannotUndoEntry = () => ({ label: 'A change to permissions or controls', kind: 'blocked', inverse: null })

/**
 * What to write in the journal for a change that was just accepted: `{ label, kind, inverse }`, or null when there is nothing to
 * note. `before` and `after` are the configuration either side of it; `message` is what the change said about itself.
 */
export const entryFor = (before, op, after, message) => {
  const o = rec(op)
  if (sameChoices(before, after)) return null
  const profile = activeProfile(before)
  const label = clean(message ?? 'Changed something')
  // What is done to the bot on the screen is taken back on that same bot.
  // The inverse also holds what the bot was when the change was done: undo only goes ahead while the bot is still exactly that.
  const bot = id => ({ bot: id, print: fingerprint(after.profiles.find(p => p.id === id)) })
  const config = inverse => ({ label, kind: 'config', inverse: { profile: profile.id, ...bot(profile.id), ...inverse } })
  switch (o.op) {
    case 'wear':
      return config({ steps: [{ op: 'wear', slot: o.slot, id: profile.wearing[o.slot] ?? null }] })
    case 'switch-move': {
      const own = profile.moves.find(m => m.id === o.id)
      return config({ steps: [{ op: 'switch-move', id: o.id, on: own ? own.on : !profile.play.off.includes(o.id) }] })
    }
    case 'delete-move': {
      const move = profile.moves.find(m => m.id === o.id)
      return move ? config({ steps: [{ restore: 'move', move: clone(move) }] }) : null
    }
    case 'delete-addon': {
      const addon = profile.addons.find(a => a.id === o.id)
      return addon ? config({ steps: [{ restore: 'addon', addon: clone(addon), worn: profile.wearing[addon.slot] === addon.id }] }) : null
    }
    case 'update': {
      const id = typeof o.id === 'string' ? o.id : before.activeProfileId
      const target = before.profiles.find(p => p.id === id)
      if (!target) return null
      return { label, kind: 'config', inverse: { profile: profile.id, ...bot(id), steps: [{ op: 'update', id, patch: previousOfProfile(rec(o.patch), target) }] } }
    }
    case 'create':
      return { label, kind: 'config', inverse: { ...bot(after.activeProfileId), steps: [{ op: 'select', id: before.activeProfileId }, { op: 'delete', id: after.activeProfileId }] } }
    case 'select':
      return { label, kind: 'config', inverse: { steps: [{ op: 'select', id: before.activeProfileId }] } }
    case 'rename': {
      const target = before.profiles.find(p => p.id === o.id)
      return target ? { label, kind: 'config', inverse: { ...bot(o.id), steps: [{ op: 'rename', id: o.id, name: target.name }] } } : null
    }
    case 'settings': {
      const patch = rec(o.patch)
      // One that touches a gate is never given an inverse, however harmless the rest of it is.
      if (touchesAGate(patch)) return cannotUndoEntry()
      const part = harmlessPart(patch)
      const groups = [...new Set(Object.entries(part).flatMap(([key, value]) => (key === 'voice' ? Object.keys(value).map(k => VOICE_WORDS[k]) : [SETTING_WORDS[key]])))]
      if (groups.length === 0) return null
      return { label: `Changed ${groups.length > 1 ? `${groups.slice(0, -1).join(', ')} and ${groups.at(-1)}` : groups[0]}`, kind: 'config', inverse: { steps: [{ op: 'settings', patch: previousOf(part, before) }] } }
    }
    default:
      return null
  }
}

const STEP_OPS = ['wear', 'switch-move', 'update', 'select', 'rename', 'delete', 'settings']
const MAX_STEPS = 4

/**
 * Applies a recorded inverse to the configuration, through the same checks as any change: `{ config }` or `{ error }`.
 * Only a few kinds of change are accepted as an inverse, and a settings inverse must hold nothing but what undo may give back,
 * so a journal that was altered on disk cannot be used to loosen anything.
 */
export const applyInverse = (config, inverse) => {
  if (!isRec(inverse) || !Array.isArray(inverse.steps) || inverse.steps.length === 0 || inverse.steps.length > MAX_STEPS) return { error: GONE }
  // Whatever changes a bot's own content is applied only while that bot is exactly as the change left it. Settings and choosing a bot need no such check.
  if (inverse.steps.some(step => isRec(step) && (step.restore !== undefined || ['wear', 'switch-move', 'update', 'rename', 'delete'].includes(step.op)))) {
    const current = config.profiles.find(p => p.id === inverse.bot)
    if (typeof inverse.print !== 'string' || !current || fingerprint(current) !== inverse.print) return { error: BOT_CHANGED }
  }
  const home = config.activeProfileId
  const bound = typeof inverse.profile === 'string' ? inverse.profile : home
  // What was done to the bot on the screen is undone to that same bot: the screen is switched to it and back.
  const steps = bound === home ? inverse.steps : [{ op: 'select', id: bound }, ...inverse.steps, { op: 'select', id: home }]
  let working = config
  for (const step of steps) {
    if (!isRec(step)) return { error: GONE }
    let applied
    if (step.restore === 'move') applied = adoptMove(working, bound, step.move)
    else if (step.restore === 'addon') {
      const slot = rec(step.addon).slot
      const before = rec(working.profiles.find(p => p.id === bound)).wearing?.[slot] ?? null
      applied = adoptAddon(working, bound, step.addon)
      // Bringing an add-on back puts it on; if it was not on before it was deleted, the slot goes back as it is now.
      if (!('error' in applied) && step.worn !== true) applied = applyOp(applied.config, { op: 'wear', slot, id: before })
    } else if (STEP_OPS.includes(step.op) && (step.op !== 'settings' || isHarmless(step.patch))) applied = applyOp(working, step)
    else return { error: GONE }
    if ('error' in applied) return { error: applied.error }
    working = applied.config
  }
  return { config: working }
}

/** The note for a routine that was added: its inverse removes it. */
export const routineAddedEntry = routine => ({
  label: routine.kind === 'say' ? `Added the reminder "${cut(clean(routine.text), 40)}"` : 'Added a routine that asks Claude',
  kind: 'routine',
  inverse: { remove: routine.id },
})

/** The note for a routine that was removed: a reminder is put back as it was; one that gives Claude a prompt is not (undo says to add it again). */
export const routineRemovedEntry = raw =>
  raw.kind === 'say'
    ? { label: `Removed the reminder "${cut(clean(raw.text), 40)}"`, kind: 'routine', inverse: { add: { id: raw.id, kind: 'say', text: raw.text, when: raw.when } } }
    : { label: 'Removed a routine that asks Claude', kind: 'routine', inverse: { refuse: true } }
