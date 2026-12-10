// The few things that must never sit in plain text on the disk or in the settings: the Gemini key, the calendar's
// private link, the voiceprint and Spotify's refresh token. Each is one file, `<dir>/secrets/<name>.bin`, encrypted for the current Windows
// user (DPAPI), so another account, or a copy of the file on another PC, reads nothing.
//
// A value is never logged and never put in an error message. The data reaches the encryption only on standard input,
// never on a command line, so it cannot show in a process list. Nothing here is for the phone.

import { spawn } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { mkdir, readFile, rename, rm, stat, writeFile } from 'node:fs/promises'
import { join } from 'node:path'

export const SECRET_NAMES = ['gemini-key', 'calendar-link', 'voiceprint', 'spotify-refresh']

// The PowerShell program is fixed text. Its input is base64 on standard input; its output is base64 on standard output.
const DPAPI_SCRIPT = (method) =>
  "Add-Type -AssemblyName System.Security; $in = [Console]::In.ReadToEnd().Trim(); " +
  `$out = [System.Security.Cryptography.ProtectedData]::${method}([Convert]::FromBase64String($in), $null, 'CurrentUser'); ` +
  '[Console]::Out.Write([Convert]::ToBase64String($out))'

const WINDOWS_FAILED = 'Windows could not encrypt or decrypt the secret.'
const DPAPI_WAIT_MS = 30 * 1000

/** Runs one DPAPI call in PowerShell: the data goes in on standard input and comes back on standard output. */
const runDpapi = (method, data) =>
  new Promise((resolve, reject) => {
    const encoded = Buffer.from(DPAPI_SCRIPT(method), 'utf16le').toString('base64')
    let child
    try {
      child = spawn('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', encoded], { stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true })
    } catch {
      reject(new Error(WINDOWS_FAILED))
      return
    }
    const out = []
    let settled = false
    const finish = (error, value) => {
      if (settled) return
      settled = true
      clearTimeout(timer)
      if (error) reject(error)
      else resolve(value)
    }
    const timer = setTimeout(() => {
      child.kill()
      finish(new Error(WINDOWS_FAILED))
    }, DPAPI_WAIT_MS)
    child.stdout.on('data', chunk => out.push(chunk))
    child.on('error', () => finish(new Error(WINDOWS_FAILED)))
    child.on('close', code => {
      const text = Buffer.concat(out).toString('utf8').trim()
      if (code !== 0 || text === '') finish(new Error(WINDOWS_FAILED))
      else finish(null, Buffer.from(text, 'base64'))
    })
    child.stdin.on('error', () => {})
    child.stdin.end(data.toString('base64'))
  })

/** Encrypts a Buffer for the current Windows user. */
export const dpapiProtect = plain => runDpapi('Protect', plain)

/** Decrypts a Buffer made by `dpapiProtect` for the same Windows user. */
export const dpapiUnprotect = cipher => runDpapi('Unprotect', cipher)

export class Secrets {
  #dir
  #protect
  #unprotect
  #phone

  /**
   * `dir` is the runtime's data folder. `protect` and `unprotect` take and return a Buffer (Windows' per-user encryption
   * unless replaced). `phone` is `platform.phone`: on the phone every call is refused.
   */
  constructor({ dir, protect = dpapiProtect, unprotect = dpapiUnprotect, phone = false }) {
    this.#dir = join(dir, 'secrets')
    this.#protect = protect
    this.#unprotect = unprotect
    this.#phone = phone === true
  }

  #file(name) {
    if (this.#phone) throw new Error('Not on the phone.')
    if (typeof name !== 'string' || !SECRET_NAMES.includes(name)) throw new Error(`No such secret. The names are ${SECRET_NAMES.join(', ')}.`)
    return join(this.#dir, `${name}.bin`)
  }

  async has(name) {
    const file = this.#file(name)
    try {
      return (await stat(file)).isFile()
    } catch (error) {
      // Only a missing file means nothing is stored: a file that is there but cannot be reached still counts as stored,
      // so a gate that depends on it (the voiceprint) never switches off by accident.
      if (error?.code === 'ENOENT') return false
      throw new Error(`The ${name} could not be read.`)
    }
  }

  /** The stored text, or null when nothing is stored under that name. */
  async get(name) {
    const file = this.#file(name)
    let cipher
    try {
      cipher = await readFile(file)
    } catch (error) {
      if (error?.code === 'ENOENT') return null
      throw new Error(`The ${name} could not be read.`)
    }
    let plain
    try {
      plain = await this.#unprotect(cipher)
    } catch {
      throw new Error(`The ${name} could not be read. It may belong to another Windows account.`)
    }
    return Buffer.from(plain).toString('utf8')
  }

  async set(name, value) {
    const file = this.#file(name)
    if (typeof value !== 'string' || value === '') throw new Error('A secret is some text, and not empty.')
    let cipher
    try {
      cipher = await this.#protect(Buffer.from(value, 'utf8'))
    } catch {
      throw new Error(`The ${name} could not be stored.`)
    }
    await mkdir(this.#dir, { recursive: true })
    const temp = `${file}.${process.pid}.${randomBytes(4).toString('hex')}.tmp`
    try {
      await writeFile(temp, cipher)
      await rename(temp, file)
    } catch (error) {
      await rm(temp, { force: true }).catch(() => {})
      throw error
    }
  }

  async remove(name) {
    const file = this.#file(name)
    await rm(file, { force: true })
  }
}
