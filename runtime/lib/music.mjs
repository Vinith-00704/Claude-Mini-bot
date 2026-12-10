// Mini Music: what is playing on this PC, and the four controls (play, pause, next, previous).
//
// One small Windows PowerShell helper (../music/media.ps1) reads the Windows media list and prints one line of JSON whenever it
// changes; this class keeps the latest list in memory only, hands the screen a cleaned copy, and sends the helper the controls.
// It runs only while the person has allowed music (the `music` trust) and has switched Show or Control on, and ends with the
// runtime. Titles and artists are text other people wrote: they are cleaned here, shown on the owner's screen, and never sent
// anywhere (the Gemini side never sees them; see the design, section 7).
//
// Nothing is kept on disk here (Spotify's sign-in is kept by spotify.mjs, in the encrypted secrets). The small album picture a player
// publishes (the helper sends it once per song, at most 24 KB) is kept in memory with its row, one per player, and is handed out only by
// `art(id)`: the screen's state carries just a short id for it (`artId`), and nothing ever logs it or sends it to Gemini or Claude.
//
// The phone's music comes through Mini Hub (hubclient.mjs): while Show is on and the hub is there, the phone is asked what it plays
// every few seconds, its rows are cleaned the same way and listed after the PC's, and a control or a song by name for the phone is
// one hub action. The phone decides what it may do; the hub's and the phone's own no's come back as one sentence.

import { spawn } from 'node:child_process'
import { createHash } from 'node:crypto'
import { fileURLToPath } from 'node:url'
import { HUB_DOWN } from './hubclient.mjs'

const SCRIPT = fileURLToPath(new URL('../music/media.ps1', import.meta.url))

const fail = (status, error) => Object.assign(new Error(error), { status })

export const MUSIC_HELPER_FAILED = "Mini can't read the media list right now."
export const MUSIC_CONTROL_OFF = "Music control is off. Switch on 'Let Mini control music' in Customize > Music."
export const MUSIC_SHOW_OFF = "Showing what is playing is off. Switch on 'Show what is playing' in Customize > Music."
const SPOTIFY_FIRST = 'Connect Spotify in Customize > Music first.'
// The phone's own sentence when it could only put a Play button up: it is one fixed sentence, so it may be passed on as it is.
const PLAY_BUTTON = 'I put a Play button on your phone.'
export const MUSIC_ACTIONS = Object.freeze(['play', 'pause', 'next', 'previous'])

// Three exits of the helper inside this long, and Mini stops trying until the person's settings change again.
const RESTART_WINDOW_MS = 60 * 1000
const MAX_EXITS_IN_WINDOW = 3
const RESTART_DELAY_MS = 500
// How long a control waits for the helper's answer, and then for the media list to show what it did.
const ANSWER_WAIT_MS = 3000
const SETTLE_WAIT_MS = 1500
const MAX_SESSIONS = 8
const MAX_LINE = 256 * 1024
// A picture bigger than this is dropped here (the helper's own cap is 24 KB); the hash the helper names it by is 16 hex characters.
const MAX_ART_BYTES = 40 * 1024
const ART_HASH = /^[0-9a-f]{16}$/u
// What a JPEG starts with, in base64 (FF D8 FF).
const JPEG_START = '/9j/'

/** Whether `value` is a base64 JPEG of at most 40 KB (the same check for the PC's pictures and the phone's). */
const isArt = value =>
  typeof value === 'string' && value.startsWith(JPEG_START) && Math.floor((value.length * 3) / 4) <= MAX_ART_BYTES && /^[A-Za-z0-9+/]+={0,2}$/u.test(value)
// The phone: asked every 30 seconds while it answers. A refusal or failure at the hub is a row in the hub's log each time, so after one
// (a switch off, no phone, the phone asking its owner, any failure) the next ask comes only after 5 minutes, or at once when a music
// setting or the music yes changes (`sync()`). Not finding the hub writes no row, and a phone that answers "needs access" is a quiet
// read: those are asked again every 30 seconds.
const PHONE_POLL_MS = 30 * 1000
// Never shorter than the poll interval.
const PHONE_FAIL_MS = Math.max(30 * 1000, PHONE_POLL_MS)
const PHONE_ASK_FIRST_MS = Math.max(5 * 60 * 1000, PHONE_POLL_MS)
// After a control or a song, the list is looked at again soon.
const PHONE_SOON_MS = 1200

