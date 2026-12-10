// Spotify, through its official Web API: sign in once (Authorization Code with PKCE, so there is no client secret anywhere),
// then search for a song by name and start it on this PC's Spotify.
//
// The person makes a free app on Spotify's developer site, adds the redirect address `http://127.0.0.1:8898/callback` to it and
// pastes the app's Client ID (not a secret) into Customize > Music. Connect opens Spotify's own sign-in page in the browser; the
// answer comes back to a one-shot server on this PC (127.0.0.1 only, one callback or two minutes, then it is gone). Spotify
// accepts any port on a loopback address when the path matches a registered one and PKCE is used, so a busy 8898 falls back to
// a free port.
//
// The refresh token is kept in `secrets` (`spotify-refresh`, encrypted for this Windows user) and nowhere else; the access token
// lives in memory only. No token, code, verifier or sign-in address is ever logged, returned or put in an error: every failure is
// one of the fixed sentences below. Song titles come from Spotify, are cleaned, and only go to the person's own screen.

import { spawn } from 'node:child_process'
import { createHash, randomBytes, timingSafeEqual } from 'node:crypto'
import { createServer } from 'node:http'
import { hostname } from 'node:os'
import { clean } from './music.mjs'

export const SPOTIFY_SCOPES = 'user-read-playback-state user-modify-playback-state'
/** The address the person adds to their Spotify app (the Music page says so). */
export const SPOTIFY_REDIRECT_PORT = 8898
export const SPOTIFY_REDIRECT_URI = `http://127.0.0.1:${SPOTIFY_REDIRECT_PORT}/callback`

export const SPOTIFY_API = 'https://api.spotify.com'
export const SPOTIFY_ACCOUNTS = 'https://accounts.spotify.com'

export const SPOTIFY_NOT_CONNECTED = 'Connect Spotify in Customize > Music first.'
export const SPOTIFY_REFUSED = 'Spotify refused the sign-in. Connect it again.'
export const SPOTIFY_NOTHING = 'Spotify found nothing for that.'
export const SPOTIFY_NOT_OPENED = "Spotify didn't open in time."
export const SPOTIFY_PREMIUM = 'Spotify says this needs Premium.'
export const SPOTIFY_FAILED = "Spotify didn't play it."

const NEEDS_ID = 'Paste your Spotify Client ID first.'
const BUSY = "Already waiting for Spotify's sign-in page. Finish it in your browser."
const NO_BROWSER = "Mini couldn't open your browser."
const TIMED_OUT = 'The Spotify sign-in timed out. Press Connect again.'
const CANCELLED = 'The Spotify sign-in was cancelled.'
const NO_ANSWER = "Spotify didn't answer. Try again."
const NOT_STORED = "Mini couldn't keep the Spotify sign-in. Try again."
const CONNECTED = 'Spotify is connected.'

const ID = /^[A-Za-z0-9]{1,100}$/
const CALLBACK_MS = 120 * 1000
const REQUEST_MS = 15 * 1000
const DEVICE_WAIT_MS = 15 * 1000
const DEVICE_POLL_MS = 1000
const EARLY_MS = 30 * 1000
const PAGE =
  '<!doctype html><meta charset="utf-8"><title>Mini</title><body style="font:16px sans-serif;margin:3em">You can close this tab and go back to Mini.</body>'

/** A failure with the one sentence that tells it (never anything Spotify sent). */
class Failure extends Error {
  constructor(sentence) {
    super(sentence)
    this.sentence = sentence
  }
}

const b64url = buffer => Buffer.from(buffer).toString('base64url')

const same = (a, b) => {
  const x = Buffer.from(String(a))
  const y = Buffer.from(String(b))
  return x.length === y.length && timingSafeEqual(x, y)
}

/**
 * A base address from a practice setting: only http or https on this PC (127.0.0.1, localhost or ::1) with no name, password,
 * query or fragment; anything else is ignored and `fallback` used. Like `geminiBase`, so a token can never be sent to another machine.
 */
export const spotifyBase = (raw, fallback) => {
  if (raw === undefined || raw === null || String(raw).trim() === '') return fallback
  try {
    const url = new URL(String(raw).trim())
    if (url.username || url.password || url.search || url.hash) return fallback
    if (url.protocol !== 'https:' && url.protocol !== 'http:') return fallback
    if (!['127.0.0.1', 'localhost', '[::1]'].includes(url.hostname)) return fallback
    return url.origin + url.pathname.replace(/\/+$/, '')
  } catch {
    return fallback
  }
}

/**
 * Opens an address with the program Windows keeps for it. The address goes as one argument of a fixed program (never through a
 * shell), and only Spotify's own sign-in page, a loopback address (practice runs) and `spotify:` links are ever opened.
 */
