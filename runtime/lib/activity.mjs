// What Claude Code is doing, as the floating bot shows it.
//
// The Claude Code side reports each change as it happens (a turn starting, a
// tool running, a turn ending), so what the bot shows is real activity and not
// a guess. The runtime only holds the latest report.

export const PHASES = ['idle', 'sending', 'thinking', 'working', 'completed', 'error']

// How the last Mini tool went, as its answer to Claude said (the Status line, see hooks/lib/outcome.ts). The bot shows
// 'failed' and 'waiting for you' beside its reply; the others are kept so the report is whole.
export const OUTCOMES = ['done', 'not checked', 'failed', 'waiting for you', 'refused']

// A finished or failed turn settles back to idle on its own, so the bot does
// not look busy for ever. The response preview stays until the next prompt.
const SETTLE_MS = 10_000
// The phases in which Claude is busy with a turn.
const BUSY = ['sending', 'thinking', 'working']
const MAX_DETAIL = 120
const MAX_PREVIEW = 20000

const fail = (status, error) => Object.assign(new Error(error), { status })

/** Throws a 400 with a plain sentence unless `outcome` is one of the five words, null or left out. */
export function checkOutcome(outcome) {
  if (outcome === undefined || outcome === null || OUTCOMES.includes(outcome)) return
  throw fail(400, `outcome is one of: ${OUTCOMES.join(', ')}, or null`)
}

export class Activity {
  #now
  #current = { phase: 'idle', id: null, detail: '', source: 'claude', outcome: null, updatedAt: 0 }
  #preview = null
  // The prompt the last report named (the runtime's own reports name none and leave it as it was).
  #turnId = null
  // Claude's own side of it, for the router (router.mjs): the phase of Claude's last report and when its last turn ended.
  // Gemini's turns (`by: 'gemini'`) leave it as it is.
  #claude = { phase: 'idle', endedAt: 0 }

  constructor({ now = Date.now } = {}) {
    this.#now = now
  }

  /**
   * `preview` is `{ text, isError }` for a turn the bot started; `undefined` leaves it, `null` clears it.
   * `by` says who this report is about: 'claude' (every report from Claude Code, and the runtime's own) or 'gemini' (a Quick chat
   * turn, set by the router alone) or 'mini' (a quick music word the bot answered itself: it touches neither side). The preview carries who wrote it (`preview.by`): the report's `by`, unless the preview itself
   * says 'gemini' (Gemini's line shown while a hand-off to Claude is on its way).
   * `partial` marks a reply still being written: it is shown as it grows, and nothing acts on it until the whole one comes.
   * `outcome` is how the last Mini tool went (one of OUTCOMES), or null; a report that leaves it out keeps it until a new
   * prompt starts (phase 'sending', a new prompt id, or a turn that begins after another has ended), so it is still there
   * beside the final reply.
   */
  set({ phase, id = null, detail = '', source = 'claude', preview, outcome, by = 'claude' } = {}) {
    if (!PHASES.includes(phase)) throw fail(400, `phase is one of: ${PHASES.join(', ')}`)
    checkOutcome(outcome)
    const who = by === 'gemini' ? 'gemini' : by === 'mini' ? 'mini' : 'claude'
    if (who === 'claude') {
      const wasBusy = BUSY.includes(this.#claude.phase)
      const ended = phase === 'completed' || phase === 'error' || (phase === 'idle' && wasBusy)
      this.#claude = { phase, endedAt: ended ? this.#now() : this.#claude.endedAt }
    }
    const nextId = typeof id === 'string' ? id.slice(0, 64) : null
    const newPrompt = phase === 'sending' || (nextId !== null && nextId !== this.#turnId) || (phase === 'thinking' && this.#current.phase !== 'thinking' && this.#current.phase !== 'working')
    if (nextId !== null) this.#turnId = nextId
    this.#current = {
      phase,
      id: nextId,
      detail: typeof detail === 'string' ? detail.slice(0, MAX_DETAIL) : '',
      source: source === 'bot' ? 'bot' : 'claude',
      outcome: outcome === undefined ? (newPrompt ? null : this.#current.outcome) : outcome,
      updatedAt: this.#now(),
    }
    if (preview === null) this.#preview = null
    else if (preview !== undefined) {
      this.#preview = {
        text: String(preview.text ?? '').slice(0, MAX_PREVIEW),
        isError: preview.isError === true,
        id: this.#current.id,
        ...(preview.partial === true ? { partial: true } : {}),
        by: preview.by === 'gemini' || who === 'gemini' ? 'gemini' : who === 'mini' ? 'mini' : 'claude',
      }
    }
  }

  /** Claude's side alone: whether it is busy with a turn now, and when its last turn ended (0: none since the start). */
  claude() {
    return { busy: BUSY.includes(this.#claude.phase), endedAt: this.#claude.endedAt }
  }

  snapshot() {
    const settled = (this.#current.phase === 'completed' || this.#current.phase === 'error') && this.#now() - this.#current.updatedAt > SETTLE_MS
    return { ...this.#current, phase: settled ? 'idle' : this.#current.phase, preview: this.#preview }
  }
}

/**
 * The microphone side of the bot: whether it is listening, and the last thing it heard or why it could not. `live` is true
 * while Talk live streams the microphone to Gemini (the overlay says so; the runtime takes it back when the talk ends), and it
 * shows on the access indicator as the microphone in use. A report that leaves `live` out keeps it as it was.
 */
export class Voice {
  #state = { state: 'idle', error: null, heard: null, live: false }

  set({ state, error = null, heard = null, live } = {}) {
    // 'standby': the microphone is on and only the bot's name is being listened for.
    if (state !== 'idle' && state !== 'listening' && state !== 'standby') throw fail(400, 'state is idle, listening or standby')
    if (live !== undefined && typeof live !== 'boolean') throw fail(400, 'live is true or false')
    this.#state = {
      state,
      error: typeof error === 'string' ? error.slice(0, 300) : null,
      heard: typeof heard === 'string' ? heard.slice(0, 2000) : null,
      live: live === undefined ? this.#state.live : live,
    }
  }

  stop() {
    this.#state = { ...this.#state, state: 'idle' }
  }

  /** Talk live is over: the indicator no longer counts the microphone for it. */
  endLive() {
    this.#state = { ...this.#state, live: false }
  }

  snapshot() {
    return { ...this.#state }
  }
}