/** The phone's answer (`{ ok, text, sessions }`, a JSON string or an object) with its text cleaned; null when it is not that. */
const readPhone = data => {
  let value = data
  if (typeof value === 'string') {
    try {
      value = JSON.parse(value)
    } catch {
      return null
    }
  }
  if (value === null || typeof value !== 'object' || typeof value.ok !== 'boolean') return null
  return { ok: value.ok, text: clean(value.text, 300), sessions: Array.isArray(value.sessions) ? value.sessions : [] }
}

/**
 * Text another program or person wrote, made safe to show: Unicode NFKC, every control and invisible (format) character removed,
 * line breaks and other runs of white space become one space, then trimmed and cut to `max` characters.
 */
export const clean = (text, max = 200) => {
  if (typeof text !== 'string') return ''
  const flat = text
    .normalize('NFKC')
    .replace(/[\r\n\u0085\u2028\u2029\t]+/gu, ' ')
    .replace(/[\p{Cc}\p{Cf}\p{Cs}\p{Co}\p{Cn}]/gu, '')
    .replace(/\s+/gu, ' ')
    .trim()
  return Array.from(flat).slice(0, max).join('').trim()
}

/** The helper, started hidden; its standard input is how it is told to control, and it ends when that closes. */
const defaultSpawn = () =>
  spawn('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', SCRIPT], { stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true })

export class Music {
  #config
  #trust
  #spawn
  #now
  #restartDelay
  #child = null
  #failed = false
  #exits = []
  #restartTimer = null
  #sessions = []
  // The pictures of the PC's players, by the player's id: { hash, base64 }. Memory only; gone with the row.
  #art = new Map()
  // Whether the pictures were being kept at the last `sync()` (Show on and the person's yes): a picture is never kept otherwise.
  #keepingArt = false
  #version = 0
  #listeners = new Set()
  #answers = []
  #phone
  #spotify
  #hub
  #asking
  #isStopping
  // The app the person last asked for through Mini: memory only, never saved.
  #lastApp = ''
  // The phone, as last read through the hub: its rows (only while it answers), why not, and the timer that asks again.
  #phoneRows = []
  // The picture of the phone's playing row, by its id (a hash of the picture): { hash, base64 }, or null. Memory only, like the PC's.
  #phoneArt = null
  #phoneState = 'off'
  #phoneNote = ''
  #phoneTimer = null
  #phoneBusy = false
  #phoneAbort = null
  #phoneGen = 0
  #closed = false
  // The controls and songs waiting on the hub right now (each can be cancelled).
  #actions = new Set()

  /**
   * `config()` is the settings as they stand and `trust` the grants; `spawnHelper()` starts a helper (a practice run puts a fake one
   * here) and gives back a child process. `spotify` is the Spotify sign-in and player (spotify.mjs; none on the phone's runtime).
   * `hub` is the client for Mini Hub (hubclient.mjs; none on the phone's runtime): the phone's music goes through it. `asking()` is
   * called when the hub asks the owner for a yes and gives back a function that is called when that ends (the bot's notice).
   * `isStopping()` says the runtime is ending: nothing is asked of the phone then.
   */
  constructor({ config, trust, spawnHelper = defaultSpawn, now = Date.now, restartDelayMs = RESTART_DELAY_MS, phone = false, spotify = null, hub = null, asking = null, isStopping = () => false }) {
    this.#phone = phone
    this.#spotify = spotify
    this.#hub = phone ? null : hub
    this.#asking = asking
    this.#isStopping = isStopping
    this.#config = config
    this.#trust = trust
    this.#spawn = spawnHelper
    this.#now = now
    this.#restartDelay = restartDelayMs
  }

