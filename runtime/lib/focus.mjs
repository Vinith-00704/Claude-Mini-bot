// Focus mode: for a while, the bot keeps quiet about what can wait. It holds a short, explicit list of things back (see HELD),
// counts them, and when focus ends says how many there were and of what kind. A reminder or a to-do that falls due while focus is
// on is never used up: it stays due and is said once focus is over (the runtime leaves it in its store; see runtime.mjs fireRoutines). It never holds anything that asks the person to decide something:
// a card or notice is held only if its kind is named in HELD, so a kind added later is shown, never hidden by mistake.
//
// Focus lives in memory only. It never survives a restart: a PC that comes back after a crash or a shutdown starts with focus off.
// The idle reactions and the badge are the overlay's; it reads `focus: { on, until }` from the state.

import { focusStartedEntry, focusStoppedEntry } from './undo.mjs'

const fail = (status, error) => Object.assign(new Error(error), { status })

export const MAX_FOCUS_MINUTES = 240
// What focus holds, by kind, and nothing else:
//   say        a "say" routine's reminder
//   todo       a to-do whose time has come
//   heads-up   the card before a meeting (shown after focus only if the meeting is still ahead)
//   briefing   the morning briefing (it waits, and shows after focus if it is still inside its window)
// Trust cards, permission and computer-control questions, previews, setup and offer cards and Mini Hub's notices are not here.
export const HELD = Object.freeze(['say', 'todo', 'heads-up', 'briefing'])
// A pile of held heads-ups never grows without end.
const MAX_HELD_EVENTS = 100
const MINUTES_RULE = `minutes is a whole number from 1 to ${MAX_FOCUS_MINUTES}, or 0 for until you stop it.`
export const FOCUS_OVER = 'That focus time is already over.'
export const FOCUS_OFF = 'Focus is already off.'

export class Focus {
  #now
  #minutes
  #note
  #onEnd
  #on = false
  #until = null
  #count = 0
  #counts = {}
  #keys = new Set()
  #events = []

  /**
   * `minutes()` is the person's usual length (`voice.focusMinutes`); `note` is handed the undo entry of each change; `onEnd({ count,
   * events })` is told when focus ends, by the clock or by Stop, with how many things were held and the heads-up events among them.
   */
  constructor({ now = Date.now, minutes = () => 25, note = () => {}, onEnd = () => {} } = {}) {
    this.#now = now
    this.#minutes = minutes
    this.#note = note
    this.#onEnd = onEnd
  }

  /** Whether focus is on right now (a time that has run out counts as off, before `tick()` has ended it). */
  #active() {
    return this.#on && (this.#until === null || this.#now() < this.#until)
  }

  snapshot() {
    const on = this.#active()
    return { on, until: on ? this.#until : null }
  }

  /** Starts focus (or starts it over, when it is already on). `minutes` 1 to 240; 0 is until stopped; left out is the usual length. */
  start({ minutes } = {}) {
    const length = minutes === undefined || minutes === null ? Number(this.#minutes()) : minutes
    if (typeof length !== 'number' || !Number.isInteger(length) || length < 0 || length > MAX_FOCUS_MINUTES) throw fail(400, MINUTES_RULE)
    this.tick()
    const was = this.snapshot()
    const until = length === 0 ? null : this.#now() + length * 60 * 1000
    // Started over: what was held so far stays held, and undo puts back the time it had.
    this.#on = true
    this.#until = until
    this.#note(focusStartedEntry(was.on ? { until: was.until } : null))
    return this.snapshot()
  }

  /** Puts focus on until `until` (null: until stopped), as undo takes back a Stop. Notes nothing. */
  restore(until) {
    this.tick()
    this.#on = true
    this.#until = until
    return this.snapshot()
  }

  /** Ends focus and says what was held; nothing is noted. Returns whether it was on. */
  end() {
    this.tick()
    if (!this.#on) return false
    this.#finish()
    return true
  }

  /** Stop: ends focus. Asked when it is off, it changes nothing and notes nothing. */
  stop() {
    this.tick()
    if (!this.#on) return this.snapshot()
    const until = this.#until
    this.#finish()
    this.#note(focusStoppedEntry(until))
    return this.snapshot()
  }

  /** Called on the runtime's own tick and before the state is read: ends focus when its time is up. */
  tick() {
    if (this.#on && this.#until !== null && this.#now() >= this.#until) this.#finish()
  }

  #finish() {
    const released = { count: this.#count, counts: this.#counts, events: this.#events }
    this.#on = false
    this.#until = null
    this.#count = 0
    this.#counts = {}
    this.#keys = new Set()
    this.#events = []
    try {
      this.#onEnd(released)
    } catch {}
  }

  /** Whether a thing of this kind is kept back now. Only the kinds in HELD ever are. */
  holds(kind) {
    return this.#active() && HELD.includes(kind)
  }

  /**
   * Keeps a thing back: true when it was held (and counted), false when it is to be shown as usual. `count` is how many things it
   * stands for; `event` is the meeting of a heads-up, kept to be shown if it is still ahead when focus ends. `key` names a thing
   * that stays where it is and is asked about again on every tick (a reminder or a to-do that is due): it is counted once.
   */
  hold(kind, { count = 1, event, key } = {}) {
    if (!this.holds(kind)) return false
    if (key !== undefined) {
      const mark = `${kind}:${key}`
      if (this.#keys.has(mark)) return true
      this.#keys.add(mark)
    }
    this.#count += count
    this.#counts[kind] = (this.#counts[kind] ?? 0) + count
    if (event && this.#events.length < MAX_HELD_EVENTS) this.#events.push(event)
    return true
  }
}
