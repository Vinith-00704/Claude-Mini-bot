// The front door: who answers a message, Gemini or Claude, and the tools Gemini may use.
//
// A typed message goes to Gemini only when everything allows it: Quick chat is really on (the person's setting and the
// `gemini` allowance, read from `quickChatOn()`, never worked out here), a key is kept, nothing is attached, it is not a
// slash command and does not start with "Claude," or "Claude:", it was typed (not spoken, not a routine), and Claude is not
// busy and has not replied in the last 5 minutes (a message starting with "Gemini," or "Gemini:" skips that last rule).
// Everything else goes to Claude exactly as before.
//
// Gemini sees only what the person typed (or, in a live talk, said) and the bare results of its tools. Its one real tool,
// `ask_claude`, takes no words from Gemini: the person's own words are queued for Mini's own session. Mini's own tools touch
// only Mini's own data; what they show (to-dos, events) goes to the person's screen, and Gemini is told only "shown to the
// person", so no to-do or event text, which other people may have written, ever reaches Google or steers its tools.
// In a live talk, once a voiceprint exists and voice ID is on, only the owner's voice gets any tool.

import { randomUUID } from 'node:crypto'
import { GEMINI_SYSTEM, GEMINI_TOOLS } from './gemini.mjs'
import { MUSIC_CONTROL_OFF, MUSIC_SHOW_OFF } from './music.mjs'
import { MAX_PROMPT, SWITCH_ON_SESSION } from './prompts.mjs'
import { parseDue } from './todos.mjs'

const fail = (status, error) => Object.assign(new Error(error), { status })

// Typed messages stay with Claude this long after its last reply.
export const STAY_WITH_CLAUDE_MS = 5 * 60 * 1000
export const GEMINI_FAILED = "Gemini isn't answering, so I sent that to Claude."
export const GEMINI_STOPPED = "Gemini stopped answering after I'd done part of that. Check what happened, then ask again."
export const ONLY_OWNER = 'Only the owner can ask me to do that.'
export const TOOL_NAMES = GEMINI_TOOLS.map(t => t.name)
export const SPEAKERS = ['owner', 'other', 'unsure', 'none']
export const TALK_NEEDS_YES = 'Talk live needs your yes first.'
const SHOWN = 'shown to the person'
const DONE = 'done'
const SENT = 'sent to Claude'
// What is put in front of the person's own words when a song request goes to Mini's Claude session (the words follow it unchanged).
export const MUSIC_HANDOFF = 'This is a music request. Use computer_start with the music app listed. '
// The words that mean one music control, matched whole (trimmed, any case) and nothing else: "pause" but never "pause the timer".
export const QUICK_WORDS = Object.freeze({
  pause: 'pause',
  'pause the music': 'pause',
  play: 'play',
  resume: 'play',
  next: 'next',
  'next song': 'next',
  skip: 'next',
  previous: 'previous',
  'previous song': 'previous',
  'go back': 'previous',
})
const MAX_MUSIC_LINES = 5
// A few rounds of tools in one turn, then Gemini must answer.
const MAX_ROUNDS = 4
// The typed conversation Gemini remembers: the last few lines, forgotten after a quiet spell.
const HISTORY_KEEP = 12
const HISTORY_QUIET_MS = 10 * 60 * 1000
const MAX_SHOWN_LINES = 20
// How much of a message that was not handed over is shown back to the person.
const NOT_HANDED_SHOW = 300

// Before any prefix is looked at, the words are read as a person sees them: compatibility forms folded (full-width letters and
// punctuation, NFKC), invisible format and direction characters taken out, leading space dropped. Only for the checks: the
// words sent are the person's own.
const INVISIBLE = /[​-‏‪-‮⁠-⁤﻿\p{Cf}]/gu
export const asSeen = text => text.normalize('NFKC').replace(INVISIBLE, '').replace(/^\s+/u, '')
// A name followed by one of these is addressed to it ("Claude, ...", "Gemini: ..."): , : ; and their full-width forms, 、 and a full stop.
const NAME_MARK = '[,:;\\uFF0C\\uFF1A\\uFF1B\\u3001.\\u3002\\uFF0E]'
const addressedTo = (seen, name) => new RegExp(`^${name}\\s*${NAME_MARK}`, 'iu').test(seen)
// Anything that even looks like Claude's name first stays with Claude (when in doubt, Claude): its name as the first word.
const looksLikeClaude = seen => addressedTo(seen, 'claude') || /^claude(?![\p{L}\p{N}])/iu.test(seen)

