// The owner's voiceprint for voice ID: five enrolment samples (speaker vectors the overlay made from five sentences the
// owner read) and an adaptive set the overlay adds to when it is very sure a turn was the owner's.
//
// It is a secret: it lives only in the encrypted store (`voiceprint`, see secrets.mjs), as JSON in base64, so no number
// is ever readable on the disk. Only counts and times leave this object (`status`, `snapshot`), except `print`, which
// the overlay alone asks for (see runtime.mjs). Nothing here is logged, and error messages never hold a number.
// Other people's vectors are never stored: the runtime only receives the calls the overlay chose to make.
//
// Rules: enrolment is exactly 5 vectors of one length; enrolling again replaces everything. `learn` adds at most one
// vector a minute (counted from the last accepted learn or enrolment), keeps at most 30, rolls out the oldest adaptive
// one only (the enrolment is never rolled out), and refuses a vector of another length.

import { existsSync } from 'node:fs'
import { join } from 'node:path'

export const ENROL_SAMPLES = 5
export const ADAPTIVE_MAX = 30
export const LEARN_EVERY_MS = 60 * 1000
export const MIN_LENGTH = 64
export const MAX_LENGTH = 1024
// The overlay's vectors are unit length; anything far outside that is not a speaker vector.
export const MAX_VALUE = 100

// The files `runtime/speech/install.ps1 -VoiceId` puts in place, which the overlay's VoiceId.cs loads.
export const VOICE_ID_FILES = ['sherpa-onnx-c-api.dll', 'onnxruntime.dll', '3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx']

/** Whether voice ID's engine and model are installed (only whether the files are there). */
export const voiceIdInstalled = (env = process.env) => {
  const base = env.LOCALAPPDATA || env.TEMP
  if (!base) return false
  const dir = join(base, 'ClaudeMiniBot', 'speech', 'voiceid')
  return VOICE_ID_FILES.every(name => existsSync(join(dir, name)))
}

const SECRET = 'voiceprint'
const fail = (status, error) => Object.assign(new Error(error), { status })
const UNREADABLE = 'The voiceprint could not be read. Learn your voice again, or forget it.'

/** A speaker vector, or a 400 that says what is wrong without repeating any of it. */
const vector = (value, what = 'A voice sample') => {
  if (!Array.isArray(value) || value.length < MIN_LENGTH || value.length > MAX_LENGTH) throw fail(400, `${what} is a list of ${MIN_LENGTH} to ${MAX_LENGTH} numbers.`)
  let norm = 0
  for (const x of value) {
    if (typeof x !== 'number' || !Number.isFinite(x) || Math.abs(x) > MAX_VALUE) throw fail(400, `${what} holds something that is not a usable number.`)
    norm += x * x
  }
  if (!(norm > 1e-12)) throw fail(400, `${what} is all zeros.`)
  return value.slice()
}

/** A stored record read back, or null when it is not one this code wrote. */
const readRecord = text => {
  try {
    const record = JSON.parse(Buffer.from(text, 'base64').toString('utf8'))
    if (!Array.isArray(record?.enrolment) || record.enrolment.length !== ENROL_SAMPLES || !Array.isArray(record.adaptive)) return null
    const enrolment = record.enrolment.map(v => vector(v))
    const size = enrolment[0].length
    if (enrolment.some(v => v.length !== size)) return null
    const adaptive = record.adaptive.map(v => vector(v)).filter(v => v.length === size).slice(-ADAPTIVE_MAX)
    const learnedAt = typeof record.learnedAt === 'number' && Number.isFinite(record.learnedAt) ? record.learnedAt : null
    return { enrolment, adaptive, learnedAt }
  } catch {
    return null
  }
}

export class Voiceprint {
  #secrets
  #now
  #phone
  // undefined: not read yet; null: none stored; { enrolment, adaptive, learnedAt }: the stored print; 'unreadable': a file
  // is there but cannot be read (another Windows account, a damaged file).
  #record = undefined
  // One change at a time, so two calls cannot both pass the once-a-minute rule or overwrite each other.
  #queue = Promise.resolve()

  /** `secrets` is the runtime's encrypted store; `phone` is `platform.phone` (nothing here is for the phone). */
  constructor({ secrets, now = Date.now, phone = false }) {
    this.#secrets = secrets
    this.#now = now
    this.#phone = phone === true
  }

