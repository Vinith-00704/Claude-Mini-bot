// The built-in wardrobe: the add-ons Clawd can wear, the clips it can play, and the moves it makes by itself.
//
// Data only, with no imports, like config.mjs. config.mjs holds the ids (BUILTIN_ADDON_IDS, BUILTIN_CLIP_IDS,
// IDLE_HABIT_IDS, REACTION_IDS) and the checkers; a test proves every piece here passes them. The runtime hands this
// to the bot (GET /v1/wardrobe), and puts the full art of whatever is worn into the look it reports, so nothing built in
// is drawn by hand anywhere else.
//
// Clawd's grid (runtime/overlay/Clawd.cs): 24 cells wide and 15 high. Body cols 3-20 rows 0-11, eyes 1 x 3 at cols 6
// and 17 rows 3-5, arms 3 x 3 at cols 0 and 21 (row 6 down, row 2 up), legs 2 x 3 at cols 4, 7, 15, 18 from row 12.
// An add-on's `at` is its top-left cell: on the grid for head, eyes and neck (6 rows of headroom above, 2 cells either
// side); from the right arm's top-left for hand; from each leg's top-left for feet (drawn on every leg that is down).

/** The add-ons, in slot order (head, eyes, neck, feet, hand). */
export const ADDONS = [
  // A blue cap sitting on top of the body.
  { id: 'cap', name: 'Cap', slot: 'head', palette: { a: '#2f6fdf', b: '#1b3f80' }, art: ['..aaaaaa..', '.aaaaaaaa.', 'bbbbbbbbbb'], at: [7, -3] },
  // A green knitted beanie with a pompom; its cuff comes down over the top of the body.
  {
    id: 'beanie',
    name: 'Beanie',
    slot: 'head',
    palette: { a: '#2e8b57', b: '#e8e1d5' },
    art: ['.......bb.......', '....aaaaaaaa....', '..aaaaaaaaaaaa..', '.aaaaaaaaaaaaaa.', 'bbbbbbbbbbbbbbbb', 'bbbbbbbbbbbbbbbb'],
    at: [4, -4],
  },
  // A tall purple wizard hat with two stars, on a wide brim.
  {
    id: 'wizard-hat',
    name: 'Wizard hat',
    slot: 'head',
    palette: { a: '#5b3fa8', b: '#3a2770', y: '#f2c94c' },
    art: [
      '...........a........',
      '..........aaa.......',
      '.........aaaaa......',
      '........aayaaaa.....',
      '......aaaaaaayaa....',
      'bbbbbbbbbbbbbbbbbbbb',
    ],
    at: [2, -6],
  },
  // A gold crown with three points and three stones.
  {
    id: 'crown',
    name: 'Crown',
    slot: 'head',
    palette: { a: '#f2c94c', r: '#d94848', b: '#3f7fe0' },
    art: ['a....aa....a', 'aa..aaaa..aa', 'aaaaaaaaaaaa', 'aaraabbaaraa'],
    at: [6, -4],
  },
  // A band over the top and a blue cup on each side of the body.
  {
    id: 'headphones',
    name: 'Headphones',
    slot: 'head',
    palette: { a: '#2b2f36', b: '#4a90d9' },
    art: [
      '....aaaaaaaaaaaa....',
      '..aa............aa..',
      '.a................a.',
      'bb................bb',
      'bb................bb',
      'bb................bb',
    ],
    at: [2, -2],
  },
  // Round frames around each eye, joined by a bridge; the eyes still show (and glance) inside them.
  {
    id: 'glasses',
    name: 'Glasses',
    slot: 'eyes',
    palette: { a: '#2a2a2a' },
    art: ['aaaaa......aaaaa', 'a...aaaaaaaa...a', 'a...a......a...a', 'a...a......a...a', 'aaaaa......aaaaa'],
    at: [4, 2],
  },
  // Dark lenses over both eyes, with a glint.
  {
    id: 'sunglasses',
    name: 'Sunglasses',
    slot: 'eyes',
    palette: { a: '#151515', w: '#ffffff' },
    art: ['aaaaaaaaaaaaaaaa', '.awaa......awaa.', '..aa........aa..'],
    at: [4, 3],
  },
  // A blue and cream scarf round the bottom of the body, with its end hanging between the legs.
  {
    id: 'scarf',
    name: 'Scarf',
    slot: 'neck',
    palette: { a: '#3f7fe0', b: '#e8e1d5' },
    art: ['aaaaaaaaaaaaaaaaaa', 'bbbbbbbbbbbbbbbbbb', '.........ab.......', '.........ba.......'],
    at: [3, 10],
  },
  // A small blue bow tie under the middle of the body.
  {
    id: 'bow-tie',
    name: 'Bow tie',
    slot: 'neck',
    palette: { a: '#3f7fe0', b: '#2a5bb0' },
    art: ['aa..aa', 'aabbaa', 'aa..aa'],
    at: [9, 9],
  },
  // Brown boots up the whole leg, with dark soles.
  { id: 'boots', name: 'Boots', slot: 'feet', palette: { a: '#8a5a3b', b: '#3b2a20' }, art: ['aa', 'aa', 'bb'], at: [0, 0] },
  // Low red sneakers with white soles.
  { id: 'sneakers', name: 'Sneakers', slot: 'feet', palette: { a: '#d94848', b: '#f5f0e6' }, art: ['aa', 'bb'], at: [0, 1] },
  // A white mug with a blue band and a little steam, held up in the right hand.
  {
    id: 'mug',
    name: 'Coffee mug',
    slot: 'hand',
    palette: { a: '#f5f0e6', c: '#3f7fe0', s: '#9aa3ad' },
    art: ['.s.s.', 'aaaa.', 'cccca', 'aaaaa', 'aaaa.'],
    at: [0, -4],
  },
  // A small blue flag with a white star, on a pole held in the right hand.
  {
    id: 'flag',
    name: 'Small flag',
    slot: 'hand',
    palette: { p: '#8a6a4a', f: '#3f7fe0', w: '#ffffff' },
    art: ['pfff', 'pfwf', 'pff.', 'p...', 'p...', 'p...', 'p...'],
    at: [1, -6],
  },
]

