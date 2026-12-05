// The morning briefing: one card with the date, today's events and the to-dos due today or overdue. It is built here from a template, so
// it uses no model and sends nothing anywhere: its words and data stay on this PC.
//
// It runs on the days and at the time the person chose (`voice.briefing`), at most once for each calendar day (the day is kept in
// `briefing.json`), and only from its time to 90 minutes after it: a PC that starts later than that skips the day. The runtime reads no
// sensors. The card carries `battery: null` and `disk: null` for the bot to fill from its own readings, which it never sends back.

import { readFile, rename, writeFile } from 'node:fs/promises'
import { COULDNT_READ } from './calendar.mjs'

export const WINDOW_MS = 90 * 60 * 1000
// How long the card waits for an answer.
export const BRIEFING_WAIT_MS = 10 * 60 * 1000
// A calendar that could not be read (the network is often not up yet at start-up) is tried again about once a minute for this long
// before the briefing goes ahead without it and says so.
export const CALENDAR_WAIT_MS = 10 * 60 * 1000
const CALENDAR_RETRY_MS = 60 * 1000
export const CALENDAR_UNREAD = "I couldn't read your calendar this morning."
const SHOWN = 4
const WORDS_MAX = 40
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']
const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

const pad = n => String(n).padStart(2, '0')
/** The local calendar day of a moment, as 2026-12-05. */
export const dayKey = at => {
  const d = new Date(at)
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
}
const startOfNextDay = at => {
  const d = new Date(at)
  return new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1).getTime()
}
const clock = at => {
  const d = new Date(at)
  return `${pad(d.getHours())}:${pad(d.getMinutes())}`
}
// Control characters and the invisible ones that can hide or reorder text.
const unsafe = code => code < 32 || (code >= 127 && code <= 159) || (code >= 0x200b && code <= 0x200f) || (code >= 0x2028 && code <= 0x202e) || (code >= 0x2060 && code <= 0x206f) || code === 0xfeff
/** What an invite or a to-do says, made safe to print on one line. */
const oneLine = (text, max) => {
  const line = [...String(text ?? '')].map(c => (unsafe(c.codePointAt(0)) ? ' ' : c)).join('').replace(/\s+/g, ' ').trim()
  return line.length > max ? `${line.slice(0, max - 1)}\u2026` : line
}
const list = (lines, label) => (lines.length > SHOWN ? [...lines.slice(0, SHOWN), `and ${lines.length - SHOWN} more ${label}`] : lines)

export class Briefing {
  #now
  #config
  #todos
  #calendar
  #file
  #ready
  #last = null
  #busy = false
  // The calendar wait for one day's briefing: which day, since when, and when it was last tried.
  #wait = null
  #chain = Promise.resolve()

  /**
   * `config()` is the settings as they stand now. `ready()` says whether this is a moment to show it (the bot is on the screen, focus is
   * off); asked before and again after the calendar is read, and the day is used up only when the card is handed out.
   */
  constructor({ now = Date.now, config, todos, calendar, file, ready = () => true }) {
    this.#now = now
    this.#config = config
    this.#todos = todos
    this.#calendar = calendar
    this.#file = file
    this.#ready = ready
  }

