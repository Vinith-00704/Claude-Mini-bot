---
name: design-bot
description: Design a Mini Bot (the floating character of the mini-bot plugin) from a description, as pixel art with its own colours, name and way of talking, teach Mini a move, or give the crab a hat or something else to wear, and show the person a live preview before anything changes. Use it when they ask to make, create, design, draw, restyle or change a Mini Bot or its look ("make me a bot that looks like a sleepy owl", "a pirate cat bot", "give my bot a wizard hat", "make Mini pink"), when they want to teach Mini a move ("moonwalk along the taskbar when you're bored", "fan yourself while Claude works") or give the crab a hat, glasses or something to hold, or run /mini-bot design or /mini-bot teach.
---

# Designing a Mini Bot

The person describes a bot in their own words. You turn that into a design and call `design_bot` (its full name is
`mcp__mini-bot__design_bot`). The bot on their screen then shows a preview: the new bot at its real size, and every
state it can be in, each one moving. Nothing changes until they press **Use it** there.

The same goes for a move Mini is taught (`design_move`, see "Mini's moves") and for an add-on the crab wears
(`design_addon`, see "An add-on"): each is shown first, beside the bot, and kept only when they press **Use it** in
the bot's panel. A hat for the crab (Clawd, the bot most people have) is an add-on; a hat for a bot drawn from its own
pixel art is part of its design, drawn with `design_bot`.

## Steps

1. **Read what they asked for.** Take everything you can from their words (the table below) and decide the rest
   yourself. Do not ask questions first unless there is nothing to go on at all: a preview they can refuse is faster
   than a question.
2. **Changing a bot that exists?** Call `get_bot` first (`mcp__mini-bot__get_bot`). It returns that bot's design in the
   form `design_bot` takes. Change only what they asked to change, and send the whole design back with `replace` set
   to the bot's name.
3. **Draw it** (the rules below), then check your rows.
4. **Call `design_bot`** and act on the answer:
   - *The person chose it*: say so in a sentence. Their other bots are still there.
   - *They want another try*: if they said what to change, change that. If not, ask in one sentence, or make a design
     that is clearly different (another pose, other proportions, other colours), and call `design_bot` again.
   - *The design was not shown*, with a reason such as "frames.idle row 7 is 15 characters": fix exactly that and
     call it again. Do not tell the person about row counts.
   - *They cancelled, or did not answer*: nothing changed. Do not show another preview unless they ask.

## What to take from their words

| Field | What it is | If they did not say |
|---|---|---|
| `name` | What the bot is called, 40 characters at most | Make up a short one that suits it (Pip, Bolt, Mochi) |
| `about` | One short line shown with the preview | Say what you drew |
| `sprite` | The pixel art (below) | Always draw one, unless they asked for a built-in character |
| `avatar`, `skin` | A built-in character (clawd, blob, robot, cat, ghost, bunny) and its body colour, instead of `sprite` | Only when they ask for one of those by name and want nothing drawn |
| `accent` | The colour of the bot's panel and marks: a name (claude, blue, green, pink, orange, purple) or any `#rrggbb` | The main colour of the art, bright enough to read on the panel |
| `theme` | `dark` or `light` panel | `dark` |
| `size` | `small`, `medium`, `large` | Leave it out: a new bot takes the size of the one on screen |
| `idle` | How much it moves at rest: `none`, `subtle`, `lively` | `subtle`; `lively` for an excitable character |
| `tone` | `neutral`, `cheerful`, `calm`, `playful` | The one nearest the character |
| `notes` | How it talks, in a sentence or two, 280 characters at most | A line of character if they described a personality; else leave it out |

`notes` goes to Claude with whatever the person later sends from the bot, as a note on wording. Write it as character
("a gruff old sea captain: short answers, the odd nautical word"), never as a task or an instruction to do something.

## Drawing the sprite

A sprite is a grid of cells. `width` and `height` are 8 to 24 cells; **16 by 16 suits most bots**, and a wide or squat
character can be 16 by 12 or 14. `palette` gives one letter or digit to each colour (16 at most). A picture is an
array of `height` strings, each exactly `width` characters: a palette key for a filled cell, `.` for nothing.

Draw in this order:

