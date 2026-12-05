// A small reader for iCalendar (.ics) text: the events of a calendar that fall in a span of time, with their repeats worked out.
// No dependency. What it reads is other people's words (invites), so it only ever hands back plain, cut-down text and never
// throws: a line or an event it cannot read is left out, and the rest still counts.
//
// Covered: single and all-day events, UTC times, `TZID` times, floating times (read in the PC's own zone), `DURATION` and
// `DTEND`, `RRULE` with FREQ daily, weekly (BYDAY), monthly (BYMONTHDAY, BYDAY with a place such as 1MO or -1FR) and yearly,
// INTERVAL, COUNT, UNTIL, `EXDATE`, `RECURRENCE-ID` changes to one instance, and `STATUS:CANCELLED` (left out).
// A time zone name that this PC does not know is read as the PC's own time, quietly.

import { createHash } from 'node:crypto'

export const MAX_TITLE = 200
export const MAX_LOCATION = 200
const MAX_JOIN = 500
const MAX_EVENTS_READ = 5000
const MAX_EVENTS_OUT = 200
const MAX_PER_SERIES = 400
// One parse may do this much work in all (events read, repeats stepped through, instances checked), however the text is built; past it
// the rest is left out and the result says so (`truncated`). It keeps a crafted or huge calendar from holding up the runtime.
export const WORK_BUDGET = 50000
const COUNT_CAP = 100000
const MAX_INTERVAL = 10000
const MAX_RULE_CHARS = 500
const MAX_LIST = 14
const LOOKBACK_DAYS = 400
const NEAR = 15 * 60 * 60 * 1000
const LAST_DAY = Math.round(Date.UTC(9999, 11, 31) / (24 * 60 * 60 * 1000))
const DAY = 24 * 60 * 60 * 1000
const MAX_DESCRIPTION = 20000

// ---- text ----

// Control characters, and the invisible ones that reorder or hide text (bidi marks, zero-width, byte-order mark).
const INVISIBLE = /[\u0000-\u001f\u007f-\u009f\u200b-\u200f\u202a-\u202e\u2060-\u2064\u2066-\u2069\ufeff]/g

/** Other people's words, made safe to show: no control or invisible characters, one line, cut to `max` characters. */
export const cleanText = (raw, max) => {
  if (typeof raw !== 'string') return ''
  const line = raw.replace(INVISIBLE, ' ').replace(/\s+/g, ' ').trim()
  return Array.from(line).slice(0, max).join('').trim()
}

const unescapeText = value => value.replace(/\\([nN,;\\])/g, (_m, c) => (c === 'n' || c === 'N' ? '\n' : c))

// ---- join links ----

/** Whether an address is one the bot may open for a meeting: https on a Meet, Zoom or Teams host, nothing else. */
export const isJoinUrl = raw => {
  if (typeof raw !== 'string' || raw.length > MAX_JOIN) return false
  let url
  try {
    url = new URL(raw)
  } catch {
    return false
  }
  if (url.protocol !== 'https:' || url.username !== '' || url.password !== '' || url.port !== '') return false
  const host = url.hostname.toLowerCase()
  return host === 'meet.google.com' || host === 'teams.microsoft.com' || host === 'teams.live.com' || host === 'zoom.us' || host === 'zoom.com' || host.endsWith('.zoom.us') || host.endsWith('.zoom.com')
}

/** The first https link in some text that is a join link, or undefined. */
const findJoinUrl = text => {
  if (typeof text !== 'string' || text === '') return undefined
  for (const match of text.matchAll(/https:\/\/[^\s<>"'\\^`{}|]+/gi)) {
    const candidate = match[0].replace(/&amp;/gi, '&').replace(/[.,;:!?)\]]+$/, '')
    if (isJoinUrl(candidate)) return new URL(candidate).href
  }
  return undefined
}

// ---- dates and zones ----

const dayNumber = (y, m, d) => Math.round(Date.UTC(y, m - 1, d) / DAY)
const fromDayNumber = n => {
  const date = new Date(n * DAY)
  return { y: date.getUTCFullYear(), m: date.getUTCMonth() + 1, d: date.getUTCDate() }
}
const weekdayOf = n => (((n + 4) % 7) + 7) % 7
const monthLength = (y, m) => new Date(Date.UTC(y, m, 0)).getUTCDate()

