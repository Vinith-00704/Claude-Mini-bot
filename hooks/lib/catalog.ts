// The slash commands the floating bot offers when `/` is typed in its panel: the list Claude Code
// reports (built-ins, plugins, skills, MCP prompts) plus the `/mini-bot` subcommands, minus the
// ones the bot never runs. The overlay only shows and searches this list; running a command is
// slash.ts, and is limited by the same BLOCKED set, so nothing is offered that would be refused.

import type { CommandInfo } from 'claude-code'

// Commands the bot does not run, because the floating bot promises never to change these: Claude
// Code's permission rules, the model and effort, the sign-in, and the session itself.
export const BLOCKED = new Set(['permissions', 'allowed-tools', 'model', 'effort', 'config', 'hooks', 'login', 'logout', 'exit', 'quit'])
// In Mini's own session two of them are the person's to run from the bot, as they would at its terminal: it is their
// assistant's session and nobody else is working in it. In a terminal session the bot still leaves both alone.
export const MAIN_ONLY = new Set(['model', 'effort'])

/** Whether the bot refuses to run a command in this session. */
export const isBlocked = (name: string, isMain: boolean): boolean => BLOCKED.has(name.toLowerCase()) && !(isMain && MAIN_ONLY.has(name.toLowerCase()))

export type CatalogEntry = {
  name: string
  description: string
  source: CommandInfo['source'] | 'bot'
  /** Needs something typed after it, so choosing it completes the name and waits instead of running it bare. */
  takesArgs?: true
}

// `/mini-bot` subcommands that do their work without a menu, so they work fully from the bot.
const OWN: CatalogEntry[] = [
  { name: 'mini-bot hide', description: 'Hide the floating character', source: 'bot' },
  { name: 'mini-bot show', description: 'Show the floating character', source: 'bot' },
  { name: 'mini-bot toggle', description: 'Hide or show the character', source: 'bot' },
  { name: 'mini-bot status', description: 'What is running, which bot, which access is in use', source: 'bot' },
  { name: 'mini-bot settings list', description: 'List every setting and its value', source: 'bot' },
  { name: 'mini-bot set', description: 'Change a setting, e.g. set opacity 70', source: 'bot', takesArgs: true },
  { name: 'mini-bot permissions status', description: 'See which access is granted', source: 'bot' },
  { name: 'mini-bot permissions revoke all', description: 'End all screen, microphone and computer access', source: 'bot' },
  { name: 'mini-bot screenshot', description: 'Snip part of the screen and ask Claude about it', source: 'bot' },
  { name: 'mini-bot summarize', description: 'Have Claude read the page in front and sum it up', source: 'bot' },
  { name: 'mini-bot design', description: 'Make a new bot from a description, e.g. design a sleepy blue owl', source: 'bot', takesArgs: true },
  { name: 'mini-bot teach', description: 'Teach Mini a move, e.g. teach moonwalk when bored', source: 'bot', takesArgs: true },
  { name: 'mini-bot terminal', description: "Open Claude Code's own window beside the bot", source: 'bot' },
  { name: 'mini-bot speech', description: 'Which speech recognizer is in use', source: 'bot' },
  { name: 'mini-bot update', description: 'Is a newer version out on GitHub', source: 'bot' },
  { name: 'mini-bot off', description: 'Turn Mini off until you turn it on or the PC restarts', source: 'bot' },
  { name: 'mini-bot assistant', description: "Mini's own Claude Code session in the background", source: 'bot', takesArgs: true },
  { name: 'mini-bot autostart', description: 'Whether Mini starts with your PC', source: 'bot', takesArgs: true },
  { name: 'mini-bot listen', description: 'Listen for the bot\'s name, on or off', source: 'bot', takesArgs: true },
  { name: 'mini-bot full-access', description: 'Full access to the mouse and keyboard, on or off', source: 'bot', takesArgs: true },
  { name: 'mini-bot routines', description: 'Your reminders and routines', source: 'bot' },
  { name: 'mini-bot remind', description: 'Add a reminder, e.g. remind "in 20 minutes" stretch', source: 'bot', takesArgs: true },
  { name: 'mini-bot routine', description: 'Add a routine for Claude, e.g. routine "daily 09:00" brief me', source: 'bot', takesArgs: true },
  { name: 'mini-bot log', description: 'What Claude did on your PC last time', source: 'bot' },
  { name: 'mini-bot bot list', description: 'List your bots', source: 'bot' },
  { name: 'mini-bot switch', description: 'Change to another bot', source: 'bot', takesArgs: true },
  { name: 'mini-bot create', description: 'Make a new bot', source: 'bot', takesArgs: true },
  { name: 'mini-bot help', description: 'Every /mini-bot command', source: 'bot' },
]

/** The list for the picker, in the order Claude Code's own typeahead lists it, with the bot's subcommands after `/mini-bot`. */
export function buildCatalog(commands: readonly CommandInfo[], isMain = false): CatalogEntry[] {
  const entries: CatalogEntry[] = []
  let hasOwn = false
  for (const c of commands) {
    if (isBlocked(c.name, isMain)) continue
    entries.push({ name: c.name, description: c.description, source: c.source })
    if (c.name === 'mini-bot') {
      entries.push(...OWN)
      hasOwn = true
    }
  }
  if (!hasOwn) entries.push(...OWN)
  return entries
}