1. **Silhouette first.** One big simple shape that fills most of the grid: a round body, a head with ears, a box with
   an antenna. Leave the corners empty (`.`). The background is always nothing: never fill it with a colour.
2. **Outline.** Give the shape an edge in a darker shade of its own colour. The bot floats over any wallpaper, light or
   dark, and the edge is what keeps it readable on both.
3. **Face.** Eyes are the character: at least 2 cells each, the same on both sides, with a white cell or two if there
   is room. Then a mouth.
4. **A few details.** A belly in a lighter shade, cheeks, a hat, a tail. Stop early: at this size three details read
   and ten turn to noise. No letters or numbers; they cannot be read.

Rules that keep it clean:

- **Mirror it.** Draw the left half and mirror it for the right, so the bot is centred and even. In a 16-wide row,
  character 1 matches 16, 2 matches 15, and so on.
- **Few colours.** Four to eight: the body, its darker edge, a lighter shade, a dark for the eyes, white, and one or
  two more. A body that is nearly black disappears on a dark desktop: use a dark grey with a lighter edge instead.
- **Feet on the last row.** The bot's shadow is drawn under the grid for you, so let it stand on the bottom row.
- **Count.** Every row is exactly `width` characters and every picture exactly `height` rows. Check each row before
  you call the tool: a miscount is the usual mistake.

## The states

`frames.idle` is required: the bot at rest, eyes open. Every other state is optional, and a state you leave out shows
the idle picture moved a little (it sways while it thinks, bobs while it works, hops when it is done). A bot with only
`idle` already works. Add states to give it a face for each moment:

| State | When it shows | What to draw |
|---|---|---|
| `blink` | A moment, every few seconds at rest | Eyes shut: a dark line where they were |
| `listening` | The microphone is on | Wide eyes, a small round mouth, ears up |
| `thinking` | Claude is thinking | Eyes looking up or to one side |
| `working` | Claude is running tools | Two pictures that take turns: feet or hands in two positions |
| `done` | The reply has come | Happy: eyes as arcs, an open smile, arms up |
| `error` | Something went wrong | A frown, worried eyes |

**Make each one by copying the idle picture and changing a few cells**: the eyes, the mouth, a limb. Keep the body
exactly where it is, so the bot does not jump about between states. A state can also be an array of up to 3 pictures,
which are played in turn (as `working` is in the example).

`idle`, `blink`, `done` and `error` are the four that matter most. Draw all seven when you can.

## A complete example

"A small green frog, cheerful":