  /** Whether music is allowed and either switch is on: the helper runs exactly then. */
  get #wanted() {
    const music = this.#config().music
    return this.#trust.get('music') === true && (music.show === true || music.control === true)
  }

  /** Whether the controls may be used now: the switch and the person's yes. */
  get controlAllowed() {
    return this.#trust.get('music') === true && this.#config().music.control === true
  }

  /** Follows the settings: starts the helper when it is wanted and not running, stops it when it is not. Safe to call any time. */
  sync() {
    // The runtime is ending: a late settings change must not start the helper again.
    if (this.#isStopping()) return
    this.#closed = false
    // The phone's runtime has no PowerShell: there is nothing to start (and music cannot be allowed there).
    if (this.#phone) return
    if (!this.#wanted) {
      this.#failed = false
      this.#exits = []
      this.#keepingArt = false
      this.#halt()
      return
    }
    // Called again after Mini gave up: the person changed something, so it tries afresh.
    if (this.#failed) {
      this.#failed = false
      this.#exits = []
    }
    // Pictures are kept only while Show is on and the yes is there: when either goes they are dropped, and when both are back the helper
    // is started afresh, because it sends a song's picture only once.
    const keeping = this.#config().music.show === true && this.#trust.get('music') === true
    if (!keeping) this.#art.clear()
    else if (!this.#keepingArt && this.#child) this.#halt()
    this.#keepingArt = keeping
    if (!this.#child && this.#restartTimer === null) this.#start()
    // Control switched off while the phone is being waited for: stop waiting.
    if (!this.controlAllowed) this.#abortActions()
    this.#syncPhone()
  }

  /** Ends the helper and the asking after the phone, for good until `sync()` is called. Safe to call twice. */
  stop() {
    this.#closed = true
    this.#halt()
  }

  /**
   * What the screen is told. `now` lists the PC's players and then the phone's (`device: 'pc'` or `'phone'`) while Show is on. `phone`
   * says how the phone's side stands: 'ok' (its rows are in `now`), 'off' (not asked, or a switch on the phone or in the hub is off),
   * 'unlinked' (no phone is there), 'needs-access' (the phone has no notification access) or 'hub-down'; `phoneNote` is one plain
   * sentence about it when it is not 'ok'.
   */
  snapshot() {
    const shown = this.#config().music.show === true && this.#trust.get('music') === true
    return {
      on: this.#wanted,
      show: shown,
      control: this.controlAllowed,
      failed: this.#failed,
      // Whether a Spotify sign-in is kept: only that, never the token.
      spotify: this.#spotify?.isConnected === true,
      now: shown
        ? [
            ...this.#sessions.map(({ id, ...rest }) => ({ ...rest, artId: this.#art.get(id)?.hash ?? null })),
            ...this.#phoneRows.map(row => ({ ...row, can: { ...row.can }, artId: row.artId ?? null })),
          ]
        : [],
      phone: shown ? this.#phoneState : 'off',
      phoneNote: shown ? this.#phoneNote : '',
    }
  }

  /**
   * The small picture for an `artId` of a row (the PC's players, or the phone's playing row), as `{ mime, base64 }`, or null: only while
   * the person's Show switch and their yes to music are on, and only the one a player has now.
   */
  art(id) {
    if (typeof id !== 'string' || !ART_HASH.test(id)) return null
    if (!(this.#config().music.show === true && this.#trust.get('music') === true)) return null
    for (const entry of this.#art.values()) if (entry.hash === id) return { mime: 'image/jpeg', base64: entry.base64 }
    if (this.#phoneArt !== null && this.#phoneArt.hash === id) return { mime: 'image/jpeg', base64: this.#phoneArt.base64 }
    return null
  }

  /** Whether the phone is to be asked what it plays: the runtime is on the PC, the hub is known, Show and the person's yes are on. */
  get #phoneWanted() {
    return this.#hub !== null && !this.#closed && !this.#isStopping() && this.#trust.get('music') === true && this.#config().music.show === true
  }

  /** Starts or ends the asking after the phone to follow the settings. */
  #syncPhone() {
    if (!this.#phoneWanted) {
      this.#stopPhone()
      return
    }
    // A setting or the music yes changed: look at the phone again at once, even out of a long wait after a refusal.
    if (!this.#phoneBusy) this.#schedulePhone(0)
  }

  #stopPhone() {
    this.#phoneGen++
    if (this.#phoneTimer !== null) clearTimeout(this.#phoneTimer)
    this.#phoneTimer = null
    this.#phoneAbort?.abort()
    this.#phoneAbort = null
    this.#phoneBusy = false
    this.#phoneRows = []
    this.#phoneArt = null
    this.#phoneState = 'off'
    this.#phoneNote = ''
  }

  #schedulePhone(ms) {
    if (this.#phoneTimer !== null) clearTimeout(this.#phoneTimer)
    this.#phoneTimer = setTimeout(() => {
      this.#phoneTimer = null
      void this.#pollPhone()
    }, ms)
    this.#phoneTimer.unref?.()
  }

  /** After a control or a song on the phone: look again soon (unless a look is under way). */
  #nudgePhone() {
    // Only while the phone answers: a phone that is off, or one whose read asks the owner each time, is not asked again at once.
    if (this.#phoneWanted && !this.#phoneBusy && this.#phoneState === 'ok') this.#schedulePhone(PHONE_SOON_MS)
  }

  /** Asks the phone what it plays, once; one ask at a time. The next ask is scheduled when this one ends. */
  async #pollPhone() {
    if (!this.#phoneWanted || this.#phoneBusy) return
    const gen = this.#phoneGen
    const abort = new AbortController()
    this.#phoneAbort = abort
    this.#phoneBusy = true
    let next = PHONE_POLL_MS
    try {
      if (!(await this.#hub.available())) {
        // No hub.json: nothing is asked, and the file is looked for again later.
        if (gen === this.#phoneGen) this.#setPhone('hub-down', HUB_DOWN, [])
        next = PHONE_FAIL_MS
      } else {
        const got = await this.#hub.act({ connector: 'android', name: 'media_now', args: {} }, { ask: false, signal: abort.signal })
        if (gen !== this.#phoneGen) return
        next = this.#readNow(got)
      }
    } catch {
      if (gen === this.#phoneGen) this.#setPhone('hub-down', HUB_DOWN, [])
      next = PHONE_FAIL_MS
    } finally {
      if (gen === this.#phoneGen) {
        this.#phoneBusy = false
        this.#phoneAbort = null
        if (this.#phoneWanted) this.#schedulePhone(next)
      }
    }
  }

  #setPhone(state, note, rows) {
    this.#phoneState = state
    this.#phoneNote = state === 'ok' ? '' : clean(note, 200)
    this.#phoneRows = rows
    // The picture goes with the rows it belongs to: any call here that is not the phone's fresh list drops it.
    if (rows.length === 0) this.#phoneArt = null
  }

  /** Takes the phone's answer to `media_now` in; says how long to wait before asking again. */
  #readNow(got) {
    if (!got.ok) {
      const state = got.why === 'hub-down' ? 'hub-down' : got.why === 'unlinked' ? 'unlinked' : 'off'
      this.#setPhone(state, got.text, [])
      // Every answer but "no hub" is a refused or failed row in the hub's log: ask again only after a long while.
      return got.why === 'hub-down' ? PHONE_FAIL_MS : PHONE_ASK_FIRST_MS
    }
    const answer = readPhone(got.data)
    if (answer === null) {
      this.#setPhone('off', "The phone's answer wasn't readable.", [])
      return PHONE_FAIL_MS
    }
    if (!answer.ok) {
      this.#setPhone(/^Needs notification access/iu.test(answer.text) ? 'needs-access' : 'off', answer.text, [])
      return PHONE_FAIL_MS
    }
    const rows = []
    // The phone sends a picture for the playing row only (a base64 JPEG): kept like the PC's (40 KB, JPEG, in memory), named by a hash of it.
    let phoneArt = null
    for (const item of answer.sessions.slice(0, MAX_SESSIONS)) {
      if (item === null || typeof item !== 'object') continue
      const can = item.can !== null && typeof item.can === 'object' ? item.can : {}
      const status = ['playing', 'paused', 'stopped'].includes(item.status) ? item.status : 'stopped'
      let artId = null
      if (status === 'playing' && phoneArt === null && isArt(item.art)) {
        phoneArt = { hash: createHash('sha256').update(item.art).digest('hex').slice(0, 16), base64: item.art }
        artId = phoneArt.hash
      }
      rows.push({
        device: 'phone',
        app: clean(item.app, 80) || 'Player',
        title: clean(item.title),
        artist: clean(item.artist),
        status,
        can: { play: can.play === true, pause: can.pause === true, next: can.next === true, previous: can.previous === true },
        artId,
        // "The one Windows calls current" is the PC's; the bot's line and the controls follow the PC's player first.
        current: false,
      })
    }
    this.#setPhone('ok', '', rows)
    this.#phoneArt = phoneArt
    return PHONE_POLL_MS
  }

  /** Whether the phone plays and the PC does not: then a control with no device named is the phone's. */
  #phoneOnlyPlaying() {
    return this.#phoneRows.some(row => row.status === 'playing') && !this.#sessions.some(item => item.status === 'playing')
  }

  /**
   * A phone action through the hub, as `{ ok, text, safe }`. `text` is for the person's screen (it may carry the phone's own words, and
   * name the song while Show is on); `safe` is only ever one of Mini's own sentences, with no title and none of the phone's or the
   * hub's words (the app's name at most), for a caller that must not hand them on (Gemini). With Show off, `text` leaves titles out
   * and names the app instead. `signal` ends the wait (the caller went away); so do stopping and switching control off.
   */
  async #phoneDo(name, args, { action, app: asked, signal } = {}) {
    const bad = (text, safe = text) => ({ ok: false, text, safe })
    if (this.#hub === null) return bad("The phone isn't connected to Music yet.")
    const abort = new AbortController()
    const follow = () => abort.abort()
    if (signal?.aborted) abort.abort()
    else signal?.addEventListener('abort', follow, { once: true })
    this.#actions.add(abort)
    let got
    try {
      got = await this.#hub.act({ connector: 'android', name, args }, { signal: abort.signal, ...(this.#asking ? { onAsking: this.#asking } : {}) })
    } catch {
      return bad(HUB_DOWN)
    } finally {
      this.#actions.delete(abort)
      signal?.removeEventListener('abort', follow)
    }
    // One look soon after something was done on the phone, or after the hub or the phone turned out not to be there (not after a
    // refusal, or a wait that was given up).
    if (got.ok || got.why === 'hub-down' || got.why === 'unlinked') this.#nudgePhone()
    if (!got.ok) return bad(clean(got.text, 300) || "The phone didn't do that.", clean(got.safe, 300) || "The phone didn't do that.")
    const answer = readPhone(got.data)
    if (answer === null) return bad("The phone's answer wasn't readable.")
    const showTitles = this.#config().music.show === true
    // The app: the one the phone says (the one playing, else the first), else the one asked for.
    const row = answer.sessions.find(item => item?.status === 'playing') ?? answer.sessions[0]
    const app = clean(row?.app, 80) || clean(asked, 80)
    const on = text => (/phone/iu.test(text) ? text : `${text} On your phone.`)
    if (answer.ok) {
      const plain = on(
        {
          play: `Playing${app ? ` in ${app}` : ''}.`,
          pause: `Paused${app ? ` ${app}` : ''}.`,
          next: `Skipped to the next song${app ? ` in ${app}` : ''}.`,
          previous: `Went back to the previous song${app ? ` in ${app}` : ''}.`,
        }[action ?? 'play'],
      )
      return { ok: true, text: showTitles ? on(answer.text) : plain, safe: plain }
    }
    // The phone said no, in its own words. They are for the screen; what Gemini may be told is one sentence of Mini's own.
    const said = answer.text
    // "I sent it, but ..." names the song the player shows.
    if (/^I sent /iu.test(said)) {
      const player = app || 'the phone'
      const own = (who) =>
        on(
          {
            play: `I sent it, but ${who} still shows it paused.`,
            pause: `I sent it, but ${who} still shows it playing.`,
          }[action] ?? `I sent it, but ${who} still shows the same song.`,
        )
      return bad(showTitles ? on(said) : own(player), own('the phone'))
    }
    // The person reads the phone's sentence; Gemini is told in Mini's own title-free words that a Play button is waiting.
    if (said === PLAY_BUTTON) return bad(PLAY_BUTTON, 'a Play button is on your phone')
    if (/^Needs notification access/iu.test(said)) return bad(on(said), 'The phone needs notification access for Mini first.')
    if (/^Nothing is playing/iu.test(said)) return bad(on(said), 'Nothing is playing on the phone.')
    return bad(on(said || "The phone didn't do that."), "The phone couldn't do that.")
  }

  /** Ends every control or song under way on the phone (it stops waiting; what the phone does is its own). */
  #abortActions() {
    for (const abort of [...this.#actions]) abort.abort()
    this.#actions.clear()
  }

  #halt() {
    this.#abortActions()
    this.#stopPhone()
    if (this.#restartTimer !== null) {
      clearTimeout(this.#restartTimer)
      this.#restartTimer = null
    }
    const child = this.#child
    this.#child = null
    this.#sessions = []
    this.#art.clear()
    this.#lastApp = ''
    this.#version++
    for (const answer of this.#answers.splice(0)) answer('gone')
    this.#wake()
    if (!child) return
    try {
      child.stdin?.destroy()
    } catch {}
    try {
      child.kill()
    } catch {}
  }

  #start() {
    let child
    try {
      child = this.#spawn()
    } catch {
      this.#exited(null)
      return
    }
    if (!child) {
      this.#exited(null)
      return
    }
    this.#child = child
    let buffer = ''
    child.stdout?.setEncoding?.('utf8')
    child.stdout?.on('data', chunk => {
      if (this.#child !== child) return
      buffer += chunk
      let at
      while ((at = buffer.indexOf('\n')) >= 0) {
        const line = buffer.slice(0, at)
        buffer = buffer.slice(at + 1)
        this.#line(line)
      }
      if (buffer.length > MAX_LINE) buffer = ''
    })
    child.stdin?.on('error', () => {})
    child.on('error', () => this.#exited(child))
    child.on('exit', () => this.#exited(child))
  }

  /** The helper is gone (killed, crashed, or never started): start it again unless it keeps failing. */
  #exited(child) {
    if (child !== null && this.#child !== child) return
    this.#child = null
    this.#sessions = []
    this.#art.clear()
    this.#version++
    for (const answer of this.#answers.splice(0)) answer('gone')
    this.#wake()
    if (!this.#wanted) return
    const at = this.#now()
    this.#exits = [...this.#exits.filter(time => at - time < RESTART_WINDOW_MS), at]
    if (this.#exits.length >= MAX_EXITS_IN_WINDOW) {
      this.#failed = true
      return
    }
    this.#restartTimer = setTimeout(() => {
      this.#restartTimer = null
      if (this.#wanted && !this.#child) this.#start()
    }, this.#restartDelay)
    this.#restartTimer.unref?.()
  }

  #line(line) {
    let value
    try {
      value = JSON.parse(line)
    } catch {
      return
    }
    if (value === null || typeof value !== 'object') return
    if (typeof value.control === 'string') {
      const answer = this.#answers.shift()
      if (answer) answer(['ok', 'unsupported', 'none'].includes(value.control) ? value.control : 'none')
      return
    }
    if (!Array.isArray(value.sessions)) return
    const sessions = []
    const art = new Map()
    const keeping = this.#config().music.show === true && this.#trust.get('music') === true
    for (const item of value.sessions.slice(0, MAX_SESSIONS)) {
      if (item === null || typeof item !== 'object' || typeof item.id !== 'string' || item.id === '' || item.id.length > 512) continue
      const can = item.can !== null && typeof item.can === 'object' ? item.can : {}
      sessions.push({
        id: item.id,
        device: 'pc',
        app: clean(item.app, 80) || 'Player',
        title: clean(item.title),
        artist: clean(item.artist),
        status: ['playing', 'paused', 'stopped'].includes(item.status) ? item.status : 'stopped',
        can: { play: can.play === true, pause: can.pause === true, next: can.next === true, previous: can.previous === true },
        current: item.current === true,
      })
      // The picture: the helper names it (`artHash`) on every line that has one and sends it (`art`) only once. A picture that is too big
      // or is not a JPEG is dropped; one the row already has under the same hash is kept; any other row has none.
      const hash = keeping && typeof item.artHash === 'string' && ART_HASH.test(item.artHash) ? item.artHash : null
      if (hash !== null) {
        const sent = isArt(item.art)
        const known = this.#art.get(item.id)
        if (sent) art.set(item.id, { hash, base64: item.art })
        else if (known?.hash === hash) art.set(item.id, known)
      }
    }
    this.#art = art
    this.#sessions = sessions
    this.#version++
    this.#wake()
  }

  #wake() {
    for (const listener of [...this.#listeners]) listener()
  }

  /** Waits until `done()` is true (checked at every new list), or the time is up. Resolves with whether it was. */
  #until(done, ms) {
    return new Promise(resolve => {
      if (done()) return resolve(true)
      const finish = result => {
        clearTimeout(timer)
        this.#listeners.delete(check)
        resolve(result)
      }
      const check = () => {
        if (done()) finish(true)
      }
      const timer = setTimeout(() => finish(done()), ms)
      timer.unref?.()
      this.#listeners.add(check)
    })
  }

  /** The session an action is for: the one Windows calls current, else the first that is playing, else the first. */
  #target() {
    return this.#sessions.find(item => item.current) ?? this.#sessions.find(item => item.status === 'playing') ?? this.#sessions[0] ?? null
  }

  /**
   * Plays, pauses or skips on the PC or the phone and says in one sentence what it did. `device` is the one the person named; left
   * out, it is the only one playing, else the PC.
   */
  async control(action, options = {}) {
    return (await this.controlResult(action, options)).text
  }

  /**
   * The same as `control`, but says whether it worked: `{ ok, text, safe }`. `safe` is for a caller that must not hand titles on
   * (Gemini), and is only title-free when `ok` is false (a failure's `safe` holds no song title). On a PC success `safe` is the same
   * sentence as `text` and MAY hold a song title (while Show is on): it must never be sent to Gemini on success, which is told
   * only that it was done. A phone success (`#phoneDo`) has a title-free `safe`, but the same rule is kept.
   */
  async controlResult(action, { device, signal } = {}) {
    const no = (text, safe = text) => ({ ok: false, text, safe })
    if (!MUSIC_ACTIONS.includes(action)) throw fail(400, 'action is play, pause, next or previous')
    if (device !== undefined && device !== 'pc' && device !== 'phone') throw fail(400, 'device is pc or phone')
    if (!this.controlAllowed) return no(MUSIC_CONTROL_OFF)
    // The phone: named, or the only one playing (then the reply says so: "On your phone.").
    if (device === 'phone' || (device === undefined && this.#phoneOnlyPlaying())) return this.#phoneDo('media_control', { action }, { action, signal })
    if (!this.#child) return no(MUSIC_HELPER_FAILED)
    const target = this.#target()
    if (!target) return no('Nothing is playing.')
    if (!target.can[action]) return no(`${target.app} can't do ${action}.`)

    const before = { title: target.title, status: target.status }
    const child = this.#child
    let resolver
    const reply = new Promise(resolve => {
      resolver = resolve
      this.#answers.push(resolve)
    })
    const timer = setTimeout(() => {
      const at = this.#answers.indexOf(resolver)
      if (at < 0) return
      this.#answers.splice(at, 1)
      resolver('timeout')
      // The helper did not answer, so a late answer could be taken for the next control's: drop it and let a clean one start
      // (this counts as an exit, so the three-exits rule still applies).
      try {
        child.stdin?.destroy()
      } catch {}
      try {
        child.kill()
      } catch {}
      this.#exited(child)
    }, ANSWER_WAIT_MS)
    timer.unref?.()
    try {
      child.stdin.write(JSON.stringify({ op: 'control', id: target.id, action }) + '\n')
    } catch {
      clearTimeout(timer)
      const at = this.#answers.indexOf(resolver)
      if (at >= 0) this.#answers.splice(at, 1)
      return no(MUSIC_HELPER_FAILED)
    }
    const answer = await reply
    clearTimeout(timer)
    if (answer === 'timeout' || answer === 'gone') return no(MUSIC_HELPER_FAILED)
    if (answer === 'none') return no('Nothing is playing.')
    if (answer === 'unsupported') return no(`${target.app} can't do ${action}.`)

    // The helper only writes a list that changed, so no new list in a moment means the player did not change.
    const now = () => this.#sessions.find(item => item.id === target.id) ?? null
    const changed = {
      play: () => now()?.status === 'playing',
      pause: () => now()?.status !== 'playing',
      next: () => now() === null || now().title !== before.title,
      previous: () => now() === null || now().title !== before.title,
    }[action]
    await this.#until(changed, SETTLE_WAIT_MS)
    // The helper went (or was replaced) while waiting: what the list now says is not about this control.
    if (this.#child !== child) return no(MUSIC_HELPER_FAILED)
    // Titles exist for anyone only while Show what's playing is on; otherwise a sentence names the app alone.
    const showTitles = this.#config().music.show === true
    const after = now()
    const name = showTitles ? target.title || target.app : target.app
    if (!changed()) {
      if (action === 'play') return no(`I sent it, but ${target.app} still shows it paused.`)
      if (action === 'pause') return no(`I sent it, but ${target.app} still shows it playing.`)
      return showTitles
        ? no(`I sent it, but ${target.app} still shows ${name}.`, `I sent it, but ${target.app} still shows the same song.`)
        : no(`I sent it, but ${target.app} still shows the same song.`)
    }
    const shown = showTitles ? (after ? after.title || after.app : name) : target.app
    const text = {
      play: `Playing ${shown}.`,
      pause: `Paused ${name}.`,
      next: showTitles ? `Skipped to ${shown}.` : `Skipped to the next song in ${target.app}.`,
      previous: showTitles ? `Went back to ${shown}.` : `Went back to the previous song in ${target.app}.`,
    }[action]
    return { ok: true, text, safe: text }
  }

  /** Remembers the app the person asked for through Mini (in memory only, forgotten when music is switched off or the runtime ends). */
  remember(app) {
    const name = clean(app, 80)
    if (name !== '') this.#lastApp = name
  }

  /**
   * Playing a song by name: works out where the request goes and says so in `{ text, handoff? }`. The query is only ever a
   * search string (cut to 100 characters, no control characters). The app is the one named, else the one Mini played in last,
   * else the one playing now, else Spotify when it is connected, else Mini asks which. Spotify itself is Task 5; any other PC
   * app comes back with `handoff: <app>`, and the caller passes the person's own words to Mini's Claude session. Every answer
   * is `{ text, safe, ok?, handoff? }`: `text` is for the person's screen (it may name a song), `safe` never does (nor holds the
   * phone's own words), and is the only one a caller that must not hand titles on (Gemini) may use.
   */
  async play({ query, app, device, signal } = {}) {
    if (device !== undefined && device !== 'pc' && device !== 'phone') throw fail(400, 'device is pc or phone')
    if (!this.controlAllowed) return { text: MUSIC_CONTROL_OFF, safe: MUSIC_CONTROL_OFF }
    const wanted = clean(query, 100)
    if (wanted === '') return { text: 'Say which song.', safe: 'Say which song.' }
    if (device === 'phone') {
      // The phone finds the app by its name itself: it gets the query and the app as they were said.
      const name = clean(app, 80)
      const done = await this.#phoneDo('media_play', { query: wanted, ...(name === '' ? {} : { app: name }) }, { app: name, signal })
      return { text: done.text, safe: done.safe, ...(done.ok ? { ok: true } : {}) }
    }
    const playingNow = this.#sessions.find(item => item.status === 'playing' && item.current) ?? this.#sessions.find(item => item.status === 'playing')
    const chosen = clean(app, 80) || this.#lastApp || playingNow?.app || ((await this.#spotify?.connected()) ? 'Spotify' : '')
    if (chosen === '') return { text: 'Which app?', safe: 'Which app?' }
    if (/^spotify\b/iu.test(chosen)) {
      if (!this.#spotify) return { text: SPOTIFY_FIRST, safe: SPOTIFY_FIRST }
      const played = await this.#spotify.play({ query: wanted, device })
      // Spotify did start it: that is the app to use next time the person does not name one.
      if (played.ok) this.remember('Spotify')
      // The sentence for a song that started names it (screen only); the one for a caller that must not hand titles on does not.
      return { ...played, safe: played.ok ? 'Playing on Spotify.' : played.text }
    }
    return { text: 'Passing that to Claude.', safe: 'Passing that to Claude.', handoff: chosen }
  }
}