  async load() {
    try {
      const stored = JSON.parse(await readFile(this.#file, 'utf8'))
      this.#last = typeof stored?.date === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(stored.date) ? stored.date : null
    } catch {
      this.#last = null
    }
  }

  #save() {
    const text = JSON.stringify({ date: this.#last })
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

  /**
   * The day whose briefing is due at this moment, or null: the day (today, or yesterday for a time late in the evening) whose chosen time
   * is no more than 90 minutes ago, that is a day the person chose, and that has not had its briefing yet. `{ key, end }`: the day, and when its window closes.
   */
  #dueDay(at) {
    const { days, time } = this.#config().voice.briefing
    if (days !== 'daily' && days !== 'weekdays') return null
    const [h, m] = time.split(':').map(Number)
    for (const back of [0, 1]) {
      const day = new Date(at)
      day.setDate(day.getDate() - back)
      const start = new Date(day.getFullYear(), day.getMonth(), day.getDate(), h, m).getTime()
      if (at < start || at > start + WINDOW_MS) continue
      const weekday = new Date(start).getDay()
      if (days === 'weekdays' && (weekday === 0 || weekday === 6)) continue
      const key = dayKey(start)
      if (key === this.#last) continue
      return { key, end: start + WINDOW_MS }
    }
    return null
  }

  /**
   * The briefing card to put up now (`{ kind, text, options, waitMs, preview }`), or null when it is not due: not a chosen day, outside
   * the 90 minutes, already given for that day, or not a moment to show it. Handing the card out uses the day up.
   */
  async due() {
    if (this.#busy || this.#dueDay(this.#now()) === null || !this.#ready()) return null
    this.#busy = true
    try {
      let events = await this.#events()
      // A calendar that could not be read waits a little (and is tried again) inside the window; past that the card says it could not read it.
      if (this.#calendar.isLinked && this.#calendar.status === COULDNT_READ) {
        const day = this.#dueDay(this.#now())
        const t = this.#now()
        if (day === null) return null
        if (this.#wait?.key !== day.key) {
          this.#wait = { key: day.key, from: t, tried: t }
          return null
        }
        if (t - this.#wait.from < CALENDAR_WAIT_MS && t < day.end - 2 * CALENDAR_RETRY_MS) {
          if (t - this.#wait.tried < CALENDAR_RETRY_MS) return null
          this.#wait.tried = t
          await this.#calendar.refresh()
          events = await this.#events()
          if (this.#calendar.status === COULDNT_READ && this.#now() - this.#wait.from < CALENDAR_WAIT_MS) return null
        }
      }
      // The calendar read may have taken a while: ask again, with the clock as it is now.
      const at = this.#now()
      const day = this.#dueDay(at)
      if (day === null || !this.#ready()) return null
      this.#last = day.key
      this.#wait = null
      this.#save()
      return this.#card(at, events)
    } finally {
      this.#busy = false
    }
  }

  async #events() {
    try {
      return await this.#calendar.today()
    } catch {
      return []
    }
  }

  #card(at, calendarEvents) {
    const end = startOfNextDay(at)
    const events = calendarEvents.map(e => ({ start: e.start, title: oneLine(e.title, 120) || 'An event', allDay: e.allDay === true }))
    const open = this.#todos
      .list()
      .filter(t => t.doneAt === null && t.due !== null && t.due < end)
      .map(t => ({ text: oneLine(t.text, 300), due: t.due, overdue: t.due < at }))
    const d = new Date(at)
    const date = `${WEEKDAYS[d.getDay()]} ${d.getDate()} ${MONTHS[d.getMonth()]}`
    const lines = [`Good morning. It's ${date}.`]
    // No link: no calendar line. A link whose latest read failed (or came only in part): says so, never "nothing on". Only a read that worked and found nothing says that.
    const calendar = !this.#calendar.isLinked ? 'none' : this.#calendar.status === null ? 'ok' : 'unread'
    if (calendar === 'unread') lines.push(CALENDAR_UNREAD)
    else if (calendar === 'ok') {
      const eventLines = events.map(e => (e.allDay ? `${oneLine(e.title, WORDS_MAX)} (all day)` : `${clock(e.start)} ${oneLine(e.title, WORDS_MAX)}`))
      lines.push(eventLines.length === 0 ? 'Nothing on your calendar today.' : `Today: ${list(eventLines, 'events').join('; ')}`)
    }
    lines.push(open.length === 0 ? 'No to-dos are due today.' : `To do: ${list(open.map(t => `${oneLine(t.text, WORDS_MAX)}${t.overdue ? ' (overdue)' : ''}`), 'to-dos').join('; ')}`)
    return {
      kind: 'briefing',
      text: lines.join('\n'),
      options: [{ id: 'ok', label: 'OK', primary: true }, { id: 'dismiss', label: 'Dismiss' }],
      waitMs: BRIEFING_WAIT_MS,
      // `battery` and `disk` stay null: the bot fills them from its own readings and never posts them back.
      preview: { date: dayKey(at), calendar, events: calendar === 'unread' ? [] : events, todos: open, overdueCount: open.filter(t => t.overdue).length, battery: null, disk: null, say: this.#config().voice.briefingSay },
    }
  }
}
