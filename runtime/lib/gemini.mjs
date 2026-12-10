// Google's Gemini, for talking only (chat and live voice). Nothing here acts on the PC: Gemini's tools are Mini's own small
// list, run by the router (router.mjs), and anything real is handed to Claude in the person's own words.
//
// The key lives in `secrets` alone (encrypted for this Windows user) and in memory while the runtime runs. It goes to Google
// in the `x-goog-api-key` header, never in an address. It is never logged and never put in a reply, the state, a notice or
// an error: every failure is one of a few plain sentences, never Google's own words or the address asked.
// `<dataDir>/gemini.json` keeps only the names of the models the key can use, and when they were checked.

import { readFile, rename, rm, writeFile } from 'node:fs/promises'

export const GEMINI_URL = 'https://generativelanguage.googleapis.com'
const API = '/v1beta'

export const KEY_REFUSED = 'The key was refused.'
export const NOT_ANSWERING = 'Gemini is not answering.'
export const QUOTA = "Gemini's free limit is used up for now."
export const NO_KEY = 'There is no Gemini key. Add one on the Voice page.'
export const NO_CHAT = "Your key can't chat."
export const NO_LIVE = "Your key can't do live voice."
const BAD_KEY = "That doesn't look like a Gemini key."
export const REMOVE_FAILED = "I couldn't remove the key. Close anything that may be using it and try again."

const CALL_MS = 20 * 1000
const MAX_REPLY_BYTES = 4 * 1024 * 1024
const MAX_PAGES = 5
// How many chat models Check tries before it gives up (a model the free tier cannot use answers 429, and a slow one can hang).
const MAX_PROBES = 4
// How long Check waits for one chat model's two-word answer. A model that hangs is passed over, so the whole check (the
// list and up to MAX_PROBES probes) stays inside the 45 seconds the Voice page waits for it.
const PROBE_MS = 8 * 1000
// A live talk's token: it starts one talk within a minute, and the talk can use it for half an hour (session resumption
// reconnects with the same token). After that the overlay asks for a new one.
const TOKEN_START_MS = 60 * 1000
const TOKEN_LIFE_MS = 30 * 60 * 1000
const MODEL_NAME = /^[a-z0-9][a-z0-9.\-]{0,80}$/

const fail = (status, error) => Object.assign(new Error(error), { status })

// ---- what Gemini is told, and its tools: one copy, for typed chat (router.mjs) and for Talk live (handed to the overlay) ----

export const GEMINI_SYSTEM = [
  "You are the voice of Mini, a small companion on the person's PC, for conversation only.",
  'Answer small talk and general knowledge questions yourself, briefly.',
  "For anything about the person's PC, phone, files, apps, the web, code or messages, and for anything that must be done or looked up, call ask_claude: Claude does the work, from the person's own words.",
  'Never say you did something you did not do: you only know what a tool result tells you. When you are unsure, call ask_claude.',
  "Mini's own tools (to-dos, calendar, focus, reminders, music, undo) show their results on the screen. You never see to-do, calendar or song text, so never repeat or guess it.",
  'After ask_claude, or after a tool says it was sent to Claude, say one short line such as "On it, I\'ve passed that to Claude." If a tool says only the owner can ask, say "Sorry, only the owner can ask me to do that."',
  'Answer in the language the person speaks.',
].join(' ')

