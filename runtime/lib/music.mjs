// Mini Music: what is playing on this PC, and the four controls (play, pause, next, previous).
//
// One small Windows PowerShell helper (../music/media.ps1) reads the Windows media list and prints one line of JSON whenever it
// changes; this class keeps the latest list in memory only, hands the screen a cleaned copy, and sends the helper the controls.
// It runs only while the person has allowed music (the `music` trust) and has switched Show or Control on, and ends with the
// runtime. Titles and artists are text other people wrote: they are cleaned here, shown on the owner's screen, and never sent
// anywhere (the Gemini side never sees them; see the design, section 7).
//
// Nothing is kept on disk here (Spotify's sign-in is kept by spotify.mjs, in the encrypted secrets). The phone arrives in a later task.

import { spawn } from 'node:child_process'
import { fileURLToPath } from 'node:url'

const SCRIPT = fileURLToPath(new URL('../music/media.ps1', import.meta.url))

const fail = (status, error) => Object.assign(new Error(error), { status })

export const MUSIC_HELPER_FAILED = "Mini can't read the media list right now."
export const MUSIC_CONTROL_OFF = "Music control is off. Switch on 'Let Mini control music' in Customize > Music."
export const MUSIC_SHOW_OFF = "Showing what is playing is off. Switch on 'Show what is playing' in Customize > Music."
const SPOTIFY_FIRST = 'Connect Spotify in Customize > Music first.'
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
  #version = 0
  #listeners = new Set()
  #answers = []
  #phone
  #spotify
  // The app the person last asked for through Mini: memory only, never saved.
  #lastApp = ''

  /**
   * `config()` is the settings as they stand and `trust` the grants; `spawnHelper()` starts a helper (a practice run puts a fake one
   * here) and gives back a child process. `spotify` is the Spotify sign-in and player (spotify.mjs; none on the phone's runtime).
   * The other options of the design (hub, notify) are for the phone.
   */
  constructor({ config, trust, spawnHelper = defaultSpawn, now = Date.now, restartDelayMs = RESTART_DELAY_MS, phone = false, spotify = null }) {
    this.#phone = phone
    this.#spotify = spotify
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
    // The phone's runtime has no PowerShell: there is nothing to start (and music cannot be allowed there).
    if (this.#phone) return
    if (!this.#wanted) {
      this.#failed = false
      this.#exits = []
      this.#halt()
      return
    }
    // Called again after Mini gave up: the person changed something, so it tries afresh.
    if (this.#failed) {
      this.#failed = false
      this.#exits = []
    }
    if (!this.#child && this.#restartTimer === null) this.#start()
  }

  /** Ends the helper, for good until `sync()` is called. Safe to call twice. */
  stop() {
    this.#halt()
  }

  snapshot() {
    const shown = this.#config().music.show === true && this.#trust.get('music') === true
    return {
      on: this.#wanted,
      show: shown,
      control: this.controlAllowed,
      failed: this.#failed,
      // Whether a Spotify sign-in is kept: only that, never the token.
      spotify: this.#spotify?.isConnected === true,
      now: shown ? this.#sessions.map(({ id, ...rest }) => ({ ...rest })) : [],
    }
  }

  #halt() {
    if (this.#restartTimer !== null) {
      clearTimeout(this.#restartTimer)
      this.#restartTimer = null
    }
    const child = this.#child
    this.#child = null
    this.#sessions = []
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
    }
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
   * Plays, pauses or skips on the PC (or the phone, named) and says in one sentence what it did. `device` is the one the person
   * named; left out, it is the only one playing, else the PC. The phone is not connected to this yet.
   */
  async control(action, options = {}) {
    return (await this.controlResult(action, options)).text
  }

  /**
   * The same as `control`, but says whether it worked and gives a `safe` sentence with no song title in it (for a caller that must
   * not hand titles on, such as Gemini): `{ ok, text, safe }`.
   */
  async controlResult(action, { device } = {}) {
    const no = (text, safe = text) => ({ ok: false, text, safe })
    if (!MUSIC_ACTIONS.includes(action)) throw fail(400, 'action is play, pause, next or previous')
    if (device !== undefined && device !== 'pc' && device !== 'phone') throw fail(400, 'device is pc or phone')
    if (!this.controlAllowed) return no(MUSIC_CONTROL_OFF)
    if (device === 'phone') return no("The phone isn't connected to Music yet.")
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
   * app comes back with `handoff: <app>`, and the caller passes the person's own words to Mini's Claude session.
   */
  async play({ query, app, device } = {}) {
    if (device !== undefined && device !== 'pc' && device !== 'phone') throw fail(400, 'device is pc or phone')
    if (!this.controlAllowed) return { text: MUSIC_CONTROL_OFF }
    const wanted = clean(query, 100)
    if (wanted === '') return { text: 'Say which song.' }
    if (device === 'phone') return { text: "The phone isn't connected to Music yet." }
    const playingNow = this.#sessions.find(item => item.status === 'playing' && item.current) ?? this.#sessions.find(item => item.status === 'playing')
    const chosen = clean(app, 80) || this.#lastApp || playingNow?.app || ((await this.#spotify?.connected()) ? 'Spotify' : '')
    if (chosen === '') return { text: 'Which app?' }
    if (/^spotify\b/iu.test(chosen)) {
      if (!this.#spotify) return { text: SPOTIFY_FIRST }
      const played = await this.#spotify.play({ query: wanted, device })
      // Spotify did start it: that is the app to use next time the person does not name one.
      if (played.ok) this.remember('Spotify')
      return played
    }
    return { text: 'Passing that to Claude.', handoff: chosen }
  }
}
