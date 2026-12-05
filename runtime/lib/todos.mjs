// The to-do list: things the person wants to get done, each with words and, if they like, a time. It lives with the
// companion, kept in one file in the data folder, and only ever holds what the person (or Claude, for them) put there.
// An open item whose time comes round is said once by the bot, through the same slot routines use (see `dueSoon`).
// Every change is noted for undo (undo.mjs) with a label that never holds the to-do's words.

import { randomUUID } from 'node:crypto'
import { readFile, rename, writeFile } from 'node:fs/promises'
import { plainText } from '../../shared/config.mjs'
import { parseWhen } from './routines.mjs'
import { todoAddedEntry, todoDoneEntry, todoRemovedEntry } from './undo.mjs'

const fail = (status, error) => Object.assign(new Error(error), { status })

export const MAX_TODOS = 200
export const MAX_TODO_TEXT = 300
// A time missed by less than this (the PC was waking up) is still said. Older than this it is only listed, never said.
const GRACE_MS = 15 * 60 * 1000
// A ticked-off item stays listed this long (so it can be seen and un-ticked); then it makes room, so a full list of
// finished things never stops a new one.
const DONE_KEEP_MS = 7 * 24 * 60 * 60 * 1000
const ID = /^[0-9a-f]{8}$/

const TEXT_NEEDED = `text is needed: say what the to-do is, 1 to ${MAX_TODO_TEXT} characters.`
const TEXT_LONG = `text is too long: ${MAX_TODO_TEXT} characters at most.`
const TEXT_PLAIN = 'text is plain words on one line: no < or >, no line breaks and no other control characters.'
const DUE_RULE = 'due is one time such as "17:30", "in 20 minutes" or "2026-11-20 17:30": not a repeating one, and not one that has passed.'
const GONE = 'there is no such to-do'

/** The words of a to-do, checked: plain text on one line, 1 to 300 characters. Refused with a sentence naming `text`, never cut. */
export const checkTodoText = raw => {
  const trimmed = typeof raw === 'string' ? raw.trim() : ''
  if (trimmed === '') throw fail(400, TEXT_NEEDED)
  const words = plainText(trimmed, MAX_TODO_TEXT)
  if (words !== null) return words
  // Too long is told apart from not plain: the first check that fails is the one named.
  if (trimmed.replace(/\s+/g, ' ').length > MAX_TODO_TEXT) throw fail(400, TEXT_LONG)
  throw fail(400, TEXT_PLAIN)
}

/** A due time as people write it (the same words as a routine's time), as milliseconds; none given is null. Only one time counts. */
export const parseDue = (raw, now = Date.now()) => {
  if (raw === undefined || raw === null || (typeof raw === 'string' && raw.trim() === '')) return null
  const when = typeof raw === 'string' ? parseWhen(raw, now) : null
  if (!when || typeof when.once !== 'number') throw fail(400, DUE_RULE)
  return when.once
}

const checkDue = raw => {
  if (raw === undefined || raw === null) return null
  if (typeof raw !== 'number' || !Number.isFinite(raw) || raw <= 0) throw fail(400, DUE_RULE)
  return raw
}

export class Todos {
  #file
  #now
  #note
  #items = []
  #chain = Promise.resolve()

  /** `note` is handed the undo entry of each change (the runtime's journal); left out, nothing is noted. */
  constructor({ file, now = Date.now, note = () => {} }) {
    this.#file = file
    this.#now = now
    this.#note = note
  }

  async load() {
    try {
      const stored = JSON.parse(await readFile(this.#file, 'utf8'))
      const at = this.#now()
      const seen = new Set()
      this.#items = []
      for (const raw of Array.isArray(stored) ? stored : []) {
        try {
          const item = this.#read(raw, at)
          if (seen.has(item.id) || this.#items.length >= MAX_TODOS) continue
          seen.add(item.id)
          this.#items.push(item)
        } catch {
          // An entry that is not a to-do (the file was changed by hand) is left out.
        }
      }
      this.#prune(at)
    } catch {
      this.#items = []
    }
  }

  /** One stored or restored to-do, read as strictly as a new one. Throws for one that is not. */
  #read(raw, at) {
    if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) throw fail(400, 'That to-do cannot be put back.')
    const time = value => (value === null || value === undefined ? null : Number.isFinite(value) && value > 0 ? value : Number.NaN)
    const due = time(raw.due)
    const doneAt = time(raw.doneAt)
    if (Number.isNaN(due) || Number.isNaN(doneAt)) throw fail(400, 'That to-do cannot be put back.')
    return {
      id: typeof raw.id === 'string' && ID.test(raw.id) ? raw.id : this.#freshId(),
      text: checkTodoText(raw.text),
      due,
      doneAt,
      createdAt: Number.isFinite(raw.createdAt) && raw.createdAt > 0 ? raw.createdAt : at,
      announced: raw.announced === true,
    }
  }

  #freshId() {
    for (;;) {
      const id = randomUUID().slice(0, 8)
      if (!this.#items.some(t => t.id === id)) return id
    }
  }

  /** Writes the list as it is now. Writes go one after another, each to a temporary file that then takes the place of the real one. */
  #save() {
    const text = JSON.stringify(this.#items, null, 1)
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

  /** Lets go of what was ticked off long ago. Returns whether anything went. */
  #prune(at) {
    const kept = this.#items.filter(t => t.doneAt === null || at - t.doneAt <= DONE_KEEP_MS)
    if (kept.length === this.#items.length) return false
    this.#items = kept
    return true
  }

  #view(t) {
    return { id: t.id, text: t.text, due: t.due, doneAt: t.doneAt, createdAt: t.createdAt }
  }

  #find(id) {
    const found = typeof id === 'string' ? this.#items.find(t => t.id === id) : undefined
    if (!found) throw fail(404, GONE)
    return found
  }

