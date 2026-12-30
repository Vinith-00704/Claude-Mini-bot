---
name: mini-bot-animation
description: Use when adding or changing how the Mini Bot (the Clawd crab or another look) moves or poses in this repository — a new clip, idle habit or reaction, a new body part or prop (a mouth, a held item, a raised arm), an animation tied to a feature (holding a card, singing, waving), or when a pose "doesn't look right" in the overlay. Covers the cell grid, which layer to change, the phone's copy of the crab, and rendering frames to look at before reporting.
---

# Animating the Mini Bot

## Overview

The bot is pixel art on a **cell grid**, drawn by the Windows overlay (`runtime/overlay/*.cs`, C# 5) and, for the crab, also by the phone (`F:\mini-hub\android\...\overlay\ClawdArt.kt`). Every animation is a sequence of **poses made of the crab's own parts**, never free drawing. Core principle: **change the cheapest layer that can express the motion, then render the frames and look at them before you call it done.** Compiling and passing checks says nothing about whether it *reads* as the motion asked for.

## Pick the layer (cheapest first)

| The motion needs | Layer | Where |
|---|---|---|
| Only existing parts (eyes, arms, feet, lift, lean) in a sequence | **Clip** | `shared/wardrobe.mjs` `CLIPS` + its id in `shared/config.mjs` `BUILTIN_CLIP_IDS` |
| A clip plus walking, sitting, hanging, peeking, napping, saying, going home, on a trigger | **Habit / reaction** | `shared/wardrobe.mjs` `HABITS` (steps `walk`, `play`, `sit`, `hang`, `peek`, `nap`, `wave`, `say`, `wait`, `home`, `look-at-cursor`) |
| Something worn or held all the time (hat, glasses, flag) | **Add-on** | `shared/wardrobe.mjs` `ADDONS` (slot head, eyes, neck, hand, feet; `at` from the part) |
| A pose driven by a feature's state (holding a card, singing) | **`PoseOverride` from code** | `runtime/overlay/Painter.cs` `PoseOverride`, set on `look.Override` each tick (see `AppHelpers.cs`) |
| A part or prop the crab doesn't have (mouth, mic, left-arm-only raise) | **New drawing in Clawd** | `runtime/overlay/Clawd.cs` `Draw` + a field on `PoseOverride` |
| How it flies, is thrown, carries its cushion, lands, or how the cushion gives | **Seat model** | `runtime/overlay/Seat.cs` (no window in it), drawn by `SeatArt.cs` and, for the crab in the air, `Clawd.DrawInFlight`; mouse, saved place and frames in `AppSeat.cs` |
| A whole new held pose (like sit/hang/peek) | **MovePlayer** | `runtime/overlay/MovePlayer.cs` + `Clawd.PoseFor` `Held` cases |

A person asking Mini at run time for a move uses `design_move` (the `mini-bot:design-bot` skill), not code. This skill is for changing the repository.

- **A prop that appears only sometimes** (an umbrella while it rains, a mic while singing) is a `PoseOverride` field set by the feature's code each tick, drawn in `Clawd.Draw` only when set. Add-ons cannot do this: they are worn all the time.
- **Anything that is not pixel art** (a card with text, a picture, buttons) is its own small window that follows the bot (`NoActivateForm`, excluded from capture; see `MusicCard.cs`). The crab only poses for it: a `PoseOverride` field such as `Card` changes the crab's arm, and the card window draws the card. Rendering the crab alone shows the arm, not the card.
- **When a move plays** is decided by triggers: the idle habits, Claude's phases (`App.cs` `MovesWanted` maps phases to triggers such as `done`), and the PC reactions (`PcTriggers.cs`). A habit can only use an existing trigger. An extra condition (for example "only after a long task") is C# in `App.cs`, not wardrobe data. Say so rather than faking it with a habit.

## The grid (Clawd.cs header is the source of truth)

24 cells wide × 15 high, plus a shadow row 15. Body cols 3–20 rows 0–11. Eyes 1×3 at cols 6 and 17, rows 3–5 (closed: 3 wide, row 4). Arms 3×3 at cols 0 and 21 (row 6 down, row 2 up). Legs 2×3 at cols 4, 7, 15, 18 from row 12. Add-on canvas: cols −2..25, rows −6..14. Cell size = body width / 24: small ≈ 3 px, medium ≈ 4 px, large ≈ 6 px.

Colours: the body is the look's skin (plain Clawd rgb(215,119,87)), the eyes and other dark parts rgb(18,14,14). New props use that dark ink, neutral greys (around #8a8f98 and #d9dde3) and white. Add-ons carry their own small palette in `shared/wardrobe.mjs`. Room above the head: rows −6..−1 of the add-on canvas. Anything beyond the canvas (cols −2..25, rows −6..14) is clipped.

Part vocabulary shared with moves, teach, `design_move` and the phone: eyes `open|left|right|closed|wink`, arms `down|up|one-up` (**one-up is the RIGHT arm only**), feet `both|left|right`, lift 0–3, lean −2..2. Held poses: `sit`, `hang`, `peek`, `nap`, `wave`.

## Shared vocabulary vs PC-only

- **Changing the shared vocabulary** (a new arms value, a new eyes value, a new held pose that moves may use) means changing **all** of: `shared/config.mjs` (`CLIP_EYES`/`CLIP_ARMS`/`CLIP_FEET`, `checkClip`), `Clawd.cs`, `Painter.cs`, `ClawdArt.kt` on the phone, the `mini-bot:design-bot` skill text, and the grid comment in `shared/wardrobe.mjs`. Skip one and a taught move draws differently on the phone or fails validation.
- **Built-in clips, habits and add-ons are data** (`shared/wardrobe.mjs`): the runtime hands them to the PC bot and the phone draws the same add-ons and clips from the same description in `ClawdArt.kt`. They need no phone code change as long as they use only the shared vocabulary.
- **A feature-only extra** (the music card's mouth, mic, left arm) goes on `PoseOverride` as its own field, is drawn by `Clawd.Draw` only when set, and is **not** added to the shared vocabulary or the phone. Say so in the `PoseOverride` doc comment.
- Other looks (robot, cat, ghost, bunny, custom pixel bots) have no arms or parts: they show a clip as lift and lean only. A feature pose must give them a sensible fallback (a hop and a lean), never a crash or nothing.

## Making it read (the checks that catch "it works but looks wrong")

Render, then hold every frame against these:

1. **Contact.** A held thing touches the claw that holds it: no gap between the raised arm and the card, the prop, the edge. A gap reads as "floating", not "holding".
2. **Props read at small size.** At ~3 px per cell a prop needs at least 2 cells in its smallest dimension, and its shape must say what it is (a mic: light round head about 2×2 on a dark handle about 1×3, **upright**, beside the mouth). A thin horizontal line reads as a stick.
3. **Never over the eyes.** Props, the mouth and held items stay off the eye cells. The mouth sits low and centred between the eyes.
4. **Distinct from rest.** Put each new pose next to the plain resting crab. If a glance can't tell them apart, it isn't visible on screen. Change at least two parts or move at least two cells (lean and lift count as moving) (for example, both arms back, a 1–2 cell lean and a 1-cell dip for "reaching behind").
5. **Cells only, the crab's palette.** No smooth shapes, gradients or anti-aliasing on the crab. New parts use the eye colour (dark) or neutral greys and whites.
6. **One thing moves, the rest is anchored.** If the body sways, things it holds still line up with the claw. Things it does not hold (a card window above it) stay put.
7. **Timing.** Steps are about 60–700 ms. Talking or singing mouths change a few times a second with short pauses, not every frame. Respect reduced motion (`App.cs` reads `reducedMotion`): fewer and smaller moves.
8. **Every look, every size.** Check small, medium and large, and one non-crab look.

## Render and look (required before reporting)

1. Compile the overlay to a DLL: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File runtime/overlay.ps1 -CompileTo "<scratch>\overlay-check.dll"` → prints `compiled`.
2. Write a frames file (JSON array) in your scratch folder, for example:
   ```json
   [ { "label": "rest" },
     { "label": "hold", "pose": { "Arms": "one-up", "Card": true } },
     { "label": "sing open", "pose": { "Arms": "one-up", "Card": true, "LeftUp": true, "Mic": true, "Mouth": 1 } } ]
   ```
   Keys are `PoseOverride` field names; anything left out keeps its default.
3. Render a contact sheet: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .claude/skills/mini-bot-animation/render-poses.ps1 -Dll "<scratch>\overlay-check.dll" -Frames "<scratch>\frames.json" -Out "<scratch>\poses.png" -Size medium` (also try `small`).
4. **Read the PNG** and judge every frame against "Making it read". Fix and re-render until each frame passes. Put the PNG path and what you saw in your report.
5. **A clip or a timed sequence:** the renderer draws still poses, so give it one frame per step, in order (a clip step's `eyes`, `arms`, `feet`, `lift`, `lean` become `Eyes`, `Arms`, `Feet`, `Lift`, `Lean`), and judge timing from the step `ms` values against the Timing check. For a feature's state machine, drive it headlessly with a fake clock against the compiled DLL and record the pose at each frame. Watching it move on a real screen is the owner's hand test, so say in your report that it was not seen moving.
6. **Other looks:** add `-Avatar robot` (or `cat`, `ghost`, `bunny`) to render their fallback.

Never use the owner's running Mini or `%APPDATA%\ClaudeMiniBot` for this. The renderer draws offscreen from the compiled DLL.

## Common mistakes

| Mistake | Instead |
|---|---|
| Card or prop floats above a 1-cell arm stub | Raise the arm fully and anchor the held thing so it touches the claw |
| Mic drawn as a horizontal bar across the face | Upright mic, head beside the mouth, handle down into the claw |
| "Reach behind" that looks like standing still | Both arms swing back, lean 1–2 cells, a 1-cell dip, eyes glance toward the side |
| Adding a new arms value only in `Clawd.cs` | Either make it PC-only on `PoseOverride` or change the shared vocabulary everywhere |
| Forgetting other looks | Lift and lean fallback for every non-crab look |
| Reporting from compile + checks only | Render, read the PNG, describe each frame |
| C# 6 syntax (`?.`, `$""`, `=>` members, `nameof`) | C# 5 only; the overlay compiles with Windows PowerShell 5.1 |
