// A `.env` file in the data folder where the owner pastes their Gemini API key. About every 15 seconds (the routine tick) the
// runtime looks at it, and when the file has changed and holds a key, the key goes into the encrypted store (gemini.setKey) and
// the line in the file is blanked. The key is plain text in this file only for the seconds between the owner's save and the
// next look; after that it lives in `secrets/gemini-key.bin` alone.
//
// The key is never logged, never put in an announcement, an error or any other text, and the file's contents are never logged.
// Every failure here is one plain sentence, and when a failure leaves the key in the file the sentence says so. Nothing here is
// for the phone, and nothing here gives any consent (the `gemini` trust, Quick chat and Talk live stay the owner's own clicks).

import { mkdir, readFile, rename, rm, stat, writeFile } from 'node:fs/promises'
import { dirname } from 'node:path'

const NAME = 'GEMINI_API_KEY'
const EOL = '\r\n'
const COMMENTS = [
  '# Mini Bot: paste your Gemini API key after the = sign and save this file.',
  '# Within about 15 seconds Mini stores the key encrypted for your Windows account and blanks the line.',
  '# Never share this file or paste the key anywhere else. Get a key at https://aistudio.google.com/apikey',
]
const TEMPLATE = [...COMMENTS, `${NAME}=`].join(EOL) + EOL
// A Gemini key: letters, digits, "-", "_" and "." only (so no spaces and no control characters). Google's newer keys have a dot.
const KEY_SHAPE = /^[A-Za-z0-9._-]{20,200}$/
// A file this big is not a file with a key in it.
const MAX_BYTES = 1024 * 1024
// A read, or a store, that fails is tried again on the next ticks; after this many tries in a row it is given up and said.
const TRIES = 3

export const NOT_A_KEY = "That doesn't look like a Gemini key, so I left it alone."
export const NOT_STORED = "I couldn't store the key. It is still in the .env file; delete it from there if you don't want it left in plain text."
export const TOO_BIG = 'The .env file is too big for me to read.'
export const NOT_READ = "I couldn't read the .env file just now. If you pasted your key there, it is still in the file."
export const STORED_LIVE = 'Gemini key stored. Open my menu > Talk live to talk to me.'
export const STORED_NO_LIVE = "Gemini key stored, but your key can't do live voice."
const CLEAR_IT = " I couldn't clear the key from the .env file, so please delete it from the file yourself."

/** The file's bytes as text: UTF-8 (with or without its BOM), or UTF-16 with its BOM (what PowerShell's ">" writes). */
const decode = bytes => {
  if (bytes.length >= 2 && bytes[0] === 0xff && bytes[1] === 0xfe) return bytes.subarray(2, 2 + ((bytes.length - 2) & ~1)).toString('utf16le')
  if (bytes.length >= 2 && bytes[0] === 0xfe && bytes[1] === 0xff) return Buffer.from(bytes.subarray(2, 2 + ((bytes.length - 2) & ~1))).swap16().toString('utf16le')
  return bytes.toString('utf8').replace(/^﻿/, '')
}

const unquote = value => {
  let v = value.trim()
  if (v.length >= 2 && (v[0] === '"' || v[0] === "'") && v.at(-1) === v[0]) v = v.slice(1, -1).trim()
  return v
}

/**
 * What the file holds: `{ key }` (the last `GEMINI_API_KEY=` line that has a value, or, when none has, the one other line that
 * is a bare key), `{ bad: true }` (something is there that is not a key) or `{}` (nothing to do). The key is not checked here.
 */
const parse = text => {
  let value = ''
  const others = []
  for (const raw of text.split(/\r\n|\n|\r/)) {
    const line = raw.trim()
    if (line === '' || line.startsWith('#')) continue
    const match = /^(?:export\s+)?GEMINI_API_KEY\s*=(.*)$/.exec(line)
    if (match) {
      // The last line that holds something wins; a line left blank does not hide one.
      const given = unquote(match[1])
      if (given !== '') value = given
    } else others.push(line)
  }
  if (value !== '') return KEY_SHAPE.test(value) ? { key: value } : { bad: true }
  if (others.length === 0) return {}
  // The owner pasted the raw key on a line of its own.
  const bare = others.length === 1 ? unquote(others[0]) : ''
  return KEY_SHAPE.test(bare) ? { key: bare } : { bad: true }
}