/**
 * Clawd's clips: poses made of its parts. A key left out of a step is open, down, both, 0, 0. On a bot that is not
 * Clawd a clip shows as its lift and lean.
 */
export const CLIPS = [
  // A small sigh: up a little, then eyes closed.
  { id: 'droop', steps: [{ lift: 1, ms: 200 }, { eyes: 'closed', ms: 500 }, { eyes: 'left', ms: 400 }, { eyes: 'closed', ms: 700 }] },
  // Fanning itself with one arm, eyes closed.
  {
    id: 'fan',
    steps: [
      { eyes: 'closed', arms: 'one-up', lean: 1, ms: 140 },
      { eyes: 'closed', ms: 140 },
      { eyes: 'closed', arms: 'one-up', lean: 1, ms: 140 },
      { eyes: 'closed', ms: 140 },
    ],
  },
  // Shaking it off, side to side.
  {
    id: 'shake',
    steps: [{ lean: -1, ms: 70 }, { lean: 1, ms: 70 }, { lean: -2, ms: 70 }, { lean: 2, ms: 70 }, { lean: -1, ms: 70 }, { lean: 1, ms: 70 }, { ms: 150 }],
  },
  // Arms up, bouncing.
  { id: 'cheer', steps: [{ arms: 'up', lift: 1, ms: 180 }, { arms: 'up', ms: 180 }, { arms: 'up', lift: 1, ms: 180 }, { arms: 'up', ms: 180 }, { ms: 200 }] },
  // A quick shiver with its eyes shut.
  {
    id: 'shiver',
    steps: [
      { eyes: 'closed', lean: -1, ms: 60 },
      { eyes: 'closed', lean: 1, ms: 60 },
      { eyes: 'closed', lean: -1, ms: 60 },
      { eyes: 'closed', lean: 1, ms: 60 },
      { eyes: 'closed', lean: -1, ms: 60 },
      { eyes: 'closed', lean: 1, ms: 60 },
      { ms: 200 },
    ],
  },
  // A big yawn, arms up.
  { id: 'yawn', steps: [{ eyes: 'closed', arms: 'up', lift: 1, ms: 700 }, { eyes: 'closed', arms: 'up', ms: 500 }, { eyes: 'closed', ms: 400 }, { ms: 300 }] },
  // Looking one way, then the other.
  { id: 'look-around', steps: [{ eyes: 'left', ms: 500 }, { ms: 250 }, { eyes: 'right', ms: 500 }, { ms: 250 }] },
  // One hop.
  { id: 'hop', steps: [{ lift: 1, ms: 100 }, { arms: 'up', lift: 2, ms: 120 }, { lift: 1, ms: 100 }, { ms: 150 }] },
  // A long stretch upward.
  { id: 'stretch', steps: [{ arms: 'up', lift: 1, ms: 600 }, { eyes: 'closed', arms: 'up', lift: 2, ms: 600 }, { arms: 'up', lift: 1, ms: 300 }, { ms: 300 }] },
]