  #serial(work) {
    const run = this.#queue.then(work, work)
    this.#queue = run.catch(() => {})
    return run
  }

  async #load() {
    // A print that could not be read is tried again each time; one that was read is kept.
    if (this.#record !== undefined && this.#record !== 'unreadable') return this.#record
    if (this.#phone) return (this.#record = null)
    let text
    try {
      if (!(await this.#secrets.has(SECRET))) return (this.#record = null)
      text = await this.#secrets.get(SECRET)
    } catch {
      // A file that is there but cannot be read still counts as enrolled, so the gate stays on.
      return (this.#record = 'unreadable')
    }
    if (text === null) return (this.#record = null)
    const record = readRecord(text)
    return (this.#record = record ?? 'unreadable')
  }

  async #save(record) {
    const text = Buffer.from(JSON.stringify({ v: 1, ...record }), 'utf8').toString('base64')
    await this.#secrets.set(SECRET, text)
    this.#record = record
  }

  /** Reads the stored print once, so `snapshot` can answer at once. Never throws. */
  async load() {
    try {
      await this.#serial(() => this.#load())
    } catch {}
  }

  /** Counts and times only, from what was last read: for `/v1/state`, which must answer at once. */
  snapshot() {
    const record = this.#record
    if (record === 'unreadable') return { enrolled: true, samples: 0, learnedAt: null }
    if (!record) return { enrolled: false, samples: 0, learnedAt: null }
    return { enrolled: true, samples: record.enrolment.length + record.adaptive.length, learnedAt: record.learnedAt }
  }

  /** `{ enrolled, samples, learnedAt }`: whether there is a voiceprint, how many samples it holds in all, when it last learned. */
  async status() {
    await this.load()
    return this.snapshot()
  }

  /** The vectors, for the overlay to score a turn against; null when there is no voiceprint. */
  print() {
    return this.#serial(async () => {
      const record = await this.#load()
      if (record === 'unreadable') throw fail(409, UNREADABLE)
      if (!record) return null
      return { enrolment: record.enrolment.map(v => v.slice()), adaptive: record.adaptive.map(v => v.slice()) }
    })
  }

  /** Learns the owner's voice from exactly five vectors of one length, replacing anything stored before. */
  enrol(samples) {
    if (this.#phone) return Promise.reject(fail(409, 'Not on the phone.'))
    if (!Array.isArray(samples) || samples.length !== ENROL_SAMPLES) return Promise.reject(fail(400, `Learning your voice takes ${ENROL_SAMPLES} samples.`))
    let enrolment
    try {
      enrolment = samples.map((v, i) => vector(v, `Sample ${i + 1}`))
    } catch (error) {
      return Promise.reject(error)
    }
    if (enrolment.some(v => v.length !== enrolment[0].length)) return Promise.reject(fail(400, 'The samples are not all the same length.'))
    return this.#serial(() => this.#save({ enrolment, adaptive: [], learnedAt: this.#now() }))
  }

  /**
   * Adds one vector the overlay was very sure was the owner's. False (and nothing stored) when there is no voiceprint
   * or one was added less than a minute ago.
   */
  learn(embedding) {
    let sample
    try {
      sample = vector(embedding)
    } catch (error) {
      return Promise.reject(error)
    }
    return this.#serial(async () => {
      const record = await this.#load()
      if (record === 'unreadable') throw fail(409, UNREADABLE)
      if (!record) return false
      if (sample.length !== record.enrolment[0].length) throw fail(400, 'That sample does not match the voiceprint.')
      const at = this.#now()
      if (record.learnedAt !== null && at - record.learnedAt < LEARN_EVERY_MS) return false
      const adaptive = [...record.adaptive, sample].slice(-ADAPTIVE_MAX)
      await this.#save({ enrolment: record.enrolment, adaptive, learnedAt: at })
      return true
    })
  }

  /** Drops what was learned since enrolment; the five enrolment samples stay. */
  reset() {
    return this.#serial(async () => {
      const record = await this.#load()
      if (record === 'unreadable') throw fail(409, UNREADABLE)
      if (!record || record.adaptive.length === 0) return
      await this.#save({ enrolment: record.enrolment, adaptive: [], learnedAt: record.learnedAt })
    })
  }

  /** Deletes the voiceprint altogether. */
  forget() {
    return this.#serial(async () => {
      if (this.#phone) return
      await this.#secrets.remove(SECRET)
      this.#record = null
    })
  }
}