export const GEMINI_TOOLS = [
  {
    name: 'ask_claude',
    description: "Hand the person's request to Claude, Mini's assistant on this PC. Use it for anything about their PC, phone, files, apps, the web, code or messages, and anything that must be done or looked up. It takes nothing: Claude gets the person's own words.",
  },
  {
    name: 'todo_add',
    description: "Add a to-do to the person's list.",
    parameters: {
      type: 'object',
      properties: {
        text: { type: 'string', description: 'The to-do in the words the person used, at most 300 characters.' },
        due: { type: 'string', description: 'When it is due, if the person said: "17:30", "in 20 minutes" or "2026-11-20 17:30". Leave it out otherwise.' },
      },
      required: ['text'],
    },
  },
  { name: 'todo_list', description: "Show the person their open to-dos on the screen. You will not see them." },
  {
    name: 'todo_done',
    description: 'Tick off one of the to-dos.',
    parameters: {
      type: 'object',
      properties: { which: { type: 'string', description: "The to-do's number in the list shown on the screen, or its words as the person said them." } },
      required: ['which'],
    },
  },
  { name: 'calendar_today', description: "Show the person today's events on the screen. You will not see them." },
  {
    name: 'focus_start',
    description: 'Start focus mode: Mini keeps quiet about what can wait.',
    parameters: {
      type: 'object',
      properties: { minutes: { type: 'integer', description: 'How long, 1 to 240 minutes, or 0 for until the person stops it. Leave it out for their usual length.' } },
    },
  },
  { name: 'focus_stop', description: 'End focus mode.' },
  {
    name: 'remind_me',
    description: 'Set a reminder Mini shows once, at one time.',
    parameters: {
      type: 'object',
      properties: {
        text: { type: 'string', description: 'What to remind the person of, in their words.' },
        when: { type: 'string', description: 'One time: "17:30", "in 20 minutes" or "2026-11-20 17:30".' },
      },
      required: ['text', 'when'],
    },
  },
  { name: 'music_now', description: 'Show the person what is playing on the screen. You will not see it.' },
  {
    name: 'music_control',
    description: 'Play, pause, skip to the next song or go back to the previous one, on what is playing now.',
    parameters: {
      type: 'object',
      properties: {
        action: { type: 'string', enum: ['play', 'pause', 'next', 'previous'], description: 'play resumes, pause stops for now, next skips ahead, previous goes back.' },
        device: { type: 'string', enum: ['pc', 'phone'], description: 'Only if the person said which device. Leave it out otherwise.' },
      },
      required: ['action'],
    },
  },
  {
    name: 'music_play',
    description: 'Play a song by name. Pass only what the person asked for: the song (and artist if they said it), the app if they named one, the device if they named one. Leave out anything they did not say.',
    parameters: {
      type: 'object',
      properties: {
        query: { type: 'string', description: 'The song, and the artist if the person said it, in their words, for example "Starboy" or "Starboy by The Weeknd".' },
        app: { type: 'string', description: 'The music app, only if the person named one: "Spotify", "YouTube Music", "Apple Music".' },
        device: { type: 'string', enum: ['pc', 'phone'], description: 'Only if the person said which device. Leave it out otherwise.' },
      },
      required: ['query'],
    },
  },
  { name: 'undo_last', description: 'Undo the last change Mini made to itself (its look, settings, to-dos, focus).' },
]

/**
 * The base address to use. Google's, unless `MINI_BOT_GEMINI_URL` names a practice server on this PC (http or https on
 * 127.0.0.1, localhost or ::1, with no name, password, query or fragment). Anything else is ignored, without a word logged:
 * the runtime inherits the environment of whatever starts it, and the key must never be sent to another machine.
 */
export const geminiBase = raw => {
  if (raw === undefined || raw === null || String(raw).trim() === '') return GEMINI_URL
  try {
    const url = new URL(String(raw).trim())
    if (url.username || url.password || url.search || url.hash) return GEMINI_URL
    if (url.protocol !== 'https:' && url.protocol !== 'http:') return GEMINI_URL
    if (!['127.0.0.1', 'localhost', '[::1]'].includes(url.hostname)) return GEMINI_URL
    return url.origin + url.pathname.replace(/\/+$/, '')
  } catch {
    return GEMINI_URL
  }
}

/** Version of a model's name, for choosing the newest ("gemini-3.8-flash" is 3.8). */
const versionOf = name => {
  const match = /^gemini-(\d+(?:\.\d+)?)/.exec(name)
  return match ? Number(match[1]) : 0
}
const isPreview = name => /preview|exp|latest/.test(name)
// Never a model that makes pictures (no image generation anywhere), speech only, embeddings, or a paid-only family.
const NOT_FOR_TALK = /image|imagen|tts|embedding|transcribe|translate|robotics|computer-use|aqa|veo|lyria|banana/

const rank = (a, b) => Number(isPreview(a)) - Number(isPreview(b)) || versionOf(b) - versionOf(a) || a.length - b.length || (a < b ? -1 : 1)

