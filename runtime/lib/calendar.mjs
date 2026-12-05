// The owner's calendar: the private iCal link they paste, the reading of it, today's events, and the moment each meeting's
// heads-up is due.
//
// The link opens the whole calendar, so it is a secret: it lives only in the encrypted store (`calendar-link`), is handed to the fetch
// and nowhere else, and is never kept on this object, logged, put in an error message, a status or the undo journal. A fetch that
// fails leaves one quiet line ("Couldn't read your calendar") and nothing about why: the reason could carry the address.

import { request } from 'node:https'
import { parseIcal } from './ical.mjs'

const fail = (status, error) => Object.assign(new Error(error), { status })

export const LINK_MAX = 2000
export const REFRESH_MS = 15 * 60 * 1000
export const FETCH_MS = 15 * 1000
export const MAX_BYTES = 2 * 1024 * 1024
const MAX_REDIRECTS = 3
const DAY = 24 * 60 * 60 * 1000
// A heads-up that is later than this (the PC was asleep or the bot was off at its time) is not given at all.
export const GRACE_MS = 60 * 1000
export const COULDNT_READ = "Couldn't read your calendar"
// Said when the parser stopped before the end (see WORK_BUDGET in ical.mjs): what it read is still used.
// Said when the parser met something unexpected part way: what it had read is still used.
export const PART_READ = "Couldn't read all of your calendar."
export const TOO_BIG = 'Your calendar is too big to read all of it.'

const UNREADABLE = 'The calendar could not be read.'

/** Reads one https address: at most 15 seconds in all, 2 MB, redirects only to https. Fails with a plain message that never holds the address. */
export const httpsGet = async (link, { timeoutMs = FETCH_MS, maxBytes = MAX_BYTES } = {}) => {
  const signal = AbortSignal.timeout(timeoutMs)
  let url
  try {
    url = new URL(link)
  } catch {
    throw new Error(UNREADABLE)
  }
  for (let hops = 0; hops <= MAX_REDIRECTS; hops += 1) {
    if (url.protocol !== 'https:') throw new Error(UNREADABLE)
    const answer = await new Promise((resolve, reject) => {
      const done = (error, value) => (error ? reject(new Error(UNREADABLE)) : resolve(value))
      let req
      try {
        req = request(url, { method: 'GET', signal, headers: { accept: 'text/calendar, text/plain;q=0.5, */*;q=0.1', 'user-agent': 'MiniBot' } }, res => {
          const status = res.statusCode ?? 0
          if (status >= 300 && status < 400 && res.headers.location) {
            res.resume()
            done(null, { next: String(res.headers.location) })
            return
          }
          if (status !== 200 || Number(res.headers['content-length'] ?? 0) > maxBytes) {
            res.destroy()
            done(new Error())
            return
          }
          const chunks = []
          let size = 0
          res.on('data', chunk => {
            size += chunk.length
            if (size > maxBytes) {
              res.destroy()
              done(new Error())
              return
            }
            chunks.push(chunk)
          })
          res.on('end', () => done(null, { body: Buffer.concat(chunks).toString('utf8') }))
          res.on('error', () => done(new Error()))
          res.on('aborted', () => done(new Error()))
        })
      } catch {
        done(new Error())
        return
      }
      req.on('error', () => done(new Error()))
      req.end()
    })
    if (answer.body !== undefined) return answer.body
    try {
      url = new URL(answer.next, url)
    } catch {
      throw new Error(UNREADABLE)
    }
  }
  throw new Error(UNREADABLE)
}

/** The link as it will be kept (trimmed), or a refusal in plain words that never repeats the link. */
const checkLink = raw => {
  const link = typeof raw === 'string' ? raw.trim() : ''
  if (link === '') throw fail(400, 'The calendar link is needed: paste the private iCal address.')
  if (link.length > LINK_MAX) throw fail(400, `The calendar link is too long: ${LINK_MAX} characters at most.`)
  if (!/^https:\/\//i.test(link)) throw fail(400, 'The calendar link must start with https://.')
  let url
  try {
    url = new URL(link)
  } catch {
    throw fail(400, 'That is not a web address.')
  }
  if (/[\s\u0000-\u001f\u007f]/.test(link) || url.protocol !== 'https:' || url.hostname === '') throw fail(400, 'That is not a web address.')
  return link
}

const startOfDay = at => {
  const d = new Date(at)
  d.setHours(0, 0, 0, 0)
  return d.getTime()
}
const startOfNextDay = at => {
  const d = new Date(at)
  return new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1).getTime()
}