export const defaultOpenUrl = url =>
  new Promise((resolve, reject) => {
    if (typeof url !== 'string' || !/^(https:\/\/accounts\.spotify\.com\/|http:\/\/127\.0\.0\.1[:/]|spotify:)/u.test(url) || /[\s"<>^|]/u.test(url)) {
      reject(new Error('not an address Mini opens'))
      return
    }
    let child
    try {
      child = spawn('rundll32.exe', ['url.dll,FileProtocolHandler', url], { stdio: 'ignore', windowsHide: true })
    } catch {
      reject(new Error('could not open'))
      return
    }
    child.once('error', () => reject(new Error('could not open')))
    child.once('spawn', () => {
      child.unref()
      resolve()
    })
  })

/**
 * The one-shot server for the sign-in answer: 127.0.0.1 only, `/callback` only, closed after the first matching callback or
 * `timeoutMs`. With `state` given, a callback whose `state` is not that one is answered 404 and ignored (the server keeps waiting,
 * so a stray hit cannot use up the one answer). Resolves `{ port, result, close }`; `result` resolves with the answer's query
 * (URLSearchParams), or null when time ran out or `close()` was called first. It answers the browser with a plain page that holds
 * nothing of what was sent.
 */
export const defaultLoopbackServer = ({ timeoutMs = CALLBACK_MS, port = SPOTIFY_REDIRECT_PORT, state } = {}) =>
  new Promise((resolve, reject) => {
    let finish
    const result = new Promise(done => {
      finish = done
    })
    let timer = null
    let used = false
    const server = createServer((req, res) => {
      let url = null
      try {
        url = new URL(req.url ?? '/', 'http://127.0.0.1')
      } catch {}
      // Only the browser's own return, to the address given (a page on the web cannot aim a rebinding name at this), once, and
      // only the one to the request made here.
      if (
        used ||
        req.method !== 'GET' ||
        url === null ||
        url.pathname !== '/callback' ||
        !/^127\.0\.0\.1(:\d+)?$/u.test(String(req.headers.host ?? '')) ||
        (typeof state === 'string' && !same(url.searchParams.get('state') ?? '', state))
      ) {
        res.writeHead(404, { 'content-type': 'text/plain' })
        res.end('Not found')
        return
      }
      used = true
      res.writeHead(200, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store', 'referrer-policy': 'no-referrer', connection: 'close' })
      // The connections are cut only after the page has gone out, so the browser gets it.
      res.once('finish', close)
      res.end(PAGE)
      finish(url.searchParams)
    })
    const close = () => {
      clearTimeout(timer)
      finish(null)
      try {
        server.close()
        server.closeAllConnections?.()
      } catch {}
    }
    const listenOn = at => {
      server.once('error', error => {
        // 8898 is busy: any free port does for a PKCE request, as long as the path matches.
        if (error?.code === 'EADDRINUSE' && at !== 0) listenOn(0)
        else reject(new Error('could not listen'))
      })
      server.listen(at, '127.0.0.1', () => {
        timer = setTimeout(close, timeoutMs)
        timer.unref?.()
        resolve({ port: server.address().port, result, close })
      })
    }
    listenOn(port)
  })

const sleepFor = ms => new Promise(resolve => setTimeout(resolve, ms))

/**
 * Spotify for this PC. `clientId()` is the person's Client ID as the settings say now; `secrets` is the runtime's store; `fetch`,
 * `openUrl`, `now`, `sleep` and `listen` can be replaced (a practice run does). `apiBase` and `accountsBase` are Spotify's, unless a
 * practice server on this PC is named. `deviceWaitMs`/`devicePollMs` are how long and how often Spotify is waited for after it is
 * opened (15 s, 1 s).
 */
export const createSpotify = ({
  clientId,
  secrets,
  fetch = globalThis.fetch,
  openUrl = defaultOpenUrl,
  now = Date.now,
  sleep = sleepFor,
  listen = defaultLoopbackServer,
  apiBase = SPOTIFY_API,
  accountsBase = SPOTIFY_ACCOUNTS,
  deviceWaitMs = DEVICE_WAIT_MS,
  devicePollMs = DEVICE_POLL_MS,
  callbackMs = CALLBACK_MS,
  computerName = hostname,
}) => {
  // The last answer of `has('spotify-refresh')`, for what must be answered at once (the state).
  let known = false
  // The access token and when it ends: memory only. `generation` moves on at every disconnect so a late answer is dropped.
  let access = null
  let generation = 0
  let refreshing = null
  let pending = null

  const id = () => {
    const value = typeof clientId === 'function' ? clientId() : ''
    return typeof value === 'string' && ID.test(value) ? value : ''
  }

  /** A request to Spotify: `{ status, json }` (json is null when the body is not JSON). Failing to reach it is a Failure. */
  const send = async (url, init, sentence) => {
    let res
    let text
    try {
      res = await fetch(url, { ...init, signal: AbortSignal.timeout(REQUEST_MS) })
      text = await res.text()
    } catch {
      throw new Failure(sentence)
    }
    let json = null
    try {
      json = JSON.parse(text)
    } catch {}
    return { status: res.status, json }
  }

  const form = values => ({
    method: 'POST',
    headers: { 'content-type': 'application/x-www-form-urlencoded' },
    body: Object.entries(values)
      .map(([key, value]) => `${encodeURIComponent(key)}=${encodeURIComponent(value)}`)
      .join('&'),
  })

  const remember = answer => {
    access = { token: answer.access_token, until: now() + Math.max(60, Number(answer.expires_in) || 3600) * 1000 }
  }

  /** Whether a refresh token is stored (a store that cannot be reached leaves the last answer as it was). */
  const connected = async () => {
    try {
      known = await secrets.has('spotify-refresh')
    } catch {}
    return known
  }

  /** A new access token from the stored refresh token. */
  const refresh = async () => {
    const mine = generation
    const stored = await secrets.get('spotify-refresh').catch(() => null)
    if (!stored) throw new Failure(SPOTIFY_NOT_CONNECTED)
    const client = id()
    if (client === '') throw new Failure(SPOTIFY_NOT_CONNECTED)
    const { status, json } = await send(`${accountsBase}/api/token`, form({ grant_type: 'refresh_token', refresh_token: stored, client_id: client }), SPOTIFY_FAILED)
    // The refresh token was revoked or is not for this Client ID: signing in again is the only cure.
    if (status === 400 || status === 401) throw new Failure(SPOTIFY_REFUSED)
    if (status !== 200 || typeof json?.access_token !== 'string' || json.access_token === '') throw new Failure(SPOTIFY_FAILED)
    if (mine !== generation) throw new Failure(SPOTIFY_NOT_CONNECTED)
    remember(json)
    // Spotify may hand a new refresh token with it; when it does, that one is the one to keep.
    if (typeof json.refresh_token === 'string' && json.refresh_token !== '' && json.refresh_token !== stored) {
      await secrets.set('spotify-refresh', json.refresh_token).catch(() => {})
    }
  }

  const token = async force => {
    if (!force && access && now() < access.until - EARLY_MS) return access.token
    access = null
    refreshing ??= refresh().finally(() => {
      refreshing = null
    })
    await refreshing
    if (!access) throw new Failure(SPOTIFY_FAILED)
    return access.token
  }

  /** A call to the Web API with the access token; a 401 gets one fresh token and one more try. */
  const call = async (method, path, body) => {
    let again = false
    for (;;) {
      const bearer = await token(again)
      const answer = await send(
        `${apiBase}${path}`,
        { method, headers: { authorization: `Bearer ${bearer}`, ...(body ? { 'content-type': 'application/json' } : {}) }, ...(body ? { body: JSON.stringify(body) } : {}) },
        SPOTIFY_FAILED,
      )
      if (answer.status === 401 && !again) {
        again = true
        continue
      }
      if (answer.status === 401) throw new Failure(SPOTIFY_REFUSED)
      return answer
    }
  }

  const pickDevice = async () => {
    const { status, json } = await call('GET', '/v1/me/player/devices')
    if (status !== 200) throw new Failure(SPOTIFY_FAILED)
    const list = (Array.isArray(json?.devices) ? json.devices : []).filter(d => d && typeof d.id === 'string' && d.id !== '' && d.is_restricted !== true && String(d.type).toLowerCase() === 'computer')
    const mine = String(computerName() ?? '').toLowerCase()
    const named = mine === '' ? undefined : list.find(d => {
      const name = String(d.name ?? '').toLowerCase()
      return name === mine || (name.length >= 3 && (name.includes(mine) || mine.includes(name)))
    })
    return named ?? list.find(d => d.is_active === true) ?? list[0] ?? null
  }

  /** Spotify has just been opened: looks for this PC's device every `devicePollMs` for up to `deviceWaitMs`. */
  const waitForDevice = async () => {
    const start = now()
    while (now() - start < deviceWaitMs) {
      await sleep(devicePollMs)
      const device = await pickDevice()
      if (device) return device
    }
    return null
  }

  const play = async ({ query } = {}) => {
    const no = text => ({ ok: false, text })
    const wanted = clean(query, 100)
    if (wanted === '') return no('Say which song.')
    if (id() === '' || !(await connected())) return no(SPOTIFY_NOT_CONNECTED)
    try {
      const found = await call('GET', `/v1/search?q=${encodeURIComponent(wanted)}&type=track&limit=5`)
      if (found.status !== 200) return no(SPOTIFY_FAILED)
      // The first result that is a song (an album or anything else that came first is passed over).
      const track = (Array.isArray(found.json?.tracks?.items) ? found.json.tracks.items : []).find(
        item => item && typeof item.uri === 'string' && item.uri.startsWith('spotify:track:') && (item.type === undefined || item.type === 'track'),
      )
      if (!track) return no(SPOTIFY_NOTHING)

      let device = await pickDevice()
      if (!device) {
        await Promise.resolve(openUrl('spotify:')).catch(() => {})
        device = await waitForDevice()
        if (!device) return no(SPOTIFY_NOT_OPENED)
      }
      let answer = await call('PUT', `/v1/me/player/play?device_id=${encodeURIComponent(device.id)}`, { uris: [track.uri] })
      if (answer.status === 404) {
        // The device went away (or has only just come up): one more look, one more try.
        await sleep(devicePollMs)
        device = await pickDevice()
        if (!device) return no(SPOTIFY_NOT_OPENED)
        answer = await call('PUT', `/v1/me/player/play?device_id=${encodeURIComponent(device.id)}`, { uris: [track.uri] })
        if (answer.status === 404) return no(SPOTIFY_NOT_OPENED)
      }
      if (answer.status === 403) return no(SPOTIFY_PREMIUM)
      // Only a 204 means it started.
      if (answer.status !== 204) return no(SPOTIFY_FAILED)
      const title = clean(track.name, 200) || 'that song'
      const artist = clean((Array.isArray(track.artists) ? track.artists : []).slice(0, 3).map(a => clean(a?.name, 80)).filter(Boolean).join(', '), 200)
      return { ok: true, text: `Playing ${title}${artist ? ` by ${artist}` : ''} on Spotify.` }
    } catch (error) {
      return no(error instanceof Failure ? error.sentence : SPOTIFY_FAILED)
    }
  }

  const connect = async () => {
    if (pending) return BUSY
    const client = id()
    if (client === '') return NEEDS_ID
    const mine = generation
    const verifier = b64url(randomBytes(64))
    const challenge = b64url(createHash('sha256').update(verifier).digest())
    const state = b64url(randomBytes(16))
    let server
    try {
      server = await listen({ timeoutMs: callbackMs, state })
    } catch {
      return NO_BROWSER
    }
    pending = server
    try {
      const redirect = `http://127.0.0.1:${server.port}/callback`
      const query = [
        ['client_id', client],
        ['response_type', 'code'],
        ['redirect_uri', redirect],
        ['state', state],
        ['scope', SPOTIFY_SCOPES],
        ['code_challenge_method', 'S256'],
        ['code_challenge', challenge],
      ]
        .map(([key, value]) => `${key}=${encodeURIComponent(value)}`)
        .join('&')
      try {
        await openUrl(`${accountsBase}/authorize?${query}`)
      } catch {
        return NO_BROWSER
      }
      const answer = await server.result
      if (mine !== generation) return CANCELLED
      if (answer === null) return TIMED_OUT
      const code = answer.get('code')
      // One answer only, and only the one to the request made here.
      if (answer.has('error') || !code || !same(answer.get('state') ?? '', state)) return SPOTIFY_REFUSED
      const { status, json } = await send(
        `${accountsBase}/api/token`,
        form({ grant_type: 'authorization_code', code, redirect_uri: redirect, client_id: client, code_verifier: verifier }),
        NO_ANSWER,
      )
      if (status === 400 || status === 401) return SPOTIFY_REFUSED
      if (status !== 200 || typeof json?.access_token !== 'string' || typeof json?.refresh_token !== 'string' || json.refresh_token === '') return NO_ANSWER
      if (mine !== generation) return CANCELLED
      try {
        await secrets.set('spotify-refresh', json.refresh_token)
      } catch {
        return NOT_STORED
      }
      known = true
      remember(json)
      return CONNECTED
    } catch (error) {
      return error instanceof Failure ? error.sentence : NO_ANSWER
    } finally {
      server.close()
      pending = null
    }
  }

  const disconnect = async () => {
    generation += 1
    access = null
    pending?.close()
    await secrets.remove('spotify-refresh')
    known = false
  }

  return {
    connected,
    /** The last answer of `connected()`, for what must be answered at once. */
    get isConnected() {
      return known
    },
    connect,
    disconnect,
    /** Ends a sign-in that is waiting for the browser (the runtime is stopping). Keeps the sign-in already stored. */
    cancel() {
      generation += 1
      pending?.close()
    },
    play,
  }
}