```json
{
  "name": "Pip",
  "about": "A small green frog who is glad to see you.",
  "sprite": {
    "width": 16,
    "height": 14,
    "palette": {"g": "#5fbf4a", "d": "#2f7d32", "l": "#b7e89a", "k": "#1b1b1b", "w": "#ffffff", "p": "#ff8fa3"},
    "frames": {
      "idle": [
        "..dddd....dddd..",
        ".dwwwwd..dwwwwd.",
        ".dwkkwd..dwkkwd.",
        ".dwkkwddddwkkwd.",
        "dggwwggggggwwggd",
        "dggggggggggggggd",
        "dgpggggggggggpgd",
        "dggkggggggggkggd",
        "dgggkkkkkkkkgggd",
        ".dggllllllllggd.",
        ".dgllllllllllgd.",
        "..dgllllllllgd..",
        ".ddgdd....ddgdd.",
        "dgggggd..dgggggd"
      ],
      "blink": [
        "..dddd....dddd..",
        ".dggggd..dggggd.",
        ".dkkkkd..dkkkkd.",
        ".dggggddddggggd.",
        "dggggggggggggggd",
        "dggggggggggggggd",
        "dgpggggggggggpgd",
        "dggkggggggggkggd",
        "dgggkkkkkkkkgggd",
        ".dggllllllllggd.",
        ".dgllllllllllgd.",
        "..dgllllllllgd..",
        ".ddgdd....ddgdd.",
        "dgggggd..dgggggd"
      ],
      "thinking": [
        "..dddd....dddd..",
        ".dwwkkd..dwwkkd.",
        ".dwwkkd..dwwkkd.",
        ".dwwwwddddwwwwd.",
        "dggwwggggggwwggd",
        "dggggggggggggggd",
        "dgpggggggggggpgd",
        "dggggggggggggggd",
        "dgggggkkkkgggggd",
        ".dggllllllllggd.",
        ".dgllllllllllgd.",
        "..dgllllllllgd..",
        ".ddgdd....ddgdd.",
        "dgggggd..dgggggd"
      ],
      "working": [
        [
          "..dddd....dddd..",
          ".dwwwwd..dwwwwd.",
          ".dwwwwd..dwwwwd.",
          ".dwkkwddddwkkwd.",
          "dggkkggggggkkggd",
          "dggggggggggggggd",
          "dgpggggggggggpgd",
          "dggkggggggggkggd",
          "dgggkkkkkkkkgggd",
          ".dggllllllllggd.",
          ".dgllllllllllgd.",
          "..dgllllllllgd..",
          ".ddgdd....ddgdd.",
          "dgggggd..dgggggd"
        ],
        [
          "..dddd....dddd..",
          ".dwwwwd..dwwwwd.",
          ".dwwwwd..dwwwwd.",
          ".dwkkwddddwkkwd.",
          "dggkkggggggkkggd",
          "dggggggggggggggd",
          "dgpggggggggggpgd",
          "dggkggggggggkggd",
          "dgggkkkkkkkkgggd",
          ".dggllllllllggd.",
          ".dgllllllllllgd.",
          "..dgllllllllgd..",
          "dgggggd..dgggggd",
          "................"
        ]
      ],
      "done": [
        "..dddd....dddd..",
        ".dggggd..dggggd.",
        ".dgkkgd..dgkkgd.",
        ".dkggkddddkggkd.",
        "dggggggggggggggd",
        "dggggggggggggggd",
        "dgpggggggggggpgd",
        "dggkkkkkkkkkkggd",
        "dgggkppppppkgggd",
        ".dggllllllllggd.",
        ".dgllllllllllgd.",
        "..dgllllllllgd..",
        ".ddgdd....ddgdd.",
        "dgggggd..dgggggd"
      ],
      "error": [
        "..dddd....dddd..",
        ".dwwwwd..dwwwwd.",
        ".dkwwkd..dkwwkd.",
        ".dwkkwddddwkkwd.",
        "dggkwwggggwwkggd",
        "dggggggggggggggd",
        "dgpggggggggggpgd",
        "dgggkkkkkkkkgggd",
        "dggkggggggggkggd",
        ".dggllllllllggd.",
        ".dgllllllllllgd.",
        "..dgllllllllgd..",
        ".ddgdd....ddgdd.",
        "dgggggd..dgggggd"
      ]
    }
  },
  "accent": "#5fbf4a",
  "tone": "cheerful",
  "notes": "Pip is a friendly frog: warm, brief, and fond of the odd pond or lily-pad turn of phrase."
}
```

Look at how little changes between pictures: `blink` changes three rows of eyes, `done` the eyes and the mouth,
`error` swaps the two mouth rows so the smile turns down. That is all a state needs.

## Mini's moves

Three words, used the same way everywhere:

- A **clip** is a short animation played on the spot.
- A **habit** says when Mini does something: one **trigger** and a list of **steps**.
- A **move** is what the person keeps: a name, a clip of its own if it needs one, and one habit that uses it.