/** Takes one unit of this parse's work; false (and the parse is marked cut short) once the budget is gone. */
const spend = (ctx, units = 1) => {
  if (ctx.left < units) {
    ctx.left = 0
    ctx.truncated = true
    return false
  }
  ctx.left -= units
  return true
}

// What the PC said about each zone name seen: a handle { format, offsets } or null (unknown). A converter holds its handle itself, so
// nothing a later lookup does can take it away. The table is only emptied between parses (see parseIcal), never during one.
const zoneTable = new Map()
const MAX_ZONE_TABLE = 3000
// One parse asks the PC about this many names it has not seen; the rest are read as the PC's own time (quietly).
const MAX_NEW_ZONES = 200
// A zone's offset only changes on a quarter-hour of UTC, so it is looked up once for each quarter-hour (the formatter is the slow part).
const QUARTER = 15 * 60 * 1000

const makeZone = timeZone => ({
  format: new Intl.DateTimeFormat('en-US', { timeZone, hourCycle: 'h23', year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', second: 'numeric' }),
  offsets: new Map(),
})

/** The zone for a name (as written, or by its last two parts) if this PC knows it, else null. A name not seen before costs units. */
const knownZone = (name, ctx) => {
  if (typeof name !== 'string' || name === '' || name.length > 80) return null
  if (zoneTable.has(name)) return zoneTable.get(name)
  // A name never seen before costs the most: the PC has to be asked whether it knows it.
  if (ctx.newZones >= MAX_NEW_ZONES || !spend(ctx, 8)) return null
  ctx.newZones += 1
  for (const tryName of new Set([name, name.split('/').slice(-2).join('/')])) {
    try {
      const zone = zoneTable.get(tryName) ?? makeZone(tryName)
      zoneTable.set(tryName, zone)
      zoneTable.set(name, zone)
      return zone
    } catch {}
  }
  zoneTable.set(name, null)
  return null
}

const offsetAt = (zone, utcMs) => {
  const bucket = Math.floor(utcMs / QUARTER)
  const cached = zone.offsets.get(bucket)
  if (cached !== undefined) return cached
  const parts = {}
  for (const { type, value } of zone.format.formatToParts(new Date(utcMs))) parts[type] = Number(value)
  const wall = Date.UTC(parts.year, parts.month - 1, parts.day, parts.hour % 24, parts.minute, parts.second)
  const offset = wall - Math.floor(utcMs / 1000) * 1000
  if (zone.offsets.size > 20000) zone.offsets.clear()
  zone.offsets.set(bucket, offset)
  return offset
}

/** A converter from a day number and a wall time to milliseconds: in UTC, in a zone (from `knownZone`), or (null) in the PC's own zone. */
const converterFor = zone => {
  if (zone === 'utc') return (day, h, mi, s) => day * DAY + ((h * 60 + mi) * 60 + s) * 1000
  if (zone === null) {
    return (day, h, mi, s) => {
      const { y, m, d } = fromDayNumber(day)
      return new Date(y, m - 1, d, h, mi, s).getTime()
    }
  }
  return (day, h, mi, s) => {
    const guess = day * DAY + ((h * 60 + mi) * 60 + s) * 1000
    const first = guess - offsetAt(zone, guess)
    return guess - offsetAt(zone, first)
  }
}

const VALUE_TIME = /^(\d{4})(\d{2})(\d{2})(?:T(\d{2})(\d{2})(\d{2})?)?(Z)?$/i

/** `20261205` or `20261205T090000[Z]` as { day, h, mi, s, utc, dateOnly }, or null when it is not a real date. */
const readTime = raw => {
  const found = VALUE_TIME.exec(String(raw).trim())
  if (!found) return null
  const [y, m, d] = [Number(found[1]), Number(found[2]), Number(found[3])]
  if (m < 1 || m > 12 || d < 1 || d > monthLength(y, m)) return null
  const dateOnly = found[4] === undefined
  const [h, mi, s] = dateOnly ? [0, 0, 0] : [Number(found[4]), Number(found[5]), Number(found[6] ?? 0)]
  if (h > 24 || mi > 59 || s > 60) return null
  return { day: dayNumber(y, m, d), h: h % 24, mi, s: Math.min(s, 59), utc: found[7] !== undefined, dateOnly }
}

const readDuration = raw => {
  const found = /^([+-])?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$/i.exec(String(raw).trim())
  if (!found) return null
  const [, sign, w, d, h, m, s] = found
  const ms = (((Number(w ?? 0) * 7 + Number(d ?? 0)) * 24 + Number(h ?? 0)) * 60 + Number(m ?? 0)) * 60000 + Number(s ?? 0) * 1000
  return sign === '-' ? -ms : ms
}

// ---- lines ----

/** One content line as { name, params, value }: `DTSTART;TZID=Europe/Paris:20261205T090000`. */
const readLine = line => {
  let i = 0
  while (i < line.length && line[i] !== ';' && line[i] !== ':') i += 1
  if (i >= line.length) return null
  const name = line.slice(0, i).toUpperCase()
  const params = {}
  while (line[i] === ';') {
    i += 1
    const eq = line.indexOf('=', i)
    if (eq < 0) return null
    const key = line.slice(i, eq).toUpperCase()
    i = eq + 1
    let value = ''
    if (line[i] === '"') {
      const close = line.indexOf('"', i + 1)
      if (close < 0) return null
      value = line.slice(i + 1, close)
      i = close + 1
    } else {
      const from = i
      while (i < line.length && line[i] !== ';' && line[i] !== ':') i += 1
      value = line.slice(from, i)
    }
    params[key] = value
  }
  if (line[i] !== ':') return null
  return { name, params, value: line.slice(i + 1) }
}

const WEEKDAYS = { SU: 0, MO: 1, TU: 2, WE: 3, TH: 4, FR: 5, SA: 6 }

const readRule = raw => {
  const rule = {}
  for (const part of String(raw).split(';')) {
    const eq = part.indexOf('=')
    if (eq > 0) rule[part.slice(0, eq).trim().toUpperCase()] = part.slice(eq + 1).trim().toUpperCase()
  }
  return rule
}

const readByDay = raw => {
  const list = []
  for (const item of String(raw ?? '').split(',')) {
    const found = /^([+-]?\d{1,2})?(SU|MO|TU|WE|TH|FR|SA)$/.exec(item.trim())
    if (found) list.push({ n: found[1] === undefined ? 0 : Number(found[1]), wd: WEEKDAYS[found[2]] })
  }
  return list
}

const readInts = (raw, low, high) =>
  String(raw ?? '')
    .split(',')
    .map(Number)
    .filter(n => Number.isInteger(n) && n >= low && n <= high && n !== 0)

// ---- reading events ----

/** The when of a property (DTSTART, DTEND, EXDATE ...): the value's parts and the zone it is read in. */
const whenOf = (prop, ctx) => {
  const time = readTime(prop.value)
  if (!time) return null
  const allDay = time.dateOnly || String(prop.params.VALUE ?? '').toUpperCase() === 'DATE'
  const zone = time.utc ? 'utc' : knownZone(prop.params.TZID, ctx) ?? ctx.floating
  return { ...time, allDay, zone, convert: converterFor(allDay ? ctx.floating : zone) }
}

/**
 * A repeat rule checked once: null (no rule, or no frequency), 'drop' (not worth expanding: too long, a bad INTERVAL or COUNT), or
 * `{ freq, interval, count, byDay, monthDays, wkst, until }`. A frequency this reader does not do (hourly and the like) gives
 * `freq: null`: the first instance only.
 */
const checkRule = raw => {
  if (raw === undefined) return null
  if (String(raw).length > MAX_RULE_CHARS) return 'drop'
  const rule = readRule(raw)
  if (!rule.FREQ) return null
  const whole = (value, fallback) => (value === undefined ? fallback : /^\d{1,9}$/.test(value) ? Number(value) : NaN)
  const interval = whole(rule.INTERVAL, 1)
  const count = whole(rule.COUNT, Infinity)
  if (!(interval >= 1 && interval <= MAX_INTERVAL) || !(count >= 1)) return 'drop'
  const freq = ['DAILY', 'WEEKLY', 'MONTHLY', 'YEARLY'].includes(rule.FREQ) ? rule.FREQ : null
  const byDay = []
  for (const item of readByDay(rule.BYDAY)) if (byDay.length < MAX_LIST && !byDay.some(b => b.n === item.n && b.wd === item.wd)) byDay.push(item)
  const monthDays = [...new Set(readInts(rule.BYMONTHDAY, -31, 31))].slice(0, 31)
  return { freq, interval, count: count > COUNT_CAP ? Infinity : count, byDay, monthDays, wkst: WEEKDAYS[rule.WKST] ?? 1, until: rule.UNTIL }
}

/** One VEVENT's properties, from its lines. Null when it cannot be read or the parse has no work left. */
const readEvent = (lines, ctx) => {
  if (!spend(ctx)) return null
  const props = {}
  const exdates = []
  for (const line of lines) {
    const prop = readLine(line)
    if (!prop) continue
    if (prop.name === 'EXDATE') exdates.push(prop)
    else if (!(prop.name in props)) props[prop.name] = prop
  }
  if (!props.DTSTART) return null
  const start = whenOf(props.DTSTART, ctx)
  if (!start) return null
  // Which instance of a series a change or a cancellation is for: by its day (all-day) or its moment.
  let recurrence = null
  if (props['RECURRENCE-ID']) {
    const when = whenOf(props['RECURRENCE-ID'], ctx)
    if (when) recurrence = when.allDay ? { day: when.day } : { ms: when.convert(when.day, when.h, when.mi, when.s) }
  }
  if (String(props.STATUS?.value ?? '').trim().toUpperCase() === 'CANCELLED') return { cancelled: true, uid: cleanText(String(props.UID?.value ?? ''), 100), recurrence }
  const startMs = start.convert(start.day, start.h, start.mi, start.s)

  // How long it lasts: all-day events in whole days, timed ones in milliseconds.
  let span = null
  if (props.DTEND) {
    const end = whenOf(props.DTEND, ctx)
    if (end) span = start.allDay ? { days: Math.max(1, end.day - start.day) } : { ms: Math.max(0, end.convert(end.day, end.h, end.mi, end.s) - startMs) }
  } else if (props.DURATION) {
    const ms = readDuration(props.DURATION.value)
    if (ms !== null) span = start.allDay ? { days: Math.max(1, Math.ceil(ms / DAY)) } : { ms: Math.max(0, ms) }
  }
  if (span === null) span = start.allDay ? { days: 1 } : { ms: 0 }

  const exMs = new Set()
  const exDays = new Set()
  for (const prop of exdates) {
    for (const piece of prop.value.split(',')) {
      if (!spend(ctx)) break
      const when = whenOf({ params: prop.params, value: piece }, ctx)
      if (!when) continue
      if (when.allDay) exDays.add(when.day)
      else exMs.add(when.convert(when.day, when.h, when.mi, when.s))
    }
  }

  const description = unescapeText(String(props.DESCRIPTION?.value ?? '').slice(0, MAX_DESCRIPTION))
  const location = unescapeText(String(props.LOCATION?.value ?? '').slice(0, MAX_DESCRIPTION))
  const joinUrl = findJoinUrl(location) ?? findJoinUrl(String(props['X-GOOGLE-CONFERENCE']?.value ?? '')) ?? findJoinUrl(description)
  return {
    uid: cleanText(String(props.UID?.value ?? ''), 100),
    title: cleanText(unescapeText(String(props.SUMMARY?.value ?? '')), MAX_TITLE) || 'No title',
    location: cleanText(location, MAX_LOCATION),
    joinUrl,
    start,
    startMs,
    span,
    rule: checkRule(props.RRULE?.value),
    exMs,
    exDays,
    recurrence,
  }
}

const monthIndex = day => {
  const { y, m } = fromDayNumber(day)
  return y * 12 + (m - 1)
}

/** The days of one month a monthly rule falls on, in order. */
const monthlyDays = (plan, y, m, fallbackDay) => {
  const length = monthLength(y, m)
  const days = new Set()
  if (plan.byDay.length > 0) {
    const firstOfMonth = dayNumber(y, m, 1)
    for (const { n, wd } of plan.byDay) {
      const matches = []
      for (let d = 1; d <= length; d += 1) if (weekdayOf(firstOfMonth + d - 1) === wd) matches.push(firstOfMonth + d - 1)
      if (n === 0) matches.forEach(day => days.add(day))
      else {
        const pick = n > 0 ? matches[n - 1] : matches[matches.length + n]
        if (pick !== undefined) days.add(pick)
      }
    }
  } else {
    for (const v of plan.monthDays.length > 0 ? plan.monthDays : [fallbackDay]) {
      const d = v > 0 ? v : length + 1 + v
      if (d >= 1 && d <= length) days.add(dayNumber(y, m, d))
    }
  }
  return [...days].sort((a, b) => a - b)
}

/**
 * The days an event's repeat falls on, in order, from about day `lo` on: `{ base, days }`, where `base` is how many instances come before the
 * first day given (so COUNT is applied to the true number of the instance, from the event's first day), and `days` is a generator (one
 * unit of work for each step it takes). Daily, weekly, monthly and yearly repeats jump straight to `lo`; only a repeat whose instances
 * per period cannot be worked out without looking, and that has a COUNT, is walked from its first day.
 */
const repeat = (first, plan, lo, ctx) => {
  const { interval } = plan
  const counted = plan.count !== Infinity
  const nothing = { base: 0, days: (function* () {})() }
  if (plan.freq === null) return { base: 0, days: (function* () { yield first })() }
  if (plan.freq === 'DAILY') {
    const allowed = new Set(plan.byDay.map(b => b.wd))
    const plain = allowed.size === 0
    const k0 = !plain && counted ? 0 : Math.max(0, Math.ceil((lo - first) / interval))
    return {
      base: plain ? k0 : 0,
      days: (function* () {
        // (A day given costs the caller a unit; a day skipped costs one here, so a filter that never matches still ends.)
        for (let k = k0; ; k += 1) {
          const day = first + k * interval
          if (day > LAST_DAY) return
          if (k === 0 || plain || allowed.has(weekdayOf(day))) yield day
          else if (!spend(ctx)) return
        }
      })(),
    }
  }
  if (plan.freq === 'WEEKLY') {
    const wkst = plan.wkst
    const offsetsOfWeek = [...new Set((plan.byDay.length > 0 ? plan.byDay.map(b => b.wd) : [weekdayOf(first)]).map(wd => (wd - wkst + 7) % 7))].sort((a, b) => a - b)
    const weekStart = first - ((weekdayOf(first) - wkst + 7) % 7)
    const step = 7 * interval
    const firstWeek = offsetsOfWeek.filter(o => weekStart + o > first).length
    const i0 = Math.max(0, Math.floor((lo - weekStart) / step))
    return {
      base: i0 === 0 ? 0 : 1 + firstWeek + (i0 - 1) * offsetsOfWeek.length,
      days: (function* () {
        if (i0 === 0) yield first
        for (let i = i0; spend(ctx); i += 1) {
          for (const offset of offsetsOfWeek) {
            const day = weekStart + i * step + offset
            if (day > LAST_DAY) return
            if (day > first) yield day
          }
        }
      })(),
    }
  }
  if (plan.freq === 'MONTHLY') {
    const { y: y0, m: m0, d: d0 } = fromDayNumber(first)
    const first0 = y0 * 12 + (m0 - 1)
    // The same number of instances in every month (so the ones before can be counted without looking): a day of the month that every
    // month has, or one named place in the month (1st to 4th, or last to 4th from last) for each different weekday.
    const given = plan.monthDays.length > 0 ? plan.monthDays : [d0]
    const regular = plan.byDay.length > 0
      ? plan.byDay.every(b => b.n !== 0 && Math.abs(b.n) <= 4) && new Set(plan.byDay.map(b => b.wd)).size === plan.byDay.length
      : given.every(v => v >= 1 && v <= 28)
    const perMonth = plan.byDay.length > 0 ? plan.byDay.length : new Set(given).size
    const jump = regular || !counted
    const i0 = jump ? Math.max(0, Math.floor((monthIndex(lo) - first0) / interval)) : 0
    const firstMonth = monthlyDays(plan, y0, m0, d0).filter(day => day > first).length
    return {
      base: i0 === 0 || !regular ? 0 : 1 + firstMonth + (i0 - 1) * perMonth,
      days: (function* () {
        if (i0 === 0) yield first
        for (let i = i0; spend(ctx, 1 + plan.byDay.length); i += 1) {
          const total = first0 + i * interval
          const y = Math.floor(total / 12)
          if (y > 9999) return
          for (const day of monthlyDays(plan, y, (total % 12) + 1, d0)) if (day > first) yield day
        }
      })(),
    }
  }
  // YEARLY
  const { y: y0, m: m0, d: d0 } = fromDayNumber(first)
  const regular = !(m0 === 2 && d0 === 29)
  const k0 = regular || !counted ? Math.max(0, Math.ceil((fromDayNumber(Math.min(Math.max(lo, first), LAST_DAY)).y - y0) / interval)) : 0
  return {
    base: regular ? k0 : 0,
    days: (function* () {
      if (k0 === 0) yield first
      for (let k = Math.max(1, k0); ; k += 1) {
        const y = y0 + k * interval
        if (y > 9999) return
        if (d0 <= monthLength(y, m0)) yield dayNumber(y, m0, d0)
        else if (!spend(ctx)) return
      }
    })(),
  }
}

const eventEnd = (event, day, startMs) => {
  if (event.span.days !== undefined) return event.start.convert(day + event.span.days, 0, 0, 0)
  return startMs + event.span.ms
}

/**
 * The events of an iCalendar text that overlap [from, to) in milliseconds, in order of start, each
 * `{ id, title, start, end, allDay, location?, joinUrl? }`. Floating times and all-day dates are read in `zone` (a name such as
 * "Europe/Paris"), or the PC's own zone when none is given or known. Never throws. The work of one parse is capped
 * (`WORK_BUDGET`): when a calendar is too big to be read in full, what was read is returned and the array's `truncated` is true; if
 * anything unexpected goes wrong part way, what was read so far is returned with `truncated` and `failed` both true.
 */
export const parseIcal = (text, { from, to, zone } = {}) => {
  if (zoneTable.size > MAX_ZONE_TABLE) zoneTable.clear()
  const ctx = { left: WORK_BUDGET, truncated: false, failed: false, floating: null, newZones: 0 }
  let out = []
  try {
    if (typeof text !== 'string' || !Number.isFinite(from) || !Number.isFinite(to) || to <= from) return out
    ctx.floating = knownZone(zone, ctx)
    const lines = text.replace(/\r\n?/g, '\n').replace(/\n[ \t]/g, '').split('\n')
    const masters = []
    const changes = []
    const cancelled = []
    let current = null
    let nested = 0
    let count = 0
    for (const line of lines) {
      // Reading stops with a quarter of the work left, so what was read can still be worked out.
      if (ctx.left < WORK_BUDGET / 4) {
        ctx.truncated = true
        break
      }
      if (current === null) {
        if (/^BEGIN:VEVENT\s*$/i.test(line)) {
          if (count >= MAX_EVENTS_READ) {
            ctx.truncated = true
            break
          }
          current = []
          nested = 0
          count += 1
        }
        continue
      }
      if (nested === 0 && /^END:VEVENT\s*$/i.test(line)) {
        try {
          const event = readEvent(current, ctx)
          if (event?.cancelled) cancelled.push(event)
          else if (event) (event.recurrence ? changes : masters).push(event)
        } catch {
          // Not a bad line (that is just skipped) but something unexpected: this event is lost, and the result says so.
          ctx.truncated = true
          ctx.failed = true
        }
        current = null
      } else if (/^BEGIN:/i.test(line)) nested += 1
      else if (/^END:/i.test(line)) nested = Math.max(0, nested - 1)
      else if (nested === 0) current.push(line)
    }

    // An instance that was moved, changed or cancelled on its own is not also shown as the series' own: looked up by its series and moment.
    const replaced = new Map()
    for (const event of [...changes, ...cancelled]) {
      if (!event.recurrence || !event.uid) continue
      if (!replaced.has(event.uid)) replaced.set(event.uid, { ms: new Set(), days: new Set() })
      const known = replaced.get(event.uid)
      if (event.recurrence.day !== undefined) known.days.add(event.recurrence.day)
      else known.ms.add(event.recurrence.ms)
    }

    const seen = new Set()
    // Whether the instance was kept (it overlaps the span and is new).
    const add = (event, day, startMs, end) => {
      if (!(startMs < to && Math.max(end, startMs + 1) > from)) return false
      const id = `${event.uid || `h${createHash('sha1').update(event.title).digest('hex').slice(0, 12)}`}@${startMs}`
      if (seen.has(id)) return false
      seen.add(id)
      out.push({
        id,
        title: event.title,
        start: startMs,
        end,
        allDay: event.start.allDay,
        ...(event.location ? { location: event.location } : {}),
        ...(event.joinUrl ? { joinUrl: event.joinUrl } : {}),
      })
      return true
    }

    for (const event of changes) add(event, event.start.day, event.startMs, eventEnd(event, event.start.day, event.startMs))
    for (const event of masters) {
      if (event.rule === 'drop') continue
      if (event.rule === null) {
        add(event, event.start.day, event.startMs, eventEnd(event, event.start.day, event.startMs))
        continue
      }
      const plan = event.rule
      let until = Infinity
      if (plan.until) {
        const when = readTime(plan.until)
        if (when) until = when.dateOnly ? event.start.convert(when.day + 1, 0, 0, 0) - 1 : converterFor(when.utc ? 'utc' : event.start.zone)(when.day, when.h, when.mi, when.s)
      }
      // Instances that began a while ago can still be going on (a long or multi-day event): look back as far as it lasts.
      const lasts = Math.min(event.span.days !== undefined ? event.span.days * DAY : event.span.ms, LOOKBACK_DAYS * DAY)
      const lo = Math.floor((from - lasts) / DAY) - 2
      const known = replaced.get(event.uid)
      const { base, days } = repeat(event.start.day, plan, lo, ctx)
      let number = base
      let kept = 0
      for (const day of days) {
        // Every day the repeat gives costs a unit, kept or not.
        if (!spend(ctx)) break
        number += 1
        if (number > plan.count) break
        // A day clearly outside the span is told without asking the zone (a zone is at most 15 hours off the day's own clock): that is the slow part.
        const approx = day * DAY + ((event.start.h * 60 + event.start.mi) * 60 + event.start.s) * 1000
        if (approx + lasts + NEAR <= from) continue
        if (approx - NEAR >= to || approx - NEAR > until) break
        const startMs = event.start.convert(day, event.start.h, event.start.mi, event.start.s)
        if (startMs > until || startMs >= to) break
        const end = eventEnd(event, day, startMs)
        if (!(Math.max(end, startMs + 1) > from)) continue
        if (event.exDays.has(day) || event.exMs.has(startMs) || known?.ms.has(startMs) || known?.days.has(day)) continue
        if (add(event, day, startMs, end) && (kept += 1) >= MAX_PER_SERIES) break
      }
    }
  } catch {
    // Whatever went wrong, what was read before it still counts; the result says it is not all of it (and nothing about why).
    ctx.truncated = true
    ctx.failed = true
  }
  try {
    out = out.sort((a, b) => a.start - b.start || a.title.localeCompare(b.title)).slice(0, MAX_EVENTS_OUT)
  } catch {
    out = out.slice(0, MAX_EVENTS_OUT)
    ctx.truncated = true
    ctx.failed = true
  }
  if (ctx.truncated) out.truncated = true
  if (ctx.failed) out.failed = true
  return out
}