/**
 * The moves Mini makes by itself: the idle habits, then one reaction for each thing the PC reports. A `say` may hold
 * {n}: the reading that fired it, a whole number (a percentage, or degrees Celsius for "hot"). Every move here also
 * makes sense on a bot that is not Clawd: it walks, speaks, waits and goes home, and its clips show as lift and lean.
 */
export const HABITS = [
  { id: 'walk-taskbar', name: 'Walk the taskbar', habit: { trigger: 'idle', steps: [{ do: 'walk', to: 'taskbar' }, { do: 'play', clip: 'look-around' }, { do: 'wait', ms: 1500 }, { do: 'home' }] } },
  { id: 'sit-window', name: 'Sit on a window', habit: { trigger: 'idle', steps: [{ do: 'walk', to: 'window-top' }, { do: 'sit', ms: 8000 }, { do: 'home' }] } },
  { id: 'hang-title', name: 'Hang from a title bar', habit: { trigger: 'idle', steps: [{ do: 'walk', to: 'window-top' }, { do: 'hang', ms: 5000 }, { do: 'home' }] } },
  { id: 'peek-edge', name: 'Peek from behind a window', habit: { trigger: 'idle', steps: [{ do: 'walk', to: 'window-top' }, { do: 'peek', ms: 4000 }, { do: 'home' }] } },
  { id: 'nap', name: 'Nap', habit: { trigger: 'idle', steps: [{ do: 'play', clip: 'yawn' }, { do: 'nap', ms: 10000 }, { do: 'play', clip: 'stretch' }] } },
  { id: 'watch-cursor', name: 'Watch the cursor', habit: { trigger: 'idle', steps: [{ do: 'look-at-cursor', ms: 6000 }] } },

  { id: 'react-battery-low', name: 'Battery low', habit: { trigger: 'battery-low', steps: [{ do: 'play', clip: 'droop' }, { do: 'say', text: 'Battery at {n}%' }] } },
  { id: 'react-charger-in', name: 'Charger in', habit: { trigger: 'charger-in', steps: [{ do: 'play', clip: 'cheer' }, { do: 'say', text: 'Plugged in. Thanks.' }] } },
  { id: 'react-charger-out', name: 'Charger out', habit: { trigger: 'charger-out', steps: [{ do: 'play', clip: 'look-around' }, { do: 'say', text: 'On battery now.' }] } },
  { id: 'react-cpu-busy', name: 'Busy processor', habit: { trigger: 'cpu-busy', steps: [{ do: 'play', clip: 'fan', times: 2 }, { do: 'say', text: 'Processor at {n}%. Busy day.' }] } },
  { id: 'react-memory-high', name: 'Memory nearly full', habit: { trigger: 'memory-high', steps: [{ do: 'play', clip: 'stretch' }, { do: 'say', text: 'Memory at {n}%. It is getting crowded in here.' }] } },
  { id: 'react-hot', name: 'Too hot', habit: { trigger: 'hot', steps: [{ do: 'play', clip: 'fan', times: 3 }, { do: 'say', text: 'Phew, {n}°C.' }] } },
  { id: 'react-disk-low', name: 'Drive nearly full', habit: { trigger: 'disk-low', steps: [{ do: 'play', clip: 'droop' }, { do: 'say', text: 'Only {n}% of the drive is free.' }] } },
  { id: 'react-network-lost', name: 'Network lost', habit: { trigger: 'network-lost', steps: [{ do: 'play', clip: 'look-around', times: 2 }, { do: 'say', text: 'The network is gone.' }] } },
  { id: 'react-network-back', name: 'Network back', habit: { trigger: 'network-back', steps: [{ do: 'play', clip: 'hop' }, { do: 'say', text: 'Back online.' }] } },
  { id: 'react-welcome-back', name: 'Welcome back', habit: { trigger: 'welcome-back', steps: [{ do: 'wave', ms: 1500 }, { do: 'say', text: 'Welcome back.' }] } },
  { id: 'react-late-night', name: 'Late at night', habit: { trigger: 'late-night', steps: [{ do: 'play', clip: 'yawn' }, { do: 'say', text: 'It is late. Sleep soon?' }] } },
  { id: 'react-window-gone', name: 'Window gone', habit: { trigger: 'window-gone', steps: [{ do: 'walk', to: 'taskbar' }, { do: 'play', clip: 'shake' }, { do: 'say', text: 'That window left.' }, { do: 'home' }] } },
]