  /** Open ones first (the soonest due first, then the ones with no time, oldest first), then the ticked-off ones, newest first. */
  list() {
    const open = this.#items.filter(t => t.doneAt === null).sort((a, b) => (a.due ?? Infinity) - (b.due ?? Infinity) || a.createdAt - b.createdAt)
    const done = this.#items.filter(t => t.doneAt !== null).sort((a, b) => b.doneAt - a.doneAt)
    return [...open, ...done].map(t => this.#view(t))
  }

  /** How many are still to do. */
  openCount() {
    return this.#items.filter(t => t.doneAt === null).length
  }

  /** Adds one. `due` is a time in milliseconds, or left out. */
  add({ text, due } = {}) {
    const words = checkTodoText(text)
    const when = checkDue(due)
    const at = this.#now()
    this.#prune(at)
    if (this.#items.length >= MAX_TODOS) throw fail(429, `At most ${MAX_TODOS} to-dos. Remove one first.`)
    const item = { id: this.#freshId(), text: words, due: when, doneAt: null, createdAt: at, announced: false }
    this.#items.push(item)
    this.#save()
    this.#note(todoAddedEntry(item))
    return this.#view(item)
  }

  /** Ticks one off. One already ticked off stays as it is, and nothing is noted. */
  done(id) {
    const item = this.#find(id)
    if (item.doneAt !== null) return this.#view(item)
    item.doneAt = this.#now()
    this.#save()
    this.#note(todoDoneEntry(item))
    return this.#view(item)
  }

  /** Takes one out of the list for good (undo can put it back). Returns what was removed. */
  remove(id) {
    const item = this.#find(id)
    this.#items = this.#items.filter(t => t !== item)
    this.#save()
    this.#note(todoRemovedEntry(item))
    return this.#view(item)
  }

  // ---- for undo: these change the list as the note says and note nothing themselves ----

  /** Takes out one that undo is taking back the adding of. Returns whether it was there. */
  discard(id) {
    const before = this.#items.length
    this.#items = this.#items.filter(t => t.id !== id)
    if (this.#items.length === before) return false
    this.#save()
    return true
  }

  /** Un-ticks one. Returns whether it was there. */
  reopen(id) {
    const item = this.#items.find(t => t.id === id)
    if (!item) return false
    if (item.doneAt !== null) {
      item.doneAt = null
      this.#save()
    }
    return true
  }

  /** Puts a removed one back as it was (its id when that is free), read as strictly as a new one and within the same limits. */
  restore(raw) {
    this.#prune(this.#now())
    const item = this.#read(raw, this.#now())
    if (this.#items.some(t => t.id === item.id)) item.id = this.#freshId()
    if (this.#items.length >= MAX_TODOS) throw fail(429, `At most ${MAX_TODOS} to-dos. Remove one first.`)
    this.#items.push(item)
    this.#save()
    return this.#view(item)
  }

  /**
   * The open items whose time has come round, each handed over once only: this remembers (in the file) that it did. One whose time
   * went by more than 15 minutes ago is never handed over, so what was missed while the PC was off stays listed and says nothing.
   * `peek` only looks: nothing is remembered, so the same ones come again (focus mode counts them without using them up). `also`
   * is a set of ids that focus mode held back: they are handed over whatever the time that has gone by since.
   */
  dueSoon(now = this.#now(), { peek = false, also = null } = {}) {
    const hits = this.#items
      .filter(t => t.doneAt === null && t.due !== null && !t.announced && t.due <= now && (now - t.due <= GRACE_MS || also?.has(t.id) === true))
      .sort((a, b) => a.due - b.due)
    if (hits.length === 0) return []
    if (!peek) {
      for (const item of hits) item.announced = true
      this.#save()
    }
    return hits.map(t => this.#view(t))
  }
}