const dayOf = at => {
  const d = new Date(at)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/**
 * `file` is `<dataDir>/.env`; `gemini` is the runtime's Gemini (`setKey`, `check`); `announce(text)` shows one line in the bot's
 * bubble; `now` gives the time; `fs` can be replaced (readFile, writeFile, rename, stat, rm, mkdir).
 */
export const createEnvKey = ({ file, gemini, announce, now = Date.now, fs = {} }) => {
  const io = { readFile, writeFile, rename, stat, rm, mkdir, ...fs }
  // The modification time that has been dealt with (undefined until the first look). It is set only once the file has been read
  // and the decision made, so a read that failed or a file that changed while it was read is looked at again on the next tick.
  let seen
  // How many tries in a row have failed for one modification time.
  let failing = { at: null, reads: 0, stores: 0 }
  let busy = false

  /** Says one line, with the key (should it ever be in the text) taken out. */
  const say = (text, key) => {
    try {
      announce(key ? text.split(key).join('') : text)
    } catch {}
  }

  /** Creates the file with its three comment lines and an empty key line, only when there is no file. */
  const ensureFile = async () => {
    try {
      await io.mkdir(dirname(file), { recursive: true })
      // "wx" fails when the file is there: an existing file is never touched.
      await io.writeFile(file, TEMPLATE, { flag: 'wx' })
    } catch {}
  }

  /** Whether the file still holds exactly these bytes. */
  const unchanged = async bytes => {
    try {
      return bytes.equals(await io.readFile(file))
    } catch {
      return false
    }
  }

  /**
   * Writes the file again, blank (every key line with it), in the same folder and swapped in whole, but only while the file still
   * holds what was imported. 'done' (and the new modification time), 'changed' (the owner saved something else: nothing is
   * touched) or 'failed' (the file could not be written).
   */
  const blank = async bytes => {
    const temp = `${file}.${process.pid}.tmp`
    const text = [...COMMENTS, `# The key was imported and encrypted on ${dayOf(now())}. Paste a new key below to replace it.`, `${NAME}=`].join(EOL) + EOL
    try {
      if (!(await unchanged(bytes))) return { result: 'changed' }
      await io.writeFile(temp, text)
      if (!(await unchanged(bytes))) {
        await io.rm(temp, { force: true }).catch(() => {})
        return { result: 'changed' }
      }
      await io.rename(temp, file)
    } catch {
      await io.rm(temp, { force: true }).catch(() => {})
      return { result: 'failed' }
    }
    // The new modification time counts only for the file that was just written.
    const after = await io.stat(file).catch(() => null)
    return { result: 'done', at: after && after.size === Buffer.byteLength(text) ? after.mtimeMs : undefined }
  }

  const look = async () => {
    let info
    try {
      info = await io.stat(file)
    } catch {
      return
    }
    if (!info.isFile() || info.mtimeMs === seen) return
    if (failing.at !== info.mtimeMs) failing = { at: info.mtimeMs, reads: 0, stores: 0 }
    if (info.size > MAX_BYTES) {
      seen = info.mtimeMs
      say(TOO_BIG)
      return
    }
    let bytes
    try {
      bytes = await io.readFile(file)
    } catch {
      // Not remembered: the next tick tries again, and after the last try the owner is told the key is still there.
      failing.reads++
      if (failing.reads >= TRIES) {
        seen = info.mtimeMs
        say(NOT_READ)
      }
      return
    }
    // A save that landed between the first look and the read: what was read may be half of it, so it is read again next tick.
    const again = await io.stat(file).catch(() => null)
    if (!again || again.mtimeMs !== info.mtimeMs) return
    const found = parse(decode(bytes))
    if (found.bad) {
      seen = info.mtimeMs
      say(NOT_A_KEY)
      return
    }
    if (found.key === undefined) {
      seen = info.mtimeMs
      return
    }
    const key = found.key
    try {
      await gemini.setKey(key)
    } catch {
      // Tried again on the next ticks; after the last try it is given up and the owner is told the key is still in the file.
      failing.stores++
      if (failing.stores >= TRIES) {
        seen = info.mtimeMs
        say(NOT_STORED, key)
      }
      return
    }
    const blanked = await blank(bytes)
    // A failed rewrite is not tried again (the owner is told to delete the key). When the owner saved something else in the
    // meantime, nothing is remembered: the next tick reads what they saved.
    if (blanked.result === 'done') seen = blanked.at
    else if (blanked.result === 'failed') seen = info.mtimeMs
    let result
    try {
      result = await gemini.check()
    } catch {
      result = { ok: false, message: 'Gemini is not answering.' }
    }
    const rest = blanked.result === 'failed' ? CLEAR_IT : ''
    if (result?.ok && result.liveModel) say(STORED_LIVE + rest, key)
    else if (result?.ok) say(STORED_NO_LIVE + rest, key)
    else {
      const why = String(result?.message ?? 'Gemini is not answering.').replace(/\.+$/, '')
      say(`I stored your key but couldn't use it just now: ${why}.${rest}`, key)
    }
  }

  /** Looks at the file when it has changed since the last look. Never throws, and never runs twice at once. */
  const poll = async () => {
    if (busy) return
    busy = true
    try {
      await look()
    } catch {
    } finally {
      busy = false
    }
  }

  return { ensureFile, poll }
}
