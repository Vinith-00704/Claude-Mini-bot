// Honest results: every answer one of Mini's tools gives Claude starts with one line saying how it went, so Claude
// cannot report better than what happened.
//
//   Status: done              it worked, and it was confirmed (a ticket finished, a route answered, a read gave content)
//   Status: not checked       it ran, but nothing came back to say how it ended
//   Status: failed            it did not work
//   Status: waiting for you   a question is still open for the person
//   Status: refused           a rule, a permission, the person's no or a version said no
//
// withStatus puts the line on the answer, and also notes the outcome here, for the bot's bubble: the bridge reads it
// when the tool ends (takeOutcome), tells the companion, and the note is cleared.

import type { ToolAnswer } from './computer'

export type Outcome = 'done' | 'not checked' | 'failed' | 'waiting for you' | 'refused'

/** The five words, in the order they are listed in the session's instructions. */
export const OUTCOMES: readonly Outcome[] = ['done', 'not checked', 'failed', 'waiting for you', 'refused']

/** The first runtime version that takes an outcome in its activity report. */
export const MIN_OUTCOME_VERSION = 10

/**
 * The rule again, once a session, in the first answer that carries a status: the session's instructions are written
 * once and are the person's to edit, so an older file may not hold it.
 */
const REMINDER = "Status lines: never report anything better than the status says ('waiting for you' is not done, 'not checked' is not confirmed)."

// Module state, as in the bridge: it starts over if the mod reloads.
let latest: Outcome | null = null
let reminded = false

/** Whether an outcome asks something of the person: it is not replaced by a calmer one that ends at the same moment. */
const needsAttention = (o: Outcome | null): boolean => o === 'failed' || o === 'waiting for you'

function note(outcome: Outcome): void {
  if (needsAttention(latest) && !needsAttention(outcome)) return
  latest = outcome
}

/** The outcome of the tool that just ended, for the bot to show; asking clears it. */
export function takeOutcome(): Outcome | null {
  const outcome = latest
  latest = null
  return outcome
}

/** Forgets an outcome nobody took: a tool that begins with nothing else running starts clean. */
export function clearOutcome(): void {
  latest = null
}

/** The first lines of an answer: `Status: <outcome>`, and the first time in a session the rule that goes with it. */
function lead(outcome: Outcome): string {
  note(outcome)
  if (reminded) return `Status: ${outcome}`
  reminded = true
  return `Status: ${outcome}\n${REMINDER}`
}

/** A tool's answer: an ordinary result with `Status: <outcome>` as its first line. */
export function withStatus(outcome: Outcome, body: string): ToolAnswer {
  return { result: [{ type: 'text', text: `${lead(outcome)}\n${body}` }] }
}

/**
 * A tool call turned away at the door (only for the main conversation, only in Mini's own session, not on the phone,
 * or a gate in front of another tool): a deny, which Claude Code shows as the reason, with `Status: refused` as its
 * first line.
 */
export function denyWithStatus(body: string): { deny: string } {
  return { deny: `${lead('refused')}\n${body}` }
}

type Blocks = Extract<ToolAnswer, { result: unknown }>['result']

/** An answer made of blocks (a picture, then its words): the status goes first in the words, and the picture stays first. */
export function withStatusBlocks(outcome: Outcome, blocks: Blocks): ToolAnswer {
  const status = lead(outcome)
  const at = blocks.findIndex(b => b.type === 'text')
  if (at < 0) return { result: [...blocks, { type: 'text', text: status }] }
  return { result: blocks.map((b, i) => (i === at && b.type === 'text' ? { type: 'text' as const, text: `${status}\n${b.text}` } : b)) }
}
