// Questions for the person, in the bot: one at a time, in the order asked. Whoever asks gets a ticket and waits
// on it; only the overlay can answer (the route needs the overlay key), so nothing that reads runtime.json can
// answer for the person. Computer control asks its own step-by-step questions in computer.mjs; these are the rest:
// Claude Code's permission asks from Mini's own session, turning on full access or listening, adding a routine.

const fail = (status, error) => Object.assign(new Error(error), { status })

const MAX_TEXT = 600
const TICKET_KEEP_MS = 10 * 60 * 1000

export class Cards {
  #now
  #timers
  #seq = 0
  #queue = []
  #tickets = new Map()

  #shown

  /** `shown()` says whether the bot is on the screen to show a card: an information card's time-out starts only once it is. */
  constructor({ now = Date.now, timers = { set: setTimeout, clear: clearTimeout }, shown = () => true } = {}) {
    this.#now = now
    this.#timers = timers
    this.#shown = shown
  }

  /**
   * Puts a question up. `options` are `{ id, label, primary? }`, two or three of them. `waitMs` is how long before it
   * answers itself with 'timeout' (none: it waits for ever). `preview` is something the bot shows with the question
   * (a designed bot, for the person to look at before they say yes). Resolves the id of the choice.
   * `low` is for the runtime's own information cards (a meeting's heads-up, the morning briefing) and is never read from a request: such a
   * card is shown only while no other card waits, and a question that arrives while it is up takes its place at once. It keeps its
   * place in the line, its own time-out and its answers; it is only never put in front of a question. Its time-out starts when it is
   * first shown (not when it was asked: it may wait behind another card, or for the bot to come on the screen). `until` (a time) and
   * `render(now)` are for such a card too and never come from a request: after `until` the card is dropped without ever being shown, and
   * `render` works out its words (`{ text, preview }`) at the moment it is shown, so a time in them is never old.
   */
  ask({ kind, text, options, waitMs, preview, low, until, render }) {
    const clean = typeof text === 'string' ? text.slice(0, MAX_TEXT) : ''
    if (clean.trim() === '') throw fail(400, 'a question has text')
    if (!Array.isArray(options) || options.length < 2 || options.length > 3) throw fail(400, 'a question has two or three answers')
    const list = options.map(o => ({ id: String(o.id).slice(0, 40), label: String(o.label).slice(0, 60), primary: o.primary === true }))
    return new Promise(resolve => {
      const id = `c${(this.#seq += 1).toString(36)}${Math.random().toString(36).slice(2, 8)}`
      const isLow = low === true
      const card = {
        id,
        kind: typeof kind === 'string' ? kind.slice(0, 20) : 'question',
        text: clean,
        options: list,
        preview: preview ?? null,
        low: isLow,
        until: isLow && Number.isFinite(until) ? until : null,
        render: isLow && typeof render === 'function' ? render : null,
        waitMs: waitMs || 0,
        seen: false,
        resolve,
        timer: null,
      }
      // A question's time-out runs from the moment it is asked; an information card's from the moment it is first shown (see current).
      if (waitMs && !isLow) {
        card.timer = this.#timers.set(() => this.#settle(id, 'timeout'), waitMs)
        card.timer?.unref?.()
      }
      this.#queue.push(card)
    })
  }

  /**
   * A question asked over the interface: the answer waits on a ticket, as computer control's do.
   * `after(choice)` can act on the answer here, where nothing outside can pretend it was given; what it returns goes with the answer.
   */
  askTicket(question, after = () => ({})) {
    const id = `k${(this.#seq += 1).toString(36)}${Math.random().toString(36).slice(2, 8)}`
    const entry = { done: false, value: undefined, at: this.#now(), promise: null }
    entry.promise = this.ask(question).then(choice => {
      let extra = {}
      try {
        extra = after(choice) ?? {}
      } catch (error) {
        extra = { error: error.message ?? String(error) }
      }
      return Object.assign(entry, { done: true, value: { choice, ...extra } })
    })
    this.#tickets.set(id, entry)
    for (const [key, old] of this.#tickets) if (old.done && this.#now() - old.at > TICKET_KEEP_MS) this.#tickets.delete(key)
    return id
  }

  async wait(id, ms) {
    const entry = this.#tickets.get(String(id))
    if (!entry) throw fail(404, 'no such ticket')
    if (!entry.done) {
      let timer
      await Promise.race([entry.promise, new Promise(resolve => { timer = this.#timers.set(resolve, Math.max(0, Math.min(Number(ms) || 0, 25000))); timer?.unref?.() })])
      this.#timers.clear(timer)
    }
    if (!entry.done) return { done: false }
    this.#tickets.delete(String(id))
    return { done: true, ...entry.value }
  }

  #settle(id, choice) {
    const index = this.#queue.findIndex(c => c.id === id)
    if (index < 0) return false
    const [card] = this.#queue.splice(index, 1)
    if (card.timer) this.#timers.clear(card.timer)
    card.resolve(choice)
    return true
  }

  /** The person's answer, from the bot. */
  answer(body) {
    const card = this.#queue.find(c => c.id === body?.id)
    if (!card) throw fail(409, 'that question is no longer open')
    if (!card.options.some(o => o.id === body.choice)) throw fail(400, 'not one of the choices')
    this.#settle(card.id, body.choice)
    return { ok: true }
  }

  /** Takes every question of a kind down, answering it 'stopped'. */
  dismiss(kind) {
    for (const card of this.#queue.filter(c => c.kind === kind)) this.#settle(card.id, 'stopped')
  }

  /** Takes everything down: the companion is stopping. */
  clear() {
    for (const card of [...this.#queue]) this.#settle(card.id, 'stopped')
  }

  /**
   * The question to show now, if any: the first one that is not an information card, else the first of those. Oldest first among equals.
   * An information card whose time has passed before it was ever shown is dropped here; the one that is shown starts its time-out.
   */
  current() {
    const now = this.#now()
    for (const old of this.#queue.filter(c => c.until !== null && c.until <= now && !c.seen)) this.#settle(old.id, 'timeout')
    const card = this.#queue.find(c => !c.low) ?? this.#queue[0]
    if (!card) return null
    if (card.low && !card.seen && this.#shown()) {
      card.seen = true
      if (card.waitMs > 0) {
        card.timer = this.#timers.set(() => this.#settle(card.id, 'timeout'), card.waitMs)
        card.timer?.unref?.()
      }
    }
    const words = card.render ? card.render(now) : null
    const text = typeof words?.text === 'string' && words.text.trim() !== '' ? words.text.slice(0, MAX_TEXT) : card.text
    const preview = words?.preview ?? card.preview
    return { id: card.id, kind: card.kind, text, options: card.options, ...(preview ? { preview } : {}) }
  }
}
