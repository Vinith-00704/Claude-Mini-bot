import type { Addon, BuiltinMove, Clip } from './config.mjs'

/** The built-in add-ons, in slot order; their ids are BUILTIN_ADDON_IDS. */
export declare const ADDONS: Addon[]
/** Clawd's built-in clips; their ids are BUILTIN_CLIP_IDS. */
export declare const CLIPS: ({ id: string } & Clip)[]
/** The built-in moves: the idle habits (IDLE_HABIT_IDS), then one reaction for each PC trigger (REACTION_IDS). */
export declare const HABITS: BuiltinMove[]
