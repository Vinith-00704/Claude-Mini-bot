// A small client for Mini Hub, so the runtime can do phone actions (the phone's music) for Gemini and the bot.
//
// It is the runtime's own copy of what Claude's hub tools do (hooks/lib/hub.ts): the hub writes its port and the agent token to
// hub.json in its data folder (MINI_HUB_HOME, else MiniHub in the person's AppData) while it runs; this reads that file afresh for every call
// (a new hub has a new token), asks `POST /v1/actions`, and follows the ticket (`GET /v1/tickets/:id`) until the action ends. When the hub
// asks the owner first, it waits for the answer (up to 130 seconds). The hub's own no's become one plain sentence that names the thing.
//
// It talks only to 127.0.0.1 on the port in hub.json. The token is read into a local variable for one request and goes nowhere else:
// it is never logged, stored, returned, or put in a sentence or an error.

import { readFile } from 'node:fs/promises'
import { join } from 'node:path'

/**
 * How long an action may take: 130 seconds (the owner's answer included), and once the owner has said yes, or the phone asks the owner
 * itself, up to 100 seconds more, each at most once. Nothing waits past the sum, whatever the hub keeps saying.
 */
const WAIT_MS = 130_000
const RUNNING_MS = 100_000
/** The phone's own question to the owner (up to 2 minutes at the hub) is waited for too, once. */
const PHONE_QUESTION_MS = 125_000
const POLL_WAIT_MS = 2000
const GAP_MS = 250
const REQUEST_MS = 10_000
const MAX_TEXT = 300

export const HUB_DOWN = "The hub isn't running, so I can't reach the phone."
const HUB_KEY = "Mini Hub didn't accept Mini's key, so I can't reach the phone."
const STOPPED = "Mini is stopped in Mini Hub, so I can't use the phone."
const STOPPED_PHONE = 'Mini is stopped on the phone.'
const NOT_LINKED = "The phone isn't linked to the hub right now."
const WHICH_PHONE = "Mini Hub can't tell which phone to use (none is paired, or there are several)."
const NO_ANSWER_YET = "Mini Hub is still waiting for your answer, so I haven't done it."
const NOT_SURE = "The phone hasn't answered yet, so I can't say whether it happened."
const RESTARTED = "Mini Hub restarted while this was going on, so I can't say whether it happened."
const LOST = "Mini Hub stopped answering while this was going on, so I can't say whether it happened."
const ASKS_FIRST = "Mini Hub asks you first about music on the phone, so I'm not reading it in the background. Set Music on the phone to On (not Ask) in Mini Hub > Permissions."
// The phone itself asks its owner before each read: a background poll does not wait for (or repeat) that question.
const PHONE_ASKS_FIRST = 'Phone: set Music on the phone to On (not Ask) for the PC to read it.'

/** The switch a hub action is behind, as the hub's Permissions screen names it. */
const SWITCH = { media_now: 'Music on the phone', media_control: 'Controlling music on the phone', media_play: 'Controlling music on the phone' }

/** Text from the hub or the phone, made safe to show: no control characters, one line, cut short. */
const tidy = text =>
  typeof text === 'string'
    ? Array.from(text.normalize('NFKC').replace(/[\p{Cc}\p{Cf}\p{Cs}\p{Co}\p{Cn}]/gu, ' ').replace(/\s+/gu, ' ').trim()).slice(0, MAX_TEXT).join('')
    : ''

// `safe` is the sentence with no words of the hub's or the phone's in it (always one of the sentences above), for a caller that must
// not pass their words on (Gemini); `text` is for the person's screen and may carry them (cleaned).
const no = (why, text, safe = text) => ({ ok: false, why, text, safe })

/** The hub's data folder: the one given, else MINI_HUB_HOME, else MiniHub in AppData; null when none is known. */
const homeOf = given => {
  if (typeof given === 'string' && given !== '') return given
  const env = process.env.MINI_HUB_HOME
  if (env) return env
  return process.env.APPDATA ? join(process.env.APPDATA, 'MiniHub') : null
}