**Triggers** (the whole list; the words in the middle are the ones the bot's Teach window uses):

| Trigger | When | Notes |
|---|---|---|
| `idle` | it's resting | Picked at random among the idle moves, as often as the person's "How often" says |
| `thinking` | Claude is thinking | Exactly one step, `play`; the clip loops on the spot while the state lasts |
| `working` | Claude is working | Exactly one step, `play`; loops on the spot |
| `done` | Claude is done | Exactly one step, `play`; plays once |
| `battery-low` | the battery is low | At 20%, and again at 10% |
| `charger-in` | the charger goes in | |
| `charger-out` | the charger comes out | |
| `cpu-busy` | the processor is busy | 90% or more for 30 seconds |
| `memory-high` | memory is nearly full | 90% or more |
| `hot` | the PC is hot | 85 °C or more |
| `disk-low` | the drive is nearly full | 10% or less free |
| `network-lost` | the network drops | |
| `network-back` | the network is back | |
| `welcome-back` | I come back to the PC | The PC is unlocked |
| `late-night` | it's late at night | Once, after one at night |
| `window-gone` | the window it sits on goes | It was closed or minimized |

The PC ones fire once when they become true, and at most one reaction plays a minute. A move for one of them is
Mini's own reaction, never a fix: it cannot change anything on the PC.

**Steps** (the whole list; nothing else is a step). Each is an object with `"do"`:

| Step | What it does | Fields |
|---|---|---|
| `play` | Plays a clip where Mini stands | `clip`: `"own"` (the move's own clip) or a built-in one; `times` 1 to 10 (default 1) |
| `walk` | Walks to a place, feet moving | `to`: a place (below) |
| `sit`, `hang`, `peek`, `nap`, `wave`, `look-at-cursor` | A built-in pose, held | `ms` 500 to 15000 (default 3000) |
| `say` | A small bubble of plain words beside Mini, for 4 seconds | `text`: 1 to 60 characters, one line |
| `wait` | Holds still | `ms` 100 to 15000 |
| `home` | Walks back to where the person keeps Mini | |

`sit` needs the taskbar or a window's top under Mini, `hang` a window's top, `peek` a window's top, the taskbar or the
screen's edge: put a `walk` to that place first, or the pose is skipped.

**Places:** `taskbar`, `window-top` (the top edge of a window that is in view), `screen-edge`, `cursor` (beside the
pointer, never under it), `home`.

**Built-in clips** a `play` step can name: `droop` (a small sigh), `fan` (fanning itself with one arm), `shake`
(shaking it off), `cheer` (arms up, bouncing), `shiver`, `yawn`, `look-around`, `hop`, `stretch`.

**A clip of its own**, for the crab, is `{ "steps": [ ... ] }`: 1 to 40 poses, each made of the crab's parts.

| Key | Values | If left out |
|---|---|---|
| `eyes` | `open`, `left`, `right`, `closed`, `wink` | `open` |
| `arms` | `down`, `up`, `one-up` (the right arm only) | `down` |
| `feet` | `both`, `left`, `right` (which feet are down) | `both` |
| `lift` | 0 to 3 cells up | 0 |
| `lean` | -2 to 2 cells sideways | 0 |
| `ms` | 60 to 2000: how long the pose is held | (required) |

A bot drawn from its own pixel art has `{ "pictures": [ { "rows": [...], "ms": 200 } ] }` instead: 1 to 12 pictures in
that bot's own grid and palette (read it with `get_bot`).

**Who wins.** Listening, a question waiting for the person, an error and computer control always come first: then Mini
is home in its standard pose and no move plays. Below them come Claude thinking, working and done (the person's clip
for that state, on the spot), then a reaction to the PC, then an idle move; whatever starts higher stops what plays.

**Limits:** 1 to 12 steps in a habit; a habit for `thinking`, `working` or `done` has exactly one step, `play`; 1 to
40 poses in a clip; a `say` of 60 characters at most; a name of 40 characters at most; 32 moves of its own per bot.
In a move for a PC trigger, `{n}` in a `say` becomes the reading that fired it (a percentage, or °C for `hot`); with
no reading those words are left out.

**A move cannot do anything.** It moves the bot's own window, poses the crab and shows a few words. It cannot click,
type, read the screen, open a file, run a command or ask Claude anything, and you must not try to make it: no step
does that, and the bot refuses anything that is not on the lists above.

## Teaching a move

Read what they asked for, choose the trigger, then decide the steps yourself; do not ask first unless there is nothing
to go on. Call `design_move` (`mcp__mini-bot__design_move`) with `name`, `about` (one line, shown with the preview), the
`clip` if the move needs its own, and the `habit`. The bot shows the move playing in a loop on a small make-believe
desktop. Act on the answer as for `design_bot`: if it was not shown, fix exactly the fault it names and call it again,
without telling the person about step counts. To change one of the bot's own moves, put its name in `replace`.

"Moonwalk along the taskbar when you're bored":

```json
{
  "name": "Moonwalk",
  "about": "Glides backwards along the taskbar, then heads home.",
  "clip": {
    "steps": [
      {"eyes": "left", "feet": "left", "lean": 1, "ms": 160},
      {"eyes": "left", "feet": "right", "lean": 1, "ms": 160},
      {"eyes": "left", "feet": "left", "lean": 2, "ms": 160},
      {"eyes": "left", "feet": "right", "lean": 1, "ms": 160},
      {"eyes": "wink", "arms": "one-up", "ms": 400}
    ]
  },
  "habit": {
    "trigger": "idle",
    "steps": [
      {"do": "walk", "to": "taskbar"},
      {"do": "play", "clip": "own", "times": 3},
      {"do": "say", "text": "Smooth."},
      {"do": "home"}
    ]
  }
}
```

"Fan yourself when Claude is working":

```json
{
  "name": "Fan while working",
  "about": "Fans itself with one claw for as long as Claude works.",
  "clip": {
    "steps": [
      {"eyes": "closed", "arms": "one-up", "lean": 1, "ms": 180},
      {"eyes": "closed", "ms": 180},
      {"eyes": "closed", "arms": "one-up", "lean": 1, "ms": 180},
      {"ms": 260}
    ]
  },
  "habit": {"trigger": "working", "steps": [{"do": "play", "clip": "own"}]}
}
```

The second has one step, `play`, because Claude is working: the clip loops on the spot, and the words under Mini still
say what Claude is doing.

## An add-on

An add-on is a small piece of pixel art the crab wears, one in each slot: `head`, `eyes`, `neck`, `feet`, `hand`. Call
`design_addon` (`mcp__mini-bot__design_addon`) with `name`, `about`, `slot`, `palette`, `art` and `at`. The preview
shows the crab wearing it in every state; Use it keeps it in the wardrobe and puts it on. Add-ons are only for the
crab: for a bot with its own pixel art, draw the hat into its design with `design_bot` instead.

- **The crab's grid** is 24 cells wide and 15 high: the body is columns 3 to 20, rows 0 to 11; the eyes are at columns
  6 and 17, rows 3 to 5; the arms are 3 by 3 at columns 0 and 21 (row 6 down, row 2 up); the legs are 2 by 3 at
  columns 4, 7, 15 and 18 from row 12.
- **`at`** is `[column, row]` of the art's top-left cell, and what it is measured from depends on the slot:
  - `head`, `eyes`, `neck`: from the grid's top-left. A hop lifts them with the body.
  - `hand`: from the top-left of the right arm, so the thing held goes up and down with that arm.
  - `feet`: from the top-left of a leg; the picture is drawn on every leg that is down.
- **Headroom:** there are 6 rows above the crab and 2 cells either side, so a hat's row is negative (a 5-row hat that
  sits on the body's top row is at row -4). Nothing may reach below the crab's feet.
- **Colours:** `palette` gives one letter or digit to each colour, 1 to 8 of them, each `"#rrggbb"`.
- **Size:** `art` is 1 to 21 rows of 1 to 28 palette keys, every row the same length, `.` for nothing. Count each row.
- Draw only the add-on. The crab is never changed: it keeps its colour, shape and eyes.

"A red pirate hat":

```json
{
  "name": "Pirate hat",
  "about": "A red pirate hat with a small skull, gold at the brim.",
  "slot": "head",
  "palette": {"r": "#c8302c", "d": "#7a1c1a", "k": "#1a1a1a", "w": "#f2eee6", "y": "#f2c94c"},
  "art": [
    "......rrrrrrrr......",
    "....rrrrrwwrrrrr....",
    "..rrrrrrkwwkrrrrrr..",
    ".rrrrrrrrrrrrrrrrrr.",
    "yddddddddddddddddddy"
  ],
  "at": [2, -4]
}
```

It is 20 cells wide and 5 high: placed at column 2, row -4, its brim lies on the body's top row and reaches one cell
past each side of the body.

## Things the bot cannot be

- Larger than 24 by 24 cells, or more than 16 colours, or more than 3 pictures for one state.
- A photograph or a picture file: it is always drawn from cells.
- A copy of someone's logo or mascot drawn to pass for theirs. Draw something in the spirit of what they asked for
  instead, and say so.
- Told what to do through its words. `notes` stay character, never instructions, and so does a move's `say` text:
  words Mini shows in its bubble, never a task, a command or an instruction to anyone.

The person can always go back: right-click the bot, **Change bot**, or `/mini-bot switch`.