export class Calendar {
  #secrets
  #now
  #fetch
  #zone
  #startedAt
  #linked = false
  // Bumped when the link is set or removed, so a read that was under way for the old one is thrown away.
  #generation = 0
  #events = []
  #readAt = 0
  #status = null
  #inflight = null
  // The instances already given a heads-up: id -> when it starts.
  #announced = new Map()

  /** `secrets` is the runtime's own store; `fetch(link)` resolves the calendar's text (https only unless replaced for a check); `zone` is the PC's zone name for floating times (none: the PC's own). */
  constructor({ secrets, now = Date.now, fetch = httpsGet, zone } = {}) {
    this.#secrets = secrets
    this.#now = now
    this.#fetch = fetch
    this.#zone = zone
    this.#startedAt = now()
  }

  /** Whether a link is stored (asked of the store; a store that cannot be reached leaves the last answer as it was). */
  async linked() {
    try {
      this.#linked = await this.#secrets.has('calendar-link')
    } catch {}
    return this.#linked
  }

  /** The last answer of `linked()`, for what must be answered at once. */
  get isLinked() {
    return this.#linked
  }

  /** null, or the one quiet line when the last read failed. */
  get status() {
    return this.#status
  }

  async setLink(raw) {
    const link = checkLink(raw)
    try {
      await this.#secrets.set('calendar-link', link)
    } catch {
      throw fail(500, 'The calendar link could not be stored.')
    }
    this.#reset(true)
    // Read at once, without making the person wait for it.
    void this.refresh()
  }

  async removeLink() {
    try {
      await this.#secrets.remove('calendar-link')
    } catch {
      throw fail(500, 'The calendar link could not be removed.')
    }
    this.#reset(false)
  }

  #reset(linked) {
    this.#generation += 1
    this.#linked = linked
    this.#events = []
    this.#readAt = 0
    this.#status = null
    this.#inflight = null
  }

  /** Reads the calendar now (one read at a time). Never rejects: a failure becomes the quiet status. */
  refresh() {
    if (this.#inflight) return this.#inflight
    const mine = this.#generation
    const run = this.#read(mine).finally(() => {
      if (this.#generation === mine) this.#inflight = null
    })
    this.#inflight = run
    return run
  }

  async #read(mine) {
    let text
    try {
      const link = await this.#secrets.get('calendar-link')
      if (mine !== this.#generation) return
      if (link === null) {
        this.#linked = false
        return
      }
      this.#linked = true
      if (!/^https:\/\//i.test(link)) throw new Error()
      text = await this.#fetch(link)
      if (typeof text !== 'string') throw new Error()
    } catch {
      if (mine === this.#generation) {
        this.#status = COULDNT_READ
        this.#readAt = this.#now()
      }
      return
    }
    if (mine !== this.#generation) return
    const from = startOfDay(this.#now())
    const events = parseIcal(text, { from, to: from + 3 * DAY, zone: this.#zone })
    this.#events = events
    this.#readAt = this.#now()
    this.#status = events.failed === true ? PART_READ : events.truncated === true ? TOO_BIG : null
  }

  /** Called on the runtime's own tick: reads the calendar again once 15 minutes have passed since the last read. */
  tick() {
    if (!this.#linked) return
    if (this.#readAt === 0 || this.#now() - this.#readAt >= REFRESH_MS) void this.refresh()
  }

  /** Today's events (local time), earliest first; none when there is no link. */
  async today() {
    if (!(await this.linked())) return []
    if (this.#readAt === 0) await this.refresh()
    const from = startOfDay(this.#now())
    const to = startOfNextDay(this.#now())
    return this.#events.filter(e => e.start < to && Math.max(e.end, e.start + 1) > from).map(e => ({ ...e }))
  }

  /**
   * The events whose heads-up is due now, each given out once. `minutes` before a timed event (0 is never); none for all-day
   * events, none for an event that has begun, and none whose time came while the PC or the bot was off (a late heads-up is
   * worse than none).
   */
  due(minutes = 10) {
    const lead = Number(minutes)
    if (!(lead > 0)) return []
    const at = this.#now()
    for (const [id, start] of this.#announced) if (start < at - DAY) this.#announced.delete(id)
    const out = []
    for (const event of this.#events) {
      if (event.allDay || event.start <= at || this.#announced.has(event.id)) continue
      const headsUpAt = event.start - lead * 60 * 1000
      if (headsUpAt > at || at - headsUpAt > GRACE_MS || headsUpAt < this.#startedAt) continue
      this.#announced.set(event.id, event.start)
      out.push({ ...event })
    }
    return out.sort((a, b) => a.start - b.start)
  }
}