/** The chat models worth trying, best first: Flash-class models (free tier), stable before preview, newest first, then Flash-Lite. */
export const chatCandidates = models => {
  const usable = models.filter(m => m.methods.includes('generateContent') && !m.methods.includes('bidiGenerateContent') && !NOT_FOR_TALK.test(m.name) && !/live|native-audio/.test(m.name))
  const flash = usable.filter(m => /flash/.test(m.name) && !/lite/.test(m.name)).map(m => m.name).sort(rank)
  const lite = usable.filter(m => /flash-lite/.test(m.name)).map(m => m.name).sort(rank)
  return [...flash, ...lite]
}

/** The live (voice) model to use, or null: one the key can open a live talk with, stable before preview, newest first. */
export const liveCandidate = models => {
  const live = models
    .filter(m => (m.methods.includes('bidiGenerateContent') || /-live|native-audio/.test(m.name)) && !NOT_FOR_TALK.test(m.name))
    .map(m => m.name)
  // A slower "extended thinking" model only when nothing else is there.
  const quick = live.filter(n => !/extended-thinking/.test(n))
  return [...(quick.length > 0 ? quick : live)].sort(rank)[0] ?? null
}

/** What a live talk is set up with (Google's `bidiGenerateContentSetup`): the token is locked to it. */
export const liveSetup = model => ({
  model: `models/${model}`,
  generationConfig: { responseModalities: ['AUDIO'] },
  systemInstruction: { parts: [{ text: GEMINI_SYSTEM }] },
  tools: [{ functionDeclarations: GEMINI_TOOLS }],
  inputAudioTranscription: {},
  outputAudioTranscription: {},
  contextWindowCompression: { slidingWindow: {} },
  sessionResumption: {},
})

/**
 * `secrets` is the runtime's Secrets (the key is `gemini-key`); `file` is `<dataDir>/gemini.json`; `baseUrl` is Google's
 * unless `MINI_BOT_GEMINI_URL` says otherwise (see geminiBase); `fetch` and `now` can be replaced.
 */