/**
 * `createHubClient({ home, fetch, now, sleep })`:
 * - `available()`: whether hub.json is there and holds a port and the agent token (the hub is running, as far as the file can tell).
 * - `act({ connector, name, device?, args? }, { ask?, onAsking?, signal? })`: `{ ok: true, data, text: '' }` when the action ran, else
 *   `{ ok: false, why, text }` with one plain sentence. `why` is 'hub-down', 'off' (a switch is off), 'denied' (the owner said no or did
 *   not answer), 'asking' (it needs the owner's yes and `ask: false` was given: nothing waits), 'waiting' (the owner has not answered
 *   yet), 'stopped', 'unlinked' (the phone is not there), 'unknown' (it may or may not have happened) or 'failed'.
 *   `safe` is the same sentence without any of the hub's or phone's own words. `onAsking()` is called when the hub starts asking the owner; what it returns, if a function, is called when that ends.
 */
export const createHubClient = ({ home, fetch: fetcher = globalThis.fetch, now = Date.now, sleep = ms => new Promise(resolve => setTimeout(resolve, ms).unref?.()) } = {}) => {
  const folder = homeOf(home)

  /** Where the running core listens and its agent token; null when hub.json is not there or not usable. */
  const readInfo = async () => {
    if (folder === null) return null
    try {
      const info = JSON.parse(await readFile(join(folder, 'hub.json'), 'utf8'))
      if (info === null || typeof info !== 'object') return null
      const { port, token } = info
      return Number.isInteger(port) && port > 0 && port < 65536 && typeof token === 'string' && token !== '' ? { port, token } : null
    } catch {
      return null
    }
  }

  /** One call to the core: `{ status, data }`, or null when it is not there. A 401 (a new hub, a new token) re-reads hub.json once. */
  const call = async (method, path, body, signal) => {
    let info = await readInfo()
    for (let attempt = 0; info !== null; attempt++) {
      let res
      let text
      try {
        res = await fetcher(`http://127.0.0.1:${info.port}${path}`, {
          method,
          // The hub never redirects: one that does is not the hub.
          redirect: 'error',
          headers: { authorization: `Bearer ${info.token}`, ...(body === undefined ? {} : { 'content-type': 'application/json' }) },
          body: body === undefined ? undefined : JSON.stringify(body),
          signal: signal ? AbortSignal.any([signal, AbortSignal.timeout(REQUEST_MS)]) : AbortSignal.timeout(REQUEST_MS),
        })
        text = await res.text()
      } catch {
        return null
      }
      if (res.status === 401) {
        if (attempt > 0) return { status: 401, data: {} }
        info = await readInfo()
        continue
      }
      let data = {}
      try {
        const parsed = JSON.parse(text || '{}')
        if (parsed !== null && typeof parsed === 'object' && !Array.isArray(parsed)) data = parsed
      } catch {}
      return { status: res.status, data }
    }
    return null
  }

  /** What a refusal or failure of the hub (or of the phone, through the hub) is, in one sentence. `from` is 'post' or 'ticket'. */
  const failure = (status, data, name, from) => {
    const code = typeof data.code === 'string' ? data.code : ''
    const said = tidy(data.error)
    if (status === 401) return no('hub-down', HUB_KEY)
    if (status === 423) return no('stopped', STOPPED)
    // A phone's own "stopped" comes back in a finished ticket: it is stopped on the phone, not in Mini Hub.
    if (code === 'stopped') return from === 'ticket' ? no('stopped', STOPPED_PHONE) : no('stopped', STOPPED)
    if (code === 'not-allowed') {
      if (from === 'ticket' && typeof data.scope !== 'string') {
        // The owner's answer to the hub's question.
        return /in time|did not answer/iu.test(said) ? no('denied', "You didn't answer Mini Hub's question in time, so I didn't do it.") : no('denied', 'You said no in Mini Hub, so I did not do it.')
      }
      // The phone's own switch says no: its words name which one.
      if (from === 'ticket' && said !== '') return no('off', said, "The phone's own switch for Mini is off.")
      return no('off', `${SWITCH[name] ?? 'That'} is off in Mini Hub's permissions.`)
    }
    if (code === 'offline' || code === 'timeout') return no('unlinked', code === 'timeout' ? "The phone didn't answer in time." : NOT_LINKED)
    if (code === 'bad-request' && /which (phone|device)/iu.test(said)) return no('unlinked', WHICH_PHONE)
    if (code === 'not-found') return no('unlinked', "Mini Hub doesn't know that phone.")
    return no('failed', said || "Mini Hub couldn't do that.", "Mini Hub couldn't do that.")
  }

  const available = async () => (await readInfo()) !== null

  const act = async ({ connector, name, device, args }, { ask = true, onAsking, signal } = {}) => {
    const first = await call('POST', '/v1/actions', { connector, name, ...(device === undefined ? {} : { device }), ...(args === undefined ? {} : { args }) }, signal)
    // Cancelled while the first call was under way: it may or may not have reached the hub.
    if (signal?.aborted) return no('unknown', NOT_SURE)
    if (first === null) return no('hub-down', HUB_DOWN)
    if (first.status === 200) return { ok: true, data: first.data, text: '' }
    if (first.status !== 202) return failure(first.status, first.data, name, 'post')
    const ticket = first.data.ticket
    if (typeof ticket !== 'string' || ticket === '') return no('failed', "Mini Hub couldn't do that.")
    let asking = first.data.waitingFor === 'approval'
    // A read that wants the owner's yes every time (a background poll) is not waited for: no one is there to answer it.
    if (asking && ask === false) return no('asking', ASKS_FIRST)

    let answered = false
    let release = null
    const start = now()
    let deadline = start + WAIT_MS
    // The hard end: the first wait and one extension, never more.
    const ceiling = start + WAIT_MS + RUNNING_MS
    const extend = ms => {
      deadline = Math.min(ceiling, Math.max(deadline, now() + ms))
    }
    let phoneAsked = false
    // A callback that throws is the caller's fault, not the hub's: it must not become a "hub down" sentence.
    const startAsking = () => {
      try {
        const done = onAsking?.()
        return typeof done === 'function' ? done : null
      } catch {
        return null
      }
    }
    const said = text => (answered ? `You said yes. ${text}` : text)
    const done = () => {
      if (typeof release === 'function') {
        try {
          release()
        } catch {}
      }
      release = null
    }
    try {
      if (asking) release = startAsking()
      for (;;) {
        if (signal?.aborted) return no('unknown', said(NOT_SURE))
        if (now() >= deadline) return asking && !answered ? no('waiting', NO_ANSWER_YET) : no('unknown', said(NOT_SURE))
        const polled = await call('GET', `/v1/tickets/${encodeURIComponent(ticket)}?wait=${POLL_WAIT_MS}`, undefined, signal)
        if (signal?.aborted) return no('unknown', said(NOT_SURE))
        // A hub that stops answering mid-wait may have done the work.
        if (polled === null) return no('unknown', said(LOST))
        // The hub keeps tickets in memory: one that is gone means it started again.
        if (polled.status === 404) return no('unknown', said(RESTARTED))
        if (polled.status >= 400) {
          const bad = failure(polled.status, polled.data, name, 'post')
          return { ...bad, text: said(bad.text), safe: said(bad.safe) }
        }
        const d = polled.data
        if (d.done === true) {
          if (d.ok === true) return { ok: true, data: d.data, text: '' }
          const bad = failure(200, d, name, 'ticket')
          return { ...bad, text: said(bad.text), safe: said(bad.safe) }
        }
        if (d.waitingFor === 'approval' && !asking) {
          asking = true
          release = startAsking()
        } else if (asking && !answered && d.waitingFor !== 'approval') {
          // The question is over and the answer was yes: the work runs now.
          answered = true
          done()
          extend(RUNNING_MS)
        }
        // A background read is not waited for while the phone asks the owner: no one is there to answer it, and each ask would be one more question on the phone.
        if (d.waitingFor === 'phone' && ask === false) return no('asking', PHONE_ASKS_FIRST)
        // The phone asks the owner itself (up to two minutes): that is waited for too.
        if (d.waitingFor === 'phone' && !phoneAsked) {
          phoneAsked = true
          extend(PHONE_QUESTION_MS)
        }
        await sleep(GAP_MS)
      }
    } finally {
      done()
    }
  }

  return { available, act }
}