/** One plain line for a time today, or a date and time. */
const timeOf = (ms, now) => {
  const when = new Date(ms)
  const today = new Date(now).toDateString() === when.toDateString()
  return today ? when.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : when.toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })
}

/** A tool's failure in a plain sentence: our own refusals say why (they hold no data); anything else says only that it failed. */
const failed = error => `failed: ${error?.status && typeof error.message === 'string' ? error.message : "that didn't work."}`

/**
 * `gemini` (gemini.mjs); `prompts` (only its `size`); `activity`; `config()` the settings now; `quickChatOn()` the runtime's
 * one answer to whether Quick chat is on; `trust`; `isEnrolled()` whether a voiceprint is kept; the stores `todos`, `calendar`,
 * `focus`; `undo.last()` takes back the newest change ({ undone } or { refused }); `routines` `{ check, add }` (add notes it for
 * undo); `music` (music.mjs: `controlAllowed`, `snapshot()`, `controlResult()`, `play()`, `remember()`); `toClaude(prompt)` sends a prompt as the bot always has; `toMain(prompt)` queues it for Mini's own session alone;
 * `notify(text)` says one thing in the bot.
 */
export const createRouter = ({ gemini, prompts, activity, config, quickChatOn, trust, isEnrolled, todos, calendar, focus, undo, routines, music, toClaude, toMain, notify = () => {}, now = Date.now }) => {
  let history = []
  let heardAt = 0
  let chain = Promise.resolve()

  /** Whether typed messages stay with Claude now: it is busy, something waits for it, or it replied less than 5 minutes ago. */
  const withClaude = () => {
    const claude = activity.claude()
    return claude.busy || prompts.size > 0 || (claude.endedAt > 0 && now() - claude.endedAt < STAY_WITH_CLAUDE_MS)
  }

  /** Whether this typed message may go to Gemini. Nothing is sent anywhere while this is worked out. */
  const forGemini = async ({ text, attachments, source, claudeOnly }) => {
    // Written for Claude by the bot itself (Teach, Customize, a picture to summarize, what was spoken): never through Gemini.
    if (claudeOnly === true) return false
    if (!quickChatOn()) return false
    if (source !== 'text') return false
    if (attachments !== undefined && attachments !== null && !(Array.isArray(attachments) && attachments.length === 0)) return false
    if (typeof text !== 'string') return false
    const words = text.trim()
    if (words === '' || words.length > MAX_PROMPT) return false
    const seen = asSeen(words)
    if (seen === '' || seen.startsWith('/') || looksLikeClaude(seen)) return false
    if (!addressedTo(seen, 'gemini') && withClaude()) return false
    return await gemini.hasKey()
  }

  // ---- the tools, the same for typed chat and a live talk ----

  const openTodos = () => todos.list().filter(t => t.doneAt === null)

  /** An optional argument: left out, null and empty all mean "not said". */
  const given = value => (value === undefined || value === null || value === '' ? undefined : value)

  /** Runs one of Gemini's tools. `{ result }` is all Gemini is told; `shown` goes to the person's screen alone. */
  const runTool = async (name, args, { words, source, id, handed = false }) => {
    const a = args && typeof args === 'object' && !Array.isArray(args) ? args : {}
    try {
      switch (name) {
        case 'ask_claude': {
          const original = typeof words === 'string' ? words.trim() : ''
          if (original === '') return { result: "failed: I didn't catch what to hand over. Say it again." }
          let item
          try {
            item = toMain({ text: original, source, ...(id ? { id } : {}) })
          } catch (error) {
            // Not handed over: Gemini is told so, and so is the person (typed chat shows it, see `answer`).
            const why = error?.status && typeof error.message === 'string' ? error.message : "it didn't go through."
            return { result: failed(error), handFailed: why }
          }
          return { result: SENT, promptId: item.id }
        }
        case 'todo_add': {
          todos.add({ text: a.text, due: parseDue(a.due, now()) })
          return { result: DONE, shown: 'Added to your to-dos.' }
        }
        case 'todo_list': {
          const open = openTodos()
          const lines = open.slice(0, MAX_SHOWN_LINES).map((t, i) => `${i + 1}. ${t.text}${t.due ? ` (${timeOf(t.due, now())})` : ''}`)
          if (open.length > MAX_SHOWN_LINES) lines.push(`and ${open.length - MAX_SHOWN_LINES} more`)
          return { result: SHOWN, shown: open.length === 0 ? 'Nothing on your to-do list.' : ['Your to-dos:', ...lines].join('\n') }
        }
        case 'todo_done': {
          const which = typeof a.which === 'string' ? a.which.trim() : typeof a.which === 'number' ? String(a.which) : ''
          const open = openTodos()
          let hit = null
          if (/^\d{1,3}$/.test(which)) hit = open[Number(which) - 1] ?? null
          else if (which !== '') {
            const want = which.toLowerCase()
            const exact = open.filter(t => t.text.toLowerCase() === want)
            const part = open.filter(t => t.text.toLowerCase().includes(want))
            hit = exact.length === 1 ? exact[0] : exact.length === 0 && part.length === 1 ? part[0] : null
          }
          if (!hit) return { result: "failed: I couldn't tell which to-do that is." }
          todos.done(hit.id)
          return { result: DONE, shown: 'Ticked off.' }
        }
        case 'calendar_today': {
          if (!calendar.isLinked) return { result: 'failed: No calendar is linked.' }
          const events = await calendar.today()
          const lines = events.slice(0, MAX_SHOWN_LINES).map(e => `${e.allDay ? 'All day' : timeOf(e.start, now())}  ${e.title}`)
          if (events.length > MAX_SHOWN_LINES) lines.push(`and ${events.length - MAX_SHOWN_LINES} more`)
          return { result: SHOWN, shown: events.length === 0 ? 'Nothing on your calendar today.' : ["Today's events:", ...lines].join('\n') }
        }
        case 'focus_start': {
          const minutes = a.minutes === undefined || a.minutes === null ? undefined : Number(a.minutes)
          const on = focus.start({ minutes })
          return { result: DONE, shown: on.until ? `Focus is on until ${timeOf(on.until, now())}.` : 'Focus is on until you stop it.' }
        }
        case 'focus_stop': {
          focus.stop()
          return { result: DONE, shown: 'Focus is off.' }
        }
        case 'remind_me': {
          const checked = routines.check({ kind: 'say', text: a.text, when: a.when })
          if (typeof checked.when?.once !== 'number') return { result: 'failed: A reminder from me is for one time only, such as "in 20 minutes" or "17:30".' }
          const routine = routines.add(checked)
          return { result: DONE, shown: `Reminder set for ${routine.when}.` }
        }
        case 'music_now': {
          // Titles and artists are other people's words: they go to the person's screen and never into `result`.
          if (!(music.snapshot().on && config().music.show === true && trust.get('music') === true)) return { result: `failed: ${MUSIC_SHOW_OFF}`, shown: MUSIC_SHOW_OFF }
          const rows = music.snapshot().now.filter(row => row.status !== 'stopped').slice(0, MAX_MUSIC_LINES)
          const lines = rows.map(row => `${row.status === 'playing' ? 'Playing now' : 'Paused'}: ${[row.title, row.artist].filter(Boolean).join(' – ') || 'Unknown song'} (${row.app}${row.device === 'phone' ? ' on the phone' : ''})`)
          return { result: SHOWN, shown: lines.length === 0 ? 'Nothing is playing.' : lines.join('\n') }
        }
        case 'music_control': {
          if (!music.controlAllowed) return { result: `failed: ${MUSIC_CONTROL_OFF}`, shown: MUSIC_CONTROL_OFF }
          const done = await music.controlResult(a.action, { device: given(a.device) })
          // Gemini is told done, or a sentence that holds no title; the sentence for the person may hold one.
          return done.ok ? { result: DONE, shown: done.text } : { result: `failed: ${done.safe}`, shown: done.text }
        }
        case 'music_play': {
          if (!music.controlAllowed) return { result: `failed: ${MUSIC_CONTROL_OFF}`, shown: MUSIC_CONTROL_OFF }
          const played = await music.play({ query: typeof a.query === 'string' ? a.query : '', app: typeof a.app === 'string' ? a.app : undefined, device: given(a.device) })
          // Gemini is told 'playing' or a sentence with no title and none of the phone's own words (`safe`); the screen gets `text`.
          if (!played.handoff) return played.ok ? { result: 'playing', shown: played.text } : { result: `failed: ${played.safe ?? played.text}`, shown: played.text }
          // Any other app: the person's own words go to Mini's own session, as ask_claude does, with one fixed line in front.
          const original = typeof words === 'string' ? words.trim() : ''
          if (original === '') return { result: "failed: I didn't catch what to hand over. Say it again." }
          if (handed) return { result: SENT }
          let item
          try {
            item = toMain({ text: MUSIC_HANDOFF + original, source, ...(id ? { id } : {}) })
          } catch (error) {
            const why = error?.status && typeof error.message === 'string' ? error.message : "it didn't go through."
            return { result: failed(error), handFailed: why }
          }
          music.remember(played.handoff)
          return { result: SENT, promptId: item.id }
        }
        case 'undo_last': {
          const outcome = await undo.last()
          if (outcome.refused) return { result: `failed: ${outcome.refused}`, shown: outcome.refused }
          return { result: DONE, shown: `Undone: ${outcome.undone}` }
        }
        default:
          return { result: 'failed: There is no such tool.' }
      }
    } catch (error) {
      return { result: failed(error) }
    }
  }

  // ---- typed chat ----

  const remember = (role, text) => {
    if (typeof text !== 'string' || text.trim() === '') return
    history = [...history, { role, parts: [{ text: text.slice(0, MAX_PROMPT) }] }].slice(-HISTORY_KEEP)
    // A conversation starts with the person's words.
    while (history.length > 0 && history[0].role !== 'user') history = history.slice(1)
  }

  /** Whether the bot still shows this message's turn (nothing newer has taken its place). */
  const isShowing = id => activity.snapshot().id === id

  /** One typed message, answered by Gemini. Any failure before a hand-off: one notice, and the message goes to Claude as before. */
  const answer = async (id, text) => {
    if (now() - heardAt > HISTORY_QUIET_MS) history = []
    heardAt = now()
    const messages = [...history, { role: 'user', parts: [{ text }] }]
    const shown = []
    let handed = false
    // Why the hand-off to Claude failed, when it did: the person is told, whatever Gemini says.
    let handFailed = null
    // Whether one of Mini's own tools has run for this message: after that, the words are never sent to Claude as well.
    let localRan = false
    try {
      if (isShowing(id)) activity.set({ phase: 'thinking', id, detail: 'Gemini is answering', source: 'bot', by: 'gemini' })
      let reply = null
      for (let round = 0; round < MAX_ROUNDS; round++) {
        const said = await gemini.chat({ messages, tools: GEMINI_TOOLS, system: GEMINI_SYSTEM })
        if (said.calls.length === 0) {
          reply = said.text ?? ''
          break
        }
        messages.push(said.turn)
        const results = []
        for (const call of said.calls) {
          // Handed over once: a second ask_claude in the same turn would send the same words twice.
          const ran = call.name === 'ask_claude' && handed ? { result: SENT } : await runTool(call.name, call.args, { words: text, source: 'text', id, handed })
          // ask_claude, or music_play passing a song request on: the words are with Claude (or not) and are never sent twice.
          if (ran.result === SENT) handed = true
          if (ran.handFailed) handFailed = ran.handFailed
          if (call.name !== 'ask_claude') localRan = true
          if (ran.shown) shown.push(ran.shown)
          results.push({ functionResponse: { name: call.name, ...(call.id ? { id: call.id } : {}), response: { result: ran.result } } })
        }
        messages.push({ role: 'user', parts: results })
      }
      remember('user', text)
      if (reply === null) reply = ''
      remember('model', reply)
      if (handFailed !== null && !handed) {
        // Gemini may have said it was on it: only this is true. The words are shown back, so they can be sent again.
        const sentence = `That was not handed to Claude: ${handFailed.replace(/[.]*$/, '')}. Your words, to send again: "${text.slice(0, NOT_HANDED_SHOW)}${text.length > NOT_HANDED_SHOW ? '…' : ''}"`
        if (isShowing(id)) activity.set({ phase: 'error', id, source: 'bot', by: 'gemini', preview: { text: sentence, isError: true } })
        else notify(sentence)
        return
      }
      if (handed) {
        // Gemini's short line, shown while the message waits for Claude, and only until Claude's own words come.
        const a = activity.snapshot()
        if (reply && a.id === id && a.phase === 'sending') activity.set({ phase: 'sending', id, detail: a.detail, source: 'bot', preview: { text: reply, isError: false, partial: true, by: 'gemini' } })
        return
      }
      const whole = [reply, ...shown].filter(Boolean).join('\n\n')
      if (isShowing(id)) activity.set({ phase: 'completed', id, source: 'bot', by: 'gemini', preview: { text: whole || 'Done.', isError: false } })
    } catch {
      if (handed) return
      if (localRan) {
        // Part of it is done already: sending the words to Claude too would do it twice. Show what was done, and say so once.
        notify(GEMINI_STOPPED)
        if (isShowing(id)) activity.set({ phase: 'completed', id, source: 'bot', by: 'gemini', preview: { text: shown.join('\n\n') || GEMINI_STOPPED, isError: false } })
        return
      }
      notify(GEMINI_FAILED)
      try {
        toClaude({ text, source: 'text', id })
      } catch (error) {
        if (isShowing(id)) activity.set({ phase: 'error', id, source: 'bot', preview: { text: error.status ? error.message : "That didn't go through.", isError: true } })
      }
    }
  }

  // ---- quick words ----

  /**
   * The control a message means when it is exactly one of the quick words, else null. Only when music may be controlled (the switch
   * and the person's yes), never with attachments, and only for what the person typed in the box or said to "Hey Mini": what the
   * bot writes for Claude itself never counts. (Voice ID guards Talk live alone; the "Hey Mini" listener has no speaker check.)
   */
  const quickWord = ({ text, attachments, source, claudeOnly }) => {
    if (typeof text !== 'string' || text.length > 40) return null
    if (attachments !== undefined && attachments !== null && !(Array.isArray(attachments) && attachments.length === 0)) return null
    if (!(source === 'voice' || (source === 'text' && claudeOnly !== true))) return null
    const phrase = text.trim().toLowerCase()
    if (!Object.hasOwn(QUICK_WORDS, phrase)) return null
    return music.controlAllowed ? QUICK_WORDS[phrase] : null
  }

  /** Does one quick word and says what happened, in the bot's own words, shown on the screen. */
  const quickControl = async (id, action) => {
    let sentence
    let ok = false
    try {
      const done = await music.controlResult(action)
      sentence = done.text
      ok = done.ok
    } catch (error) {
      sentence = error?.status && typeof error.message === 'string' ? error.message : "That didn't work."
    }
    if (isShowing(id)) activity.set({ phase: ok ? 'completed' : 'error', id, source: 'bot', by: 'mini', preview: { text: sentence, isError: !ok } })
    else notify(sentence)
  }

  /**
   * A message from the bot's box (POST /v1/prompts). Answers at once with its id; Gemini's answer comes through `activity`.
   * A message for Claude is sent exactly as before, and its refusals (nothing connected, too long) come back as errors.
 * `claudeOnly: true` (the bot's own requests for Claude) skips Gemini whatever else holds.
   */
  const typed = async ({ text, attachments, source, claudeOnly } = {}) => {
    const quick = quickWord({ text, attachments, source, claudeOnly })
    if (quick !== null) {
      // The exact words of a music control: done at once, with no AI and no hand-off. The answer comes through `activity`.
      const id = randomUUID()
      activity.set({ phase: 'sending', id, detail: 'Music', source: 'bot', preview: null, by: 'mini' })
      void quickControl(id, quick).catch(() => {})
      return { id, by: 'music' }
    }
    if (!(await forGemini({ text, attachments, source, claudeOnly }))) {
      const item = toClaude({ text, source, attachments })
      return { id: item.id, by: 'claude' }
    }
    // Gemini may hand anything to Mini's own session: with that switched off, the message stays in the box.
    if (!config().assistant.session) throw fail(409, SWITCH_ON_SESSION)
    const id = randomUUID()
    const words = text.trim()
    activity.set({ phase: 'sending', id, detail: 'Asking Gemini', source: 'bot', preview: null, by: 'gemini' })
    chain = chain.then(() => answer(id, words)).catch(() => {})
    return { id, by: 'gemini' }
  }

  // ---- a live talk ----

  /**
   * One tool call from a live talk (POST /v1/live/turn). The overlay says who spoke; with a voiceprint kept and voice ID on,
   * anyone but the owner (someone else, not sure, nobody heard) gets no tool at all, and nothing is queued or changed.
   * `ask_claude` sends the transcript of the person's last turn, as the overlay heard it.
   */
  const live = async ({ speaker, tool, args, transcript } = {}) => {
    if (!trust.get('gemini')) throw fail(403, TALK_NEEDS_YES)
    if (!SPEAKERS.includes(speaker)) throw fail(400, `speaker is one of: ${SPEAKERS.join(', ')}`)
    if (!TOOL_NAMES.includes(tool)) throw fail(400, `tool is one of: ${TOOL_NAMES.join(', ')}`)
    if (transcript !== undefined && transcript !== null && typeof transcript !== 'string') throw fail(400, 'transcript is text')
    let enrolled
    try {
      enrolled = await isEnrolled()
    } catch {
      // A voiceprint that cannot be looked at still counts: the gate never opens by accident.
      enrolled = true
    }
    if (enrolled && config().voice.voiceId && speaker !== 'owner') return { result: ONLY_OWNER }
    const ran = await runTool(tool, args, { words: transcript ?? '', source: 'voice' })
    return { result: ran.result, ...(ran.shown ? { shown: ran.shown } : {}), ...(ran.promptId ? { promptId: ran.promptId } : {}) }
  }

  return { typed, live, withClaude }
}