export const createGemini = ({ secrets, fetch = globalThis.fetch, baseUrl = GEMINI_URL, now = Date.now, file = null }) => {
  const base = geminiBase(baseUrl)
  let keyPresent = false
  let plainKey = null
  let models = { chatModel: null, liveModel: null, checkedAt: null }

  const saveModels = async next => {
    models = next
    if (!file) return
    const temp = `${file}.${process.pid}.tmp`
    await writeFile(temp, JSON.stringify(models))
      .then(() => rename(temp, file))
      .catch(() => {})
  }

  const load = async () => {
    try {
      keyPresent = await secrets.has('gemini-key')
    } catch {
      keyPresent = false
    }
    if (!file) return
    try {
      const stored = JSON.parse(await readFile(file, 'utf8'))
      const name = v => (typeof v === 'string' && MODEL_NAME.test(v) ? v : null)
      models = { chatModel: name(stored?.chatModel), liveModel: name(stored?.liveModel), checkedAt: Number.isFinite(stored?.checkedAt) ? stored.checkedAt : null }
    } catch {}
  }

  const hasKey = async () => {
    try {
      keyPresent = await secrets.has('gemini-key')
    } catch {
      keyPresent = false
    }
    return keyPresent
  }

  const key = async () => {
    if (plainKey) return plainKey
    let stored
    try {
      stored = await secrets.get('gemini-key')
    } catch {
      throw fail(409, 'The Gemini key could not be read. Add it again on the Voice page.')
    }
    if (!stored) throw fail(409, NO_KEY)
    plainKey = stored
    return plainKey
  }

  const setKey = async raw => {
    const given = typeof raw === 'string' ? raw.trim() : ''
    if (given.length < 20 || given.length > 200 || !/^[\x21-\x7e]+$/.test(given)) throw fail(400, BAD_KEY)
    try {
      await secrets.set('gemini-key', given)
    } catch {
      throw fail(500, 'The key could not be stored.')
    }
    plainKey = given
    keyPresent = true
    // The models found for another key say nothing about this one.
    await saveModels({ chatModel: null, liveModel: null, checkedAt: null })
  }

  /**
   * Removes the key, and says so only when it is gone: the file is looked for again afterwards. While it is still there (a
   * delete Windows refused, a file that cannot be looked at), the key counts as kept and is used as before, and the person is
   * told plainly.
   */
  const removeKey = async () => {
    await secrets.remove('gemini-key').catch(() => {})
    let still
    try {
      still = await secrets.has('gemini-key')
    } catch {
      still = true
    }
    if (still) {
      keyPresent = true
      throw fail(500, REMOVE_FAILED)
    }
    plainKey = null
    keyPresent = false
    models = { chatModel: null, liveModel: null, checkedAt: null }
    if (file) await rm(file, { force: true }).catch(() => {})
  }

  /**
   * One call to Google. The answer's JSON, or an error with one of the plain sentences above: never the address, the key,
   * or what Google said.
   */
  const call = async (method, path, body, signal, waitMs = CALL_MS) => {
    if (base === null) throw fail(502, NOT_ANSWERING)
    const secret = await key()
    const timeout = AbortSignal.timeout(waitMs)
    let response
    let text
    try {
      response = await fetch(base + API + path, {
        method,
        headers: { 'x-goog-api-key': secret, ...(body === undefined ? {} : { 'content-type': 'application/json' }) },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
        redirect: 'error',
      })
      text = await response.text()
    } catch (error) {
      // A call that ran out of time is told apart from one that failed, so Check can pass over a model that hangs.
      throw Object.assign(fail(502, NOT_ANSWERING), { timedOut: error?.name === 'TimeoutError' })
    }
    let parsed = null
    try {
      parsed = text.length <= MAX_REPLY_BYTES ? JSON.parse(text) : null
    } catch {}
    if (response.ok) {
      if (parsed === null || typeof parsed !== 'object') throw fail(502, NOT_ANSWERING)
      return parsed
    }
    const reason = JSON.stringify(parsed?.error?.details ?? '') + String(parsed?.error?.status ?? '')
    if (response.status === 401 || (response.status === 400 && /API_KEY_INVALID|API_KEY/.test(reason))) throw fail(502, KEY_REFUSED)
    if (response.status === 403 && /API_KEY|SERVICE_DISABLED/.test(reason)) throw fail(502, KEY_REFUSED)
    if (response.status === 429) throw Object.assign(fail(502, QUOTA), { quota: true })
    throw Object.assign(fail(502, NOT_ANSWERING), { refusedWith: response.status })
  }

  /** Every model the key can use, by its short name, with the methods it takes. */
  const listModels = async () => {
    const found = []
    let page = ''
    for (let i = 0; i < MAX_PAGES; i++) {
      const answer = await call('GET', `/models?pageSize=1000${page ? `&pageToken=${encodeURIComponent(page)}` : ''}`)
      for (const m of Array.isArray(answer.models) ? answer.models : []) {
        const name = typeof m?.name === 'string' ? m.name.replace(/^models\//, '') : ''
        if (!MODEL_NAME.test(name)) continue
        found.push({ name, methods: Array.isArray(m.supportedGenerationMethods) ? m.supportedGenerationMethods.filter(x => typeof x === 'string') : [] })
      }
      page = typeof answer.nextPageToken === 'string' ? answer.nextPageToken : ''
      if (!page) break
    }
    return found
  }

  /**
   * Check: lists what the key can use and chooses the chat model (tried with a fixed two-word question, so one the free tier
   * cannot use is passed over) and the live model. Only the names are kept.
   */
  const check = async () => {
    if (!(await hasKey())) return { ok: false, message: NO_KEY }
    let found
    try {
      found = await listModels()
    } catch (error) {
      return { ok: false, message: error.status ? error.message : NOT_ANSWERING }
    }
    let chatModel = null
    let slow = false
    for (const name of chatCandidates(found).slice(0, MAX_PROBES)) {
      try {
        await call('POST', `/models/${name}:generateContent`, { contents: [{ role: 'user', parts: [{ text: 'Say OK.' }] }], generationConfig: { maxOutputTokens: 16 } }, undefined, PROBE_MS)
        chatModel = name
        break
      } catch (error) {
        // A model the free tier does not cover answers 429 (or refuses it), one that hangs runs out of time, and one in high
        // demand answers 503 ("UNAVAILABLE"): the next one is tried. A refusal of the key itself, or a call that never got an
        // answer from Google at all, ends the check.
        if (error.timedOut || error.refusedWith >= 500) slow = true
        if (error.quota || error.timedOut || typeof error.refusedWith === 'number') continue
        return { ok: false, message: error.message }
      }
    }
    const liveModel = liveCandidate(found)
    await saveModels({ chatModel, liveModel, checkedAt: now() })
    const lines = []
    if (!chatModel) lines.push(slow ? NOT_ANSWERING : NO_CHAT)
    if (!liveModel) lines.push(NO_LIVE)
    return {
      ok: chatModel !== null || liveModel !== null,
      ...(chatModel ? { chatModel } : {}),
      ...(liveModel ? { liveModel } : {}),
      message: lines.length > 0 ? lines.join(' ') : 'Your key works for chat and live voice.',
    }
  }

  /** The chat model, checked first when nothing has been chosen yet. */
  const chatModelNow = async () => {
    if (!models.chatModel && !models.checkedAt) await check()
    if (!models.chatModel) throw fail(409, NO_CHAT)
    return models.chatModel
  }

  /**
   * One turn of typed chat. `messages` are Gemini's `contents` (the person's words, Gemini's own turns, and the results of its
   * tools); `tools` its function declarations. Answers with Gemini's words, its function calls, and its turn as it came (to be
   * sent back unchanged with the results: it may carry a thought signature).
   */
  const chat = async ({ messages, tools = GEMINI_TOOLS, system = GEMINI_SYSTEM, signal } = {}) => {
    const model = await chatModelNow()
    const answer = await call('POST', `/models/${model}:generateContent`, {
      systemInstruction: { parts: [{ text: system }] },
      contents: messages,
      ...(tools && tools.length > 0 ? { tools: [{ functionDeclarations: tools }], toolConfig: { functionCallingConfig: { mode: 'AUTO' } } } : {}),
    }, signal)
    const turn = answer?.candidates?.[0]?.content
    const parts = Array.isArray(turn?.parts) ? turn.parts : []
    const text = parts.filter(p => typeof p?.text === 'string' && p.thought !== true).map(p => p.text).join('').trim()
    const calls = parts
      .filter(p => p?.functionCall && typeof p.functionCall.name === 'string')
      .map(p => ({ name: p.functionCall.name, args: p.functionCall.args && typeof p.functionCall.args === 'object' ? p.functionCall.args : {}, ...(typeof p.functionCall.id === 'string' ? { id: p.functionCall.id } : {}) }))
    if (text === '' && calls.length === 0) throw fail(502, NOT_ANSWERING)
    return { ...(text ? { text } : {}), ...(calls[0] ? { call: calls[0] } : {}), calls, turn: { role: 'model', parts } }
  }

  /**
   * What the overlay needs to open one live talk: a short-lived token locked to the live model and its setup (Google's
   * ephemeral tokens), or, when the key cannot make one, the key itself (`kind: 'key'`) for the overlay to hold in memory
   * for that one talk. With the setup, tools and system instruction to use, and the WebSocket address (holding no secret).
   */
  const liveToken = async () => {
    if (!models.liveModel && !models.checkedAt) await check()
    const model = models.liveModel
    if (!model) throw fail(409, NO_LIVE)
    const setup = liveSetup(model)
    const at = now()
    const ws = base === null ? null : base.replace(/^http/, 'ws') + '/ws/google.ai.generativelanguage.v1beta.GenerativeService.'
    const common = { model, tools: GEMINI_TOOLS, system: GEMINI_SYSTEM, setup }
    try {
      const made = await call('POST', '/auth_tokens', {
        uses: 1,
        expireTime: new Date(at + TOKEN_LIFE_MS).toISOString(),
        newSessionExpireTime: new Date(at + TOKEN_START_MS).toISOString(),
        bidiGenerateContentSetup: setup,
      })
      if (typeof made.name !== 'string' || made.name === '') throw fail(502, NOT_ANSWERING)
      return { kind: 'ephemeral', secret: made.name, expiresAt: at + TOKEN_LIFE_MS, url: ws && ws + 'BidiGenerateContentConstrained', ...common }
    } catch (error) {
      // Google would not make a token for this key (not a refused key, not a quota, not silence): the key itself, for one talk.
      if (error.refusedWith >= 400 && error.refusedWith < 500) return { kind: 'key', secret: await key(), expiresAt: at + TOKEN_LIFE_MS, url: ws && ws + 'BidiGenerateContent', ...common }
      throw error
    }
  }

  return {
    load,
    hasKey,
    setKey,
    removeKey,
    check,
    chat,
    liveToken,
    /** Names and times only: what the state shows. */
    snapshot: () => ({ keyPresent, chatModel: models.chatModel, liveModel: models.liveModel, checkedAt: models.checkedAt }),
  }
}
