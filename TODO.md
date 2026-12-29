# Claudy TODO

Ordered by dependency, not by how it was requested. Items build on each other in
this order — do them top to bottom unless a later item is specifically wanted first.

## 1. Sprite-based icon system (unblocks #2 and #3) — DONE 2026-08-16

Generated `follow.png`, `prompt.png`, `back.png` via PixelLab `create-image-pixflux`
(32x32, `no_background: true`) into `Assets/icons/`. Toy submenu reuses `ball.png`
directly rather than a separate icon. `RadialItem` (new class in `RadialMenu.xaml.cs`)
carries `SpritePath` and renders via `Image` + `RenderOptions.BitmapScalingMode`,
same pattern as `ToyMarker`. `prompt.png` exists but isn't wired to a menu item yet
- that's #4.

Replace emoji glyphs used as *UI chrome* (radial menu items, submenu/back icons)
with small bitmap icons. This is prep work both the radial menu rework and the
emoji-color fix depend on, so do it first.

- Generate small (32x32-ish) icon sprites via PixelLab for whatever the top-level
  radial items end up being (see #3): a "follow/wave" icon, a "toy" icon, a
  "prompt/chat" icon, plus a "back" icon for leaving a submenu.
- `RadialMenu.xaml.cs` currently renders each item as an emoji `TextBlock` inside
  a ball (`("emoji", "label", action)` tuples). Change the item shape to carry
  either an emoji *or* an image path, and render via an `Image` control the same
  way `ToyMarker` already does when a `spritePath` is supplied (see
  `ToyMarker.xaml.cs` constructor - same pattern, reuse it).
- Toy submenu items (#3) can reuse the *existing* toy sprites (`ball.png` etc.)
  at small size instead of needing new icons.

## 2. Emoji-not-color fix — DONE 2026-08-16

Confirmed the quick test doesn't work (tried `FontFamily="Segoe UI Emoji"` +
`TextOptions.TextFormattingMode="Display"` on `InfoBubble`'s TextBlock,
rebuilt, triggered the pat-reaction heart bubble, screenshotted and zoomed in
- still a flat white glyph). Reverted that and built the real fix:

- `EmojiIcons.cs` (new) - a lookup of emoji character → `Assets/icons/*.png`
  (or `Assets/toys/ball.png` for 🎾, `Assets/icons/follow.png` for 👋 - reused
  existing assets rather than regenerating), plus `SetRichText(TextBlock, text)`
  which scans the string and builds `TextBlock.Inlines` as alternating `Run`
  (plain text) / `InlineUIContainer(Image)` (icon) segments. Falls back to the
  raw emoji character in a `Run` if its icon file is missing, same tolerant-
  loading pattern as the mood/talk sprites.
- Generated 14 icons via `create-image-pixflux` (32x32, `no_background: true`):
  emoji_happy/sleepy/bored/excited/eyes/cookie/sparkle/heart/devil/laugh/
  flushed/party/point, plus emoji_yarn (generated but turned out unused -
  🧶 only appears as a `ToyMarker` emoji fallback, never in bubble text).
- `InfoBubble.xaml.cs` now calls `EmojiIcons.SetRichText(MessageText, text)`
  instead of `MessageText.Text = text` - this covers every mood/casual/social
  bubble in one place. Verified live via the pat-reaction heart bubble
  (screenshotted + zoomed in - hearts render pink now, not a white outline).

**Not covered / left alone:** the tray icon's native WinForms `ContextMenuStrip`
text (`"🧶 Yarn"` etc.) is a completely different rendering pipeline (GDI-based,
not WPF) and wasn't touched - if that also needs fixing later it's a separate,
more invasive job (owner-drawn menu items). `PromptWindow`'s question text
(whatever Claude's `ask_user` call passes in) also isn't run through
`EmojiIcons` - only bubble text was in scope here.

## 3. Radial menu levels (depends on #1) — DONE 2026-08-16

`RadialItem.Children` + `RadialMenu.RenderLevel()` (re-clears and rebuilds
`ItemsCanvas`, re-runs the staggered elastic launch animation) + a `Stack` of
parent levels for Back navigation. Top level is currently **Follow, Toy**
(Prompt deliberately left out until #4 gives it something to do). Toy submenu
is **Ball, Back** only (Yarn/Wand dropped per #5/#6, not carried over).
Verified live: menu opens with real icons, Toy → submenu with correct
animation replay, Back → returns to root, no stray state between levels.

**Bug found and fixed during this**: rapid clicks (click a leaf item, or
click-away right as the window is losing activation) could call `Close()`
on the `RadialMenu` window while a previous `Close()` was still tearing it
down → `InvalidOperationException: Cannot ... Close ... while a Window is
closing`, crashed the whole pet. Fixed with a `_closing` guard flag behind a
`TryClose()` helper that all four close-triggering paths (click-away, Escape,
leaf-item select, Deactivated) now go through instead of calling `Close()`
directly. If any *other* window in this codebase has multiple independent
paths that can call `Close()`, check it for the same race.

**Note for later:** the pet's default spawn corner (bottom-right, 24px margin)
means a submenu item positioned straight down from center (100px radius) can
land inside the Windows taskbar strip, which steals the click before the
topmost pet window sees it. Not fixed - most real usage won't hit this exact
geometry (items aren't always straight-down, and the user can drag the pet
away from the very edge), but worth knowing if a "click did nothing" report
comes in from someone whose pet sits right in the corner.

## 4. Prompt menu item (depends on #3) — DONE 2026-08-16

Built exactly as scoped - no new channel, just a UI affordance over the
already-open socket. `PromptWindow.ShowFreeTextOverride()` (new method) adds
a "type your own answer" text box + Submit button below whatever buttons are
already showing (yesno/choice/text - idempotent, and a no-op focus if the
question was already kind "text"). Radial menu's Prompt item
(`MainWindow.ActivatePromptFreeText()`) calls it when `_activeBubble is
PromptWindow`, otherwise shows a "Nothing's asking right now! 👀" bubble.
Verified live end-to-end: asked a real yes/no question, used Prompt → typed a
custom answer instead of clicking Yes/No, confirmed working.

Top level is now **Follow, Toy, Prompt** (3 items).

**Idle-case detour (2026-08-17, built then explicitly disabled - do not
casually re-enable without reading this):** user separately wanted the idle
case ("nothing pending, message Claude anyway") to do more than show a bubble
- expected it to work "like when I prompt in chat." Two designs were built and
both were rejected after being tried live:
1. `QueueMessageWindow` composer writing `{message, queuedAt}` to
   `.claudy-inbox.json`, picked up by a `CLAUDE.md` instruction Claude would
   check at the start of a turn. Rejected: only gets picked up whenever Claude
   is *next* invoked some other way - "still have to open vscode to trigger
   that prompt."
2. `MainWindow.SpawnClaudeWithMessage()` - immediately spawns `claude -p
   "<message>"` in a new visible PowerShell window. Required adding
   `--session-cwd <process.cwd()>` to `index.js`'s pet-spawn args (alongside
   `--parent-pid`) so the pet knows which repo root to run in -
   `MainWindow._sessionCwd`. Hit and fixed a real bug along the way: the
   spawned `claude` inherited `CLAUDE_CODE_SESSION_ID`/`CLAUDE_CODE_SSE_PORT`/
   `CLAUDECODE`/etc. from this session's own MCP-child-process environment
   (Claude Code → Node → PetOverlay.exe → spawned PowerShell), and hung
   indefinitely trying to negotiate with a "parent" session that wasn't
   actually there - confirmed via a debug log that stalled right after
   resolving the `claude` command, before any output. Fixed by spawning with
   `UseShellExecute = false` (needed so `EnvironmentVariables` is mutable -
   it's read-only when `UseShellExecute = true`) and stripping every
   `CLAUDE*`/`ANTHROPIC*`-prefixed env var before start. Confirmed working
   after the fix (real "Hi!" response, no hang). **Rejected anyway** once the
   user saw it live: every use is a disconnected new session (not the
   conversation they were actually talking to) AND leaves an open terminal
   window behind with no cleanup - repeated use just accumulates windows.
   Considered auto-closing the terminal, falling back to the queue-file
   approach, or `/loop` self-polling (rejected - ongoing token cost, in
   tension with [[feedback_token_budget_cap]]) as fixes; none felt right yet,
   so the user said to just disable it for now rather than pick one.

**Current state**: `ActivatePromptFreeText()`'s idle branch just shows the
"Nothing's asking right now!" bubble again (the original #4 behavior). The
working (env-fixed) `QueueMessageWindow`/`SpawnClaudeWithMessage`/
`QueueMessageForClaude`/`QueueMessageToInboxFile` code is still in
`MainWindow.xaml.cs` and `QueueMessageWindow.xaml(.cs)`, just not called from
anywhere - `CLAUDE.md` was deleted since nothing writes `.claudy-inbox.json`
anymore. If this gets revisited, the hard part (the env-var hang) is already
solved; the open design question is purely which of the three tradeoffs above
(or something else) the user actually wants.

## 5. Toy lock-in: Ball only — DONE for the radial menu 2026-08-16 (tray menu still open)

Radial menu's Toy submenu only lists Ball now (done as part of #3, since there
was no point building the submenu with Yarn/Wand just to remove them next).
**Not yet done:** the tray icon's right-click → Play submenu (`Toys` array in
`MainWindow.xaml.cs`, `CreateTrayIcon()`) still lists Ball/Yarn/Wand and still
works via the old `StartPlay()` path - left alone since it wasn't in scope for
the radial-menu change specifically. Revisit whether that should also drop to
Ball-only for consistency, or stays as a legacy access point.

## 6. Sparkler wand rework (independent, largest, do last)

Current Wand behavior (teleport-chase with an emoji marker, see `StartPlay` in
`MainWindow.xaml.cs`) doesn't match what's wanted: Claudy should *hold* a
sparkler and run around energetically with it, with a particle trail coming
off the sparkler tip itself.

- **New `PetMode.Sparkling`, not a reuse of the toy-chase path.** The sparkler
  is *held*, not an independent target `ToyMarker` the pet walks toward - its
  screen position is derived from the pet's own position + an offset that
  depends on `_facing` (you have 4 directional idle sprites; the "hand"/tip
  offset differs per direction - south/east/west/north each need their own
  offset tuning). Movement itself should look more energetic/erratic than
  normal wander (faster `StepToward` steps, more frequent direction changes)
  to read as "running around excitedly," not calm toy-chasing.
- **Held-sparkler sprite:** likely a new PixelLab-generated pose (or an overlay
  sprite composited near the hand offset) via `/animate-character` per the
  session's prior finding - NOT `/create-character-state` (independently
  generated states drift frame-to-frame and won't look consistent; verify the
  output canvas size matches the existing 64x64 sprites before wiring in,
  center-cropping if not - this session hit that exact bug with the talk
  animation).
- **Particle effect:** a lightweight emitter - small fading dots/streaks
  spawned each tick at the derived sparkler-tip point, short random velocity,
  fade-and-remove after a few hundred ms. Render via a full-screen overlay
  window sized like `AimLine` (`WorkingArea`-sized, `IsHitTestVisible="False"`,
  fixed size) - **not** `SizeToContent`. This session burned real time
  discovering `SizeToContent` + `AllowsTransparency` windows don't reliably
  shrink-to-fit when shown before their position is set; don't rediscover that
  for a particle canvas, just use the `AimLine` shape from the start.
  Keep particle count modest (cap total alive particles) for perf given the
  40ms tick rate this whole app already runs on.

## 7. Avatar customization - reskin (7a) + accessory overlay (7b) (new, planned 2026-08-18)

User wants to be able to change Claudy's avatar via a "Clothing" item on the
radial menu, and wants **both** a full reskin system and an accessory-overlay
system eventually - **reskin first** (explicit reprioritization from the
original plan, which had scoped this down to accessory-only). These are two
genuinely different architectures, not one feature with two settings - do not
conflate them into a single data model.

### 7a. Reskin — DONE 2026-08-18

Built exactly as planned below. First skin: a "dam dam di di cat" (the chubby
loaf-shaped tabby meme cat) reskin, from a user-supplied reference image.

**Reference image pipeline, worth remembering for any future reskin/character
work from a user-supplied image:** the user was explicitly wary going in -
"last time it use the exact image of ref i gave with some rough cutting
background" - a past attempt apparently treated a reference too literally
and left background artifacts. This time: (1) `/remove-background` first
(`background_removal_task: "remove_complex_background"`, plus a `text` hint
describing the foreground subject) on the raw reference - PixelLab's own
dedicated endpoint for exactly this, rather than trusting a generation
endpoint to ignore background pixels on its own; (2) fed the *cleaned*
result as `concept_image` to `/create-character-pro` with
`method: "create_from_concept"` (not `create_with_style` or
`rotate_character` - "concept" is the mode that explicitly means
*reinterpret*, not *copy*) and `template_id: "cat"` (quadruped skeleton -
`create-character-with-4-directions`'s `template_id` field documents
`bear`/`cat`/`dog`/`horse`/`lion` as the quadruped options, same field
exists on `-pro`). Result: clean 4-direction (technically 8, only 4 used)
sprite set, no background bleed-through, proper legs/tail on the side/back
views from the cat skeleton, and it visibly resembles the reference.
**If asked to work from a reference image again, this remove-background →
create_from_concept pipeline is the one to reuse**, not
`/create-character-with-4-directions` (no concept-image input at all, its
`color_image` field is palette-only) or `/create-character-v3`'s
`reference_image` (treats the input as a literal south pose to rotate,
not a concept to reinterpret - fine for "I already have exact pixel art,
just rotate it," wrong for "reinterpret this reference in Claudy's style").

Assets at `Assets/claudy/skins/cat/{south,east,west,north}.png` (no
skin-specific mood/talk - falls back to the base skin's happy/scared/talk
frames per the fallback design below, until the cat-specific mood/talk
animation was added on 2026-08-18, see below). New `SkinDef.cs` (data model),
`MainWindow.LoadSkin()`/`LoadSprites()` (loading, tolerant per-skin same as
mood/talk always were), `ApplySprite()` (rendering, resolves through
`_currentSkin` with fallback to `_baseSkin`), `BuildSkinMenuItems()`/
`SelectSkin()` (radial menu wiring - new "Clothing" top-level item, generated
`clothing.png` icon same as the other UI icons, submenu lists every loaded
skin using each skin's own south sprite as its menu icon). Verified live:
skin switch renders correctly across at least south and east (the pet was
mid-turn when checked), nameplate-below positioning still correct with the
new skin, no crash.

**Cat mood/talk animation added (2026-08-18):** cat had only 4 directional
sprites, so `ApplySprite()`'s fallback made it use the *base slime's*
mood_happy/mood_scared/talk frames when cat was the active skin - visually
inconsistent (a blue blob's expression on a cat body). Generated cat-specific
versions using the character_id from the original `create-character-pro`
generation (persisted in this session's scratchpad, `980c70ab-...`):
`/create-character-state` (`edit_description` per mood,
`use_color_palette_from_reference: true` to stay on the cat's palette) for
`mood_happy.png`/`mood_scared.png` - came back pre-sized at the character's
64x64 canvas, no cropping needed. `/animate-character` (`mode: "v3"`,
`action_description: "talking, mouth opening and closing"`, `frame_count: 8`,
`directions: ["south"]`) for the talk cycle - same endpoint/params as the
base skin's talk animation. Response canvas was 68x68 (padding around the
64x64 character, same phenomenon as the base skin's talk frames originally
hit) - center-cropped 2px per edge back to 64x64. `keep_first_frame` defaults
true so the response includes 9 frames (a static reference frame 0 + 8
generated); dropped frame 0 and used frames 1-8 as `talk_0.png`..`talk_7.png`
to match the base skin's 8-frame convention exactly. No code changes needed -
`LoadSkin()` already tolerantly picks up `mood_*`/`talk_*` files per-skin.

**Verification note - mouse-input automation doesn't work reliably in this
environment**: tried scripting the actual radial-menu click path
(right-click to open, left-click Clothing, left-click cat) via both
`mouse_event` and `SendInput` from a background PowerShell process to
visually confirm live. Neither worked - clicks never reached the pet window.
Root-caused: `[System.Windows.Forms.Cursor]::Position` set to one value read
back as something else entirely, and even the native `GetCursorPos` reported
a third, different value - some remote/virtualized-display layer in this
sandboxed environment doesn't keep synthetic cursor coordinates consistent
with what `CopyFromScreen` actually captures, so clicks land at effectively
undefined screen locations. **If UI automation is needed again, don't trust
`Cursor.Position`/`mouse_event`/`SendInput` coordinate math in this
environment without first cross-checking `GetCursorPos` against where the
click actually landed** - it silently fails rather than erroring.
Worked around it for this verification with a temporary env-var-gated debug
hook in `MainWindow`'s `Loaded` handler (`CLAUDY_DEBUG_SKIN`/
`CLAUDY_DEBUG_MOOD`, forces `_currentSkin` and calls `SetExpression()`
directly, bypassing the menu entirely) - added, used to screenshot both
`mood_happy` and `mood_scared` rendering correctly on the cat, then fully
reverted before the final build. Talk-frame cycling wasn't separately live-
verified (would need a real `PromptWindow` instance, more setup than
seemed worthwhile) - covered instead by the already-correct static frame
images (visually inspected, correctly cropped) plus the fact that
`ApplySprite()`'s talk-frame fallback is the identical `??` pattern just
proven live for mood sprites, on code shared verbatim with the base skin's
already-working talk animation.

### 7b. Accessory overlay (do after 7a, not started)

Deliberately kept separate from 7a's data model - an accessory is a small
object *composited on top of* whichever skin is currently active, not a
replacement sprite set of its own. Building 7a first doesn't block this,
but building this first and then reusing its code for 7a would have been
the wrong direction (an overlay renderer doesn't generalize into a skin-
swapper, the reverse isn't true either - they're just different problems).

**Architecture - overlay layer, not new body sprites:**
- Add a second `Image` (`AccessoryImage`) to `MainWindow.xaml`'s `PetRoot`
  `Grid`, same size as `PetImage`, stacked on top (Grid children overlap by
  default - no extra layout work needed).
- `ApplySprite()` (`MainWindow.xaml.cs`) is already the *one* place that sets
  `PetImage.Source` - and already does this for exactly this project's earlier
  reason (movement code used to clobber expression sprites before everything
  was funneled through here, see the mood/expression system entry above).
  Extend it to also set `AccessoryImage.Source`/`Visibility` from the current
  worn accessory + `_facing` (or a front-facing variant when a mood/talk
  expression is showing - those already replace `PetImage.Source` outright, so
  the accessory only needs a `south` variant to cover every expression state,
  not a full 4-direction set for that case).
- Each direction needs its own manually-tuned pixel offset for where the
  accessory sits relative to the body (a hat sits differently on the
  south-facing vs. side-facing sprite). This is the *same* per-direction-offset
  problem item #6's held sparkler already anticipated - if #6 gets built
  first, reuse whatever offset-tuning approach it lands on rather than
  inventing a second one.

**Data model (new):**
```csharp
class AccessoryDef {
    string Name;
    Dictionary<string, BitmapImage> Sprites; // "south"/"east"/"west"/"north"
    Dictionary<string, Point> Offsets;        // per-direction pixel offset
}
```
`MainWindow._currentAccessory` (nullable - null = wearing nothing).

**Asset generation:** standalone overlay images via `create-image-pixflux`
(same as the toy/UI icons, e.g. `ball.png`) - **not** `/animate-character` or
`/create-character-state` (those are for generating variants of the *character
itself* with PixelLab preserving identity; an accessory is an independent
small object composited in code, not something that needs PixelLab's
character-continuity system at all). Needs one image per direction the
accessory is visible in, sized/positioned via the manual offsets above -
expect a few iterations to get alignment looking right per direction, same as
the sparkler hand-offset will.

**Radial menu:** new top-level item, tooltip "Clothing", icon
generated the same way as `follow.png`/`prompt.png`/`close.png`
(`create-image-pixflux`, 32x32, `no_background: true` - something like a
shirt or hanger). Opens a submenu: the one accessory, plus a "None" item to
unequip, plus Back (existing submenu machinery from item #3 handles this for
free - same pattern as the Toy submenu).

**Explicitly out of scope for the first pass:** persistence across pet
restarts (resets to "wearing nothing" on launch, same as every other pet
state today - mood, position, etc. don't persist either); more than 1
accessory (prove the mechanism first, then it's just "generate more +
add more submenu items" with the hard part already solved).

## 8. Food toy + click-to-place ball throw fix — DONE 2026-08-18

Two related requests: a new "Food" toy the pet walks to and eats, and a fix
to the existing ball's throw flow (it used to spawn next to the pet - now
you click anywhere first and it spawns there instead).

**New `PlacementOverlay.xaml`/`.xaml.cs`** - a full-screen, WorkingArea-sized
click-catcher (fixed-size like `AimLine`, not `SizeToContent` - see the
memory'd shrink-to-fit pitfall for that combo with `AllowsTransparency`), but
unlike `AimLine` it IS hit-test-visible (`Background="Transparent"` on the
root `Canvas`, same reasoning as `ToyMarker.RootBorder` - a null background
doesn't hit-test). Shows a semi-transparent ghost icon of whatever's being
placed, following the cursor. Left-click resolves `Placed(Point)` with the
click's screen position; Escape or right-click resolves `Cancelled` instead.
Either way it closes itself. Generic - both Ball and Food arm one of these
before doing anything else.

**Ball fix**: `StartBallCatch()` no longer creates the `ToyMarker` directly -
it now arms a `PlacementOverlay` and only creates the ball (`PlaceBall()`)
once the user clicks a spot. The drag-to-slingshot mechanic on the placed
ball (`ToyMarker.IsThrowable`, `OnBallThrown`, `TickBallPhysics`) is
completely unchanged - only *where* the ball first appears changed.

**Food (new)**: `ArmFoodPlacement()` (same placement step) → `PlaceFood()`
creates a non-throwable `ToyMarker` with a new `Assets/toys/food.png` sprite
(generated via `create-image-pixflux`, 32x32, `no_background: true` - a dog-
treat bone, matching `ball.png`'s size/style) and sets a new `PetMode.Eating`.
`TickEating()` walks the pet toward the food (`StepToward`, same as every
other walk-to-target flow) until within 4px, then: shows a "nom nom 🍪"
bubble for 3.5s, faces `"north"` (back to the viewer - **not** run through
`SetExpression`/mood sprites, since those are inherently front-facing
close-up art and a turned-back pose has no such asset), and calls
`Activate()` on the pet's own window. That last part matters: the food's
`ToyMarker` window was shown *after* the pet's, so left alone it would sit in
front of the pet in their shared `Topmost` z-band once they overlap at
arrival - re-activating the pet brings it back to the front so the food
visually disappears underneath it, like the pet's hunched over eating it.
After 3.5s the food marker closes and the pet `ReturningHome`s, same pattern
as the ball's catch-and-return.

New `EndAllToys()` helper - every toy-start path (`StartPlay`,
`StartBallCatch`, `ArmFoodPlacement`) now calls this first so switching
toys mid-interaction can't leave a stray marker, in-flight ball, active
eating session, or a still-open placement overlay behind.

Wired into both the radial menu's Toy submenu (Ball, Food, Back) and the
tray icon's Play submenu (Ball, Yarn, Wand, Food) - Food needed its own tray
entry rather than joining the `Toys` array/`StartPlay` loop, since `StartPlay`
is the unrelated teleport-chase mechanic Yarn/Wand still use.

**Verification note (see also the reskin session's write-up on this):**
mouse-click automation is unreliable in this environment, so the placement
click itself wasn't driven by a real simulated click. Instead, reused the
env-var-gated debug hook pattern (`CLAUDY_DEBUG_FOOD_AT`/`CLAUDY_DEBUG_BALL_AT`
`"x,y"` in `MainWindow`'s `Loaded` handler, calling `PlaceFood()`/`PlaceBall()`
directly) to verify live, then fully reverted before the final build. Confirmed:
the ball spawns at the given point (not next to the pet) with the drag bubble
showing; the food renders at its point, the pet correctly walks to it
(cross-checked against a tick-by-tick debug log during troubleshooting - see
below), and at arrival it faces north with the bubble showing and the food
sprite hidden behind it (z-order fix working).

**Debugging note worth keeping**: while chasing this down, several screenshot
checks came back showing neither the pet nor the food marker where expected,
which briefly looked like a real placement bug. It wasn't - it was screenshot
*timing*: chaining separate Bash/PowerShell tool calls (launch, then a
separate wait, then a separate screenshot) has enough round-trip overhead
that a short walk-to-food-and-eat cycle (a few seconds total) could fully
complete *before* the screenshot call even ran, so the marker was correctly
long-gone by the time it was checked. Confirmed via a temporary tick-by-tick
log inside `TickEating()` that the state machine was correct the whole time.
**Fix**: do launch + `Start-Sleep` + screenshot inside a *single* PowerShell
invocation (one process launched via `System.Diagnostics.Process.Start` with
explicit `EnvironmentVariables`, not a separate node/bash hop) so the sleep
duration actually maps to real elapsed time relative to the screenshot - if a
short-lived interaction "isn't appearing" in a screenshot again, suspect
tool-call round-trip latency before suspecting the app.

**Root cause of the placement bug (found on the third attempt - read this
before touching `PlacementOverlay`):** the first two "fixes" below were both
wrong diagnoses that got reported as confirmed on the strength of an
`ask_user` "yes" that the user hadn't actually tested behind. **Do not treat
an `ask_user` answer as verification of a UI fix** - ask for the observed
behavior in chat instead.

The actual bug: **`Topmost` alone does not guarantee a window receives the
mouse.** Other topmost windows exist (the pet, its bubbles, the nameplate,
and crucially whatever fullscreen app the user is really looking at), and
whichever one is above `PlacementOverlay` under the cursor gets the input
instead. Every reported symptom falls out of that one fact: the ghost icon
only tracked the cursor while the overlay happened to win the z-order
("I have to hover the toy sprite"), the placing click landed in some other
app entirely so the toy stayed wherever it was first drawn ("spawns in the
corner"), and it appeared to vanish whenever focus moved ("when mouse focus
somewhere I lost the toy I hover") - that last symptom is what finally
identified it. **Fix**: `RootCanvas.CaptureMouse()` on `Loaded`. Mouse
capture routes every move and click to this window regardless of z-order or
focus until released, which is exactly the "the next click anywhere belongs
to me" semantics this window needs. Also handles `LostMouseCapture` by
cancelling, so a foreign app force-grabbing input can't strand the user in an
invisible modal state where clicks silently do nothing.

**Ball is now one continuous gesture** (was: click to place, then click the
ball *again*, then drag). New `ToyMarker.BeginDrag()` starts the slingshot
pull without waiting for a fresh press on the marker, called right after
`PlaceBall()` shows it - since the placing click's button is still held,
press-drag-release now does place, aim, and throw in one motion.
`PlacementOverlay.Resolve()` releases its capture *before* invoking `Placed`
so the marker can take capture over for the drag. `BeginDrag()` deliberately
reads its start point via `Forms.Cursor.Position` (the same way the existing
`OnMouseDown` does) rather than accepting the overlay's WPF-space point, so
the pull vector stays in one coordinate space with the move/up handlers that
finish the throw - don't "simplify" that by passing the point in, it silently
breaks at non-100% DPI.

**`AimLine` had the same primary-screen-only bug** as the overlay and was
fixed alongside it - now spans the virtual desktop, since a ball placed on a
secondary monitor would otherwise have its whole trajectory preview clipped
away.

**Never ask the user to test pet *behavior* via an `ask_user` prompt** - it
silently invalidates the test. `Tick()` early-returns on
`_activeBubble is PromptWindow` (deliberate: the pet holds still while a real
question is pending), and that return sits *before* the `switch` running
`TickBallPhysics()`/`TickEating()`. So with a prompt open, a thrown ball
never moves and the pet never walks to food, while the parts that don't go
through the tick loop (the placement overlay, the drag, `AimLine`) all still
work - which looks exactly like "placement works but the features are
broken." This wasted a full round: the user tested while the verification
prompt was still open, correctly noticed the projectile drew but nothing
moved, and asked "is it related to how it's waiting for response?" - it was.
Ask for test results in chat, with no prompt pending. (Also worth knowing:
`TryShowCasualBubble` no-ops under a `PromptWindow` too, so bubbles won't
appear either.)

**Earlier changes made while chasing this - #1 and the multi-monitor change
were wrong diagnoses of the placement bug (kept as a record of what the
symptoms were NOT caused by; the code changes themselves are harmless and
were left in), #2 was a genuine, separately-verified fix:**

- **Wrong diagnosis A - "`Cursor.Position` is unreliable"**: that conclusion
  came from *automation* in this sandbox (synthetic clicks / a virtualized
  display), and does NOT describe the real app on a real desktop. Don't
  propagate it as a general claim about this codebase.
- **Wrong diagnosis B - "the overlay only covers the primary monitor"**:
  plausible, and the `SystemParameters.VirtualScreen*` change is correct to
  keep, but it was not the cause.

1. **Placement click landed at the wrong point (looked like "spawns top-left,
   and you have to hover before clicking works")**: `PlacementOverlay`'s
   click handler read the point via `Forms.Cursor.Position` - the exact API
   already caught behaving inconsistently in this environment (see the
   reskin session's note: setting it, reading it back, and native
   `GetCursorPos` gave three different values in one test). A stale read
   would explain both symptoms at once - a click before any mouse-move had
   refreshed it landing near some stale/default point (reads as "top left"),
   and needing a hover first to get a fresh value into it. **Fixed** by
   switching to the click event's own coordinate
   (`MouseButtonEventArgs.GetPosition(this)` + the window's `Left`/`Top`,
   which is how `OnMouseMove`'s ghost-icon tracking already worked, just not
   yet applied to the click handler) - this comes from the actual Win32
   input message WPF received for that window, sidestepping whatever makes a
   separate live `GetCursorPos`/`Cursor.Position` query unreliable here.
   Couldn't verify this specific fix via simulated clicks (same old
   limitation - synthetic input doesn't reliably reach these windows at
   all in this environment), so this one needs the user's own next click to
   confirm. **It did not fix it** - see the capture fix above for the real
   cause.
2. **Food still rendered on top of the pet**: the original `Activate()`
   approach (call it on the pet's own window once eating starts, hoping
   that's enough to bring it back to the front of the shared Topmost
   z-band) turned out not to be reliable - `Activate()` is a request, not a
   guarantee, and something shown afterward (the "nom nom" bubble) could
   still end up back on top. **Fixed** with an explicit, deterministic
   Win32 call instead: new `SetWindowPos`-based `PlaceWindowBehind(window,
   reference)` helper (`hWndInsertAfter` = the reference window's handle,
   `SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE`) called once in `PlaceFood()`
   right after showing the food marker, ordering it immediately behind the
   pet's own window for good - not re-asserted per-tick, not dependent on
   activation timing. Verified live via the debug-hook harness: placing
   food with enough separation from the pet's spawn point that arrival is
   unambiguous (placing it exactly on top of the spawn point turned out to
   be a bad test - `UpdateFacing`'s own `dist < 3` early-return combined
   with `ApplySeparation`'s per-tick jitter can leave `_reachedFood` right on
   the boundary for a few ticks, which looked like a facing bug on the first
   attempt but wasn't one) shows the pet correctly facing north with no bone
   sprite visible anywhere behind it.

## 9. Manual name-tag rename — DONE 2026-08-20

The badge under the pet was always the session folder's name (`index.js`
passes `--display-name path.basename(cwd)`); now it can be set by hand.
`RenameWindow.xaml(.cs)` is a pet-anchored box modelled on
`QueueMessageWindow` (same follow timer, Enter submits, Escape cancels),
reached from a new radial-menu item and a "Rename..." tray entry.
`_displayName` stopped being readonly and `ApplyDisplayName()` is the single
place that fans a new name out to the nameplate (`Nameplate.SetName()`, which
re-truncates at 20 chars, updates the full-name tooltip and re-centres for the
new width), the tray tooltip (`BuildTrayText()`), and - implicitly - the
registry, since siblings just re-read the next `PetRegistry.Publish()` 250ms
later. A pending `ask_user` still wins: `ShowPromptAsync` closes the rename
box, and `TryShowCasualBubble` skips while it's open so a mood bubble can't
cover what's being typed.

**Persistence** (superseded by `PetPrefs.cs` / `prefs.json`, see #15):
`PetNames.cs`, a `%APPDATA%\Claudy\names.json` map keyed by
session cwd - each project keeps its own pet name. Without it a rename would
be forgotten almost immediately, since every session spawns a fresh pet.
Submitting an empty box clears the override and restores the folder-derived
default (`_defaultName`), which is why `ApplyRename` takes the raw trimmed
string instead of rejecting blanks.

`nametag.png` is a placeholder icon generated locally (not PixelLab) - the
menu ball falls back to a "?" without *some* sprite there. Overwrite the file
to replace it; the csproj glob needs no change.

## 10. Walk cycle (cat skin) — DONE 2026-08-20

The pet only ever showed one static sprite per direction. Fine for the slime
(a legless blob reads as sliding), wrong for the cat, which now animates its
legs while moving.

`SkinDef.WalkFrames` is `Dictionary<string, List<BitmapImage>>` - a cycle
**per direction**, loaded from `walk_<dir>_<n>.png` with the same
stop-at-first-gap tolerance as `talk_`. `ApplySprite()` gained a tier between
mood and the static sprite.

Two decisions worth keeping:

1. **Gated on real movement, not `PetMode`** - the pet walks in several modes
   (following, fetching, approaching a sibling, going home) and stands still
   in others. `StepToward()` stamps `_lastStepAt` whenever it actually moves;
   the walk tier requires that to be within 120ms (~2 ticks, so the cycle
   doesn't strobe between steps). `ApplySeparation()`'s drift deliberately
   does *not* stamp it - it nudges without updating `_facing`, so a cycle
   there would play in the wrong direction.
2. **No `_baseSkin` fallback, unlike mood/talk** - a walk cycle is tied to the
   body it was drawn for, so the slime's gait on a four-legged cat would look
   worse than none. A skin with no walk frames keeps using its own static
   directional sprite. This is what makes a partial set (see north below) a
   safe state rather than a broken one.

### PixelLab notes (the generation half)

Connected as an MCP server at user scope: `claude mcp add --transport http
pixellab https://api.pixellab.ai/mcp --header "Authorization: Bearer <token>"`.
Note the **public REST API at `/v1` is a different, older surface** -
`/generate-image-pixflux`, `/rotate`, `/animate-with-text`, `/balance` - with
no character/animation-group concepts at all. Everything used here
(`animate_character`, `get_character`, `list_characters`, `delete_animation`)
is MCP-only. `GET /v1/balance` is still the quickest way to check a token.
`list_characters` recovers a character_id when the scratchpad holding it is
gone - the cat is `980c70ab-50b5-4027-a2fd-58bf650af56f`.

south/east/west came from one call: `template_animation_id: "walk-8-frames"`,
`directions: [...]`, 1 generation per direction, frames returned at exactly
the character's 64x64 with no padding. **Template mode is the quadruped
skeleton path** - the character was created with `template_id: "cat"`, so its
`available_animations` are real quadruped gaits (walk-4/6/8-frames,
running-*, sitting, ...). v3 and pro are free-form and do *not* use the
skeleton, which is exactly why their motion drifts off-gait.

**North took four attempts and is worth remembering:**

- template roll 1 → correct gait, palette drifted to ginger.
- template roll 2 (after `delete_animation(..., direction: "north")`, which
  deletes a single direction and leaves the rest of the group intact) →
  correct gait, palette drifted again, this time tan. Re-running *without*
  deleting first is a no-op: it answers "already complete" and returns the
  cached direction.
- v3 (`mode: "v3"`, `keep_first_frame: false`) → palette correct (it starts
  from the character's own rotation image) but the motion read as jumping.
  Also came back **80x80**, padded around the 64x64 character. Don't assume
  the padding is centred: aligning the alpha bounding boxes against the
  static sprite gave a crop origin of (8,6), not (8,8).
- pro (`mode: "pro"`, 20 generations, requires calling once without
  `confirm_cost` and confirming with the user) → correct palette *and* a
  walk, because pro references the already-completed sides. Returns 16 frames
  fixed by canvas size (`frame_count` ignored at ≤64px); took every other one
  for an 8-frame cycle matching the other directions.

A luminance-rank palette remap of the tan template frames was tried as a free
alternative and produced garbage (solid blue) - not pursued once pro landed.

**Drop shadows:** the template walk put an opaque grey ellipse under the
airborne frame (`walk_south_5`) and nowhere else, which reads as a flicker
against a shadowless set. Removed by connected-component flood fill from a
seed under the paws - **colour alone is not enough**, the shadow's dominant
grey (136,123,120) also appears on the cat's body; only connectivity
separates them. All 38 cat sprites were then swept on a light background to
confirm the set is shadow-free.

### Verification note - superseding the "synthetic input doesn't work" note above

Simulated mouse input **does** work in this environment now, given
`SetProcessDPIAware()` in the driving process and `mouse_event` down/up with
~60ms between. The full rename flow and the Clothing→cat skin switch were
both driven end to end, and the cat was captured mid-walk cycling frames.
Caveats that cost real time: the pet spawns bottom-right, so the ring's
bottom item lands on the taskbar and the click goes to the tray - drag the
pet to mid-screen first; and both drag and right-click intermittently no-op,
so check state between steps (window count: 2 = idle, 3 = ring open) and
retry rather than clicking blind. The pet windows have no `MainWindowHandle`
(`ShowInTaskbar=False`), so enumerate top-level windows by pid instead.

## 11. Pulse HUD radial item — DONE 2026-08-27

A "Pulse" ball on the root ring opens a small panel over the same numbers
claude-pulse puts in the Claude Code status line - session window, weekly
window, context, model/effort/cost/plan - for when the terminal isn't the
window you're looking at.

`PulseReader.cs` reads claude-pulse's own state files directly out of
`%LOCALAPPDATA%\claude-status\`: `stdin_ctx.json` (model, context, cost,
effort, `_rate_limits`) and `cache.json` (plan, and rate limits when the
stdin path didn't fire). It deliberately does **not** shell out to
`claude_status.py` - that script is fed its numbers on stdin by Claude Code,
which the pet can't reproduce, and it emits ANSI-escaped bars rather than
data.

Two things the file layout forces:

- **Staleness.** Those files only change when the status line repaints, and
  the pet is what you look at while the terminal is *not* in front of you -
  so a frozen payload is the normal case, not the edge case. There is no
  timestamp in the JSON; the panel uses the file's mtime, appends "Nm ago"
  and dims past two minutes. The reset countdowns are computed locally from
  `resets_at` on the panel's own 2s tick, so those stay live regardless.
- **Not per-session.** The files are global, last-writer-wins. Session and
  weekly are account-wide so they're always right; cost and context belong to
  whichever session repainted last. `sessions/<pid>.json` is per-session but
  only carries `session_pct`/`weekly_pct`/`model` - not the two fields that
  actually differ - so walking `--parent-pid` up to the claude process to
  find it isn't worth the P/Invoke.

`PulseHud` is `ShowActivated="False"` (a HUD that pulls focus off the
terminal every time it opens defeats the point), which means Escape can't be
relied on - it only lands if something else happened to hand the panel focus.
Dismissal is therefore an X in the header, click-anywhere on the panel (same
gesture, undiscoverable on its own), or picking Pulse again as a toggle. The X
does *not* dim with staleness - it's a control, not a reading.
Rows are built once and mutated per tick so a refresh can't reflow the panel
out from under the pointer. `pulse.png` is PixelLab (`create_image_pixflux`,
32x32, `no_background`) like the other menu icons.

A second trap the X verification turned up: the panel is `SizeToContent` with
a `DropShadowEffect`, so the window rect extends past the visible border by the
shadow's bleed. That margin is visible enough for `WindowFromPoint` to return
the panel's hwnd, but it is transparent to WPF - clicks there raise no mouse
events at all. A synthetic click computed as "right edge minus the padding"
lands in it and silently does nothing; measure the target off a screenshot
instead.

### Verification note - DPI, again

The note under #10 says simulated input works "given `SetProcessDPIAware()`
in the driving process". Treat that as load-bearing, not a footnote: without
it `GetWindowRect` hands back virtualized coordinates while `CopyFromScreen`
uses physical ones, so a click computed from a window rect lands somewhere
else entirely - in this case a right-click meant for the pet opened a context
menu in a browser window behind it. Verify the target under the cursor with
`WindowFromPoint` before pressing a synthetic button, or skip the mouse and
capture the window rect only.

## 12. Spontaneous wander rework — DONE 2026-08-27

Landed in the same commit as #11 but a separate, unrelated fix - don't
conflate the two when reading git log. "Wandering" had meant a 25-50s coin
flip that called `StartFollowCursor()` under a different name; if the cursor
happened to already be near the pet (or not moving), that produced zero
displacement, so a pet left alone for a while read as frozen rather than
idle. There was no actual stroll-on-its-own behavior.

New `PetMode.Wandering` + `StartWander()`: picks a point at a random angle
and 90-290px distance from the pet's current position, clamped to
`SystemParameters.WorkArea` so it can't wander off-screen. If clamping
collapses the target back near the start (within 20px total, e.g. rolled a
heading while already pinned in a screen corner), the roll is skipped rather
than walking a near-zero distance for the full interval. `Tick()`'s
`Wandering` case is one line - `StepToward(_wanderTarget, arrivalMode:
PetMode.Idle)` - the same arrival mechanism follow-cursor and every other
walk-to-target mode already uses.

`MaybeSpontaneousWander()` now rolls every 12-26s (was 25-50s) among three
outcomes: 25% visit the cursor (`StartFollowCursor`, 4-8s, unchanged
behavior), 60% `StartWander()`, 15% a deliberate no-op pause - kept
intentionally, since moving on every single check reads as restless rather
than alive.

Not verified live in this session (no screenshot/automation check for this
specific item); the change is small and mirrors the already-proven
`StepToward`/`arrivalMode` pattern used elsewhere, but if a future "pet looks
stuck" report comes in, check here first before assuming it's a new bug.

## 13. Lamp crewmate skin — DONE 2026-10-11

Third skin, `Assets/claudy/skins/lamp/` (menu tooltip "lamp"): an Among Us
crewmate (red, plain visor, backpack) wearing a Pixar Luxo-style dome lamp
shade as a hat; the side/back views show the lamp arm running from the shade
to the backpack. Assets only - no code changes, `LoadSprites()` picks the
folder up like `cat/`. Full set: 4 directions, `mood_happy`/`mood_scared`,
`talk_0..13`, `walk_<dir>_0..7` for all four directions.

PixelLab character `1fcea31d-5006-4ab3-a795-94a70a5e2141` (8 directions,
`mannequin`, `low top-down`). 43 generations total including rejected rolls
(balance 1996 → 1953).

- **Done over the v2 REST API, not the PixelLab MCP** - that MCP is only
  configured for the `office-escape` project. Same endpoints the earlier notes
  name, at `https://api.pixellab.ai/v2/...`; `/v2/openapi.json` has the full
  spec. Two gotchas: the backblaze CDN 403s Python's default urllib
  User-Agent, and Git Bash rewrites a leading-slash argument like
  `/create-character-v3` into a filesystem path.
- **Base**: `/create-character-v3` from scratch (2 generations a roll).
  `view: "side"` turned the crewmate into a humanoid astronaut with arms;
  `low top-down` plus "bean-shaped body with no arms" in the prompt is what
  read as a crewmate.
- **Walk**: east/west are a Pixar-lamp hop, `/animate-character`
  `mode: "v3"` (84x84 canvas, frame 0 is the unmoved reference even with
  `keep_first_frame: false`, crop origin (10,10), frames 1-8 kept). The hop
  was first used for south/north too, but from the front both legs lifting
  together reads as jumping (user feedback), so those two were redone as an
  alternating step:
  - v3 with an "only one foot off the ground at a time" prompt gets the gait
    about half the time, but redraws the shade as it goes, so the loop snaps.
  - **Fix: pass the static sprite as `end_frame`** (interpolation mode). The
    cycle has to land back on the standing pose, which holds the shade still
    and closes the loop. Canvas is 64x84 here, crop origin (0,10).
  - Seeds still vary: half the rolls hopped anyway. Picked by measuring the
    lowest opaque row in the left vs right half of each frame - an
    alternating gait has the two halves out of phase, a hop has them equal.
    Kept south seed 904, north seed 902.
  - `mode: "skeleton-v3"` with `walking-8-frames` (3 generations a
    direction) came back nearly static - the crewmate's legs are too short
    for the posed skeleton to move anything visible.
  - The `walking-8-frames` template rendered the character ~7% smaller than
    its static sprite, so it visibly shrank on every step.
- **Talk** drifts: the shade straightens over the 8 frames and never comes
  back, so the files are a ping-pong (0..7..1, 14 frames) - the drift reads
  as a nod instead of a snap at the loop point.
- **No face, ever** (user rule: crewmates don't emote with eyes or a mouth -
  only the impostor has a mouth, when eating). Moods are carried by the lamp
  and effects: happy = bright bulb + hearts + sparkles, scared = crooked
  shade, dim bulb, sweat drops, shake lines. `/edit-image-pixen` (1
  generation) kept adding a face whenever the prompt mentioned emotions *or*
  said "no eyes/no mouth"; an effects-only prompt ("add sparkles, make the
  bulb brighter, change nothing else") worked for happy. Scared still put
  marks on the visor, so the original south sprite's visor (flood-filled
  bluish component + 1px ring) was pasted back over it.

Verified live with a temporary env-gated hook (forced skin, both moods, a
west/north/east/south walk), screenshots captured, hook reverted and rebuilt.
The faceless mood PNGs and the alternating south/north walk frames replaced
the earlier versions *after* that check - same file names, same code path,
but those images were only inspected as sprites, not seen live.

## 14. Ducky and Bolt skins (pxl) — DONE 2026-11-02

Fourth and fifth skins, `skins/ducky/` (a rubber debugging duck) and
`skins/bolt/` (a two-wheeled robot with a screen face). Assets only, no code
changes. Each has the full set: 4 directions, `mood_happy`/`mood_scared`, a
talk loop (`talk_0..3` beak, `talk_0..5` equalizer mouth) and 6-frame walks
in all four directions (duck waddle; robot wheels turning, treads scrolling
front/back).

- **Drawn as code with pxl, not PixelLab**: the `pxl-pixel-art` skill (a
  junction in `.claude/skills/`, hidden in `.git/info/exclude`) renders
  `art/ducky.px.js` and `art/bolt.px.js` locally. No credits, nothing sent
  out. Edit the `.px.js` and rebuild instead of touching PNGs; the build and
  install steps are in each file's header. Flatter shading than the
  PixelLab skins, by nature of hand-written art.
- **Sprite contract the files follow**: 62x62 canvas + `outline` = 64x64,
  feet on row 60 like `lamp/`. Front/back are `mx` parts so faces stay
  symmetric, with gloss/hearts/sweat added after the mirror. pxl writes
  palette PNGs (not RGBA like the PixelLab ones); WPF renders them fine.
- **Verified live** with the same temporary env-gated hook as #13 (forced
  skin, both moods, all four walks), built with `-o` into a scratch folder so
  the running pet's file lock didn't matter, hook reverted and the binary
  checked clean. Talk frames were only inspected as sprites. Gotcha: test
  pets socialize with any running pet, and the reaction mood outranks a
  forced mood or walk, so a capture can show the wrong state - rerun it.

## 15. Per-folder name + skin persistence — DONE 2026-12-05

User report: every new session's pet came back with the folder name and the
base skin. The skin was never saved anywhere (`SelectSkin` only set
`_currentSkin`); the name was meant to be (#9), but on this machine
`%APPDATA%\Claudy\names.json` did not exist at all.

**The name code was not broken.** A harness that constructs the real
`MainWindow` in-process, opens the real `RenameWindow`, clicks Save via
`RaiseEvent`, then constructs a second `MainWindow` for the same cwd got the
new name back. The MCP node and the pet both run at medium integrity, not
restricted, not packaged, so it isn't an `%APPDATA%` write block either. Why
the file was missing is still unexplained (never saved on this machine, or
deleted later). That is the reason for the logging below.

`PetPrefs.cs` replaces `PetNames.cs`: `%APPDATA%\Claudy\prefs.json`,
`{ "<cwd>": { "name": ..., "skin": ... } }`, keyed by session cwd with the
same normalization (lower-case, trailing slash trimmed). That cwd is the root
folder Claude Code was started in, which `index.js` already passes as
`--session-cwd`, so `index.js` is unchanged and no Claude Code restart is
needed. Store kept out of the project folder on purpose, since a file there
would show up untracked in every repo.

- **Skin**: `SelectSkin` saves the skin name; `LoadSprites` applies the saved
  one once `_skins` is built, falling back to Base if that folder no longer
  exists. Picking Base clears the override, mirroring an empty rename.
  `_skins` is now case-insensitive.
- **New file, not a new schema in `names.json`**: the old reader's catch-all
  would have parsed an object-valued file as "empty" and the next write would
  have wiped everything. `names.json` is read only while `prefs.json` doesn't
  exist, and its names fold in on the first write.
- **Failures are logged, not swallowed**: `%APPDATA%\Claudy\prefs.log`. If
  "it doesn't persist" comes back, read that first. Writes go to a temp file
  plus `File.Move(overwrite)`, so a concurrent pet never reads a half-written
  file. A file that exists but can't be read right now aborts the write
  rather than clobbering other projects. A file that isn't valid JSON is moved
  to `prefs.json.bad-<stamp>` and saving carries on.
- **Verified** with that harness against a `-o` scratch build: legacy name
  loads; rename + skin survive a fresh pet (cwd given in different case with
  a trailing slash); clearing both removes the entry; a missing skin falls
  back to Base; a corrupt file is set aside, logged, and saving still works.
  Test keys were removed from the real store afterwards. Not yet checked
  through a real `ask_user`-spawned pet. The running pets hold
  `bin/Release`, so the user rebuilds after closing them.

## 16. Manual summon — DONE 2026-12-05

User ask: a command to bring the pet on screen on demand, still tied to the
session so that session's `ask_user` prompts go to it, and at most one pet
per session ("if same session already summon ... say I'm already here").

- **`summon` tool + `summon` prompt in `index.js`**. Claude Code lists the
  prompt as `/mcp__ask-user__summon`; it tells the model to call the tool.
  The tool runs inside the session's own MCP server, so it uses the same
  `PIPE_NAME` as `ask_user`. That makes "same session" automatic, with nothing
  to look up.
- **One per session**: `connectToPetOrLaunch()` connects before it ever
  launches, so a running pet is found, not duplicated, and the per-pipe mutex
  in `App` already turns away a second launch. It now returns
  `{ socket, launched }`. `requestViaPet()` takes a request *builder* so the
  summon can say `fresh: launched`: whether this call started the pet is only
  known after connecting. The first version sent a constant request, and a
  freshly launched pet answered "already here".
- **Pipe protocol**: `PromptRequest.Type` (`"summon"`, or absent for a
  prompt) and `Fresh`. `HandlePipeRequestAsync` routes by type. The reply is
  `status: summoned | already_here | fenced`, with `answer` set to the name.
  The summon request also carries a `question` and an 8s timeout. Only a
  pet built before this change reads those: it shows a short "rebuild" card
  instead of a blank five-minute prompt, and the tool says so.
- **Behaviour**: a pet launched by a summon gets `--summoned 1` and starts
  mid-screen (`GetScreenCenterPosition`, primary work area). Home
  (`_restPosition`) stays the corner slot. A pet that's already running gets
  `PetMode.Summoned`: it walks to the middle at 10 px/tick (2.5x normal,
  about 5s from the corner), then `CallOutToSummoner` faces front with the
  happy expression and calls out. That pushes the wander/social timers out
  6s: they have usually expired during the walk, and the first version
  strolled off on the very next tick. A fenced pet doesn't move (#17).
  Topmost is re-asserted on every summon.
- `CLAUDY_PET_EXE` env override for the exe path, so the real MCP server
  can be tested against a `-o` scratch build while running pets lock
  `bin/Release`.
- **Verified** end to end: an MCP client (`StdioClientTransport`) spawned
  `node index.js` with that override. Tools and prompt are listed. An
  `ask_user` pet in the corner walks to the centre on summon, and a repeat
  summon keeps one pet. A summon launch starts centred with `--summoned 1`.
  Pets self-close when the client closes. Screenshots checked both
  call-outs. Not yet run through a real Claude Code slash command, which
  needs a Claude Code restart for the new `index.js`.

## 17. Fence — DONE 2026-12-05

Radial item **Fence** (new `menu/fence.png`, drawn locally with PIL) and a
tray "Fence on/off". The item toggles: draw when there's none, remove when
there is one.

- `FenceDrawOverlay`: drag a rectangle; Esc or right-click cancels. Same
  pattern as `PlacementOverlay` (virtual-screen span, `CaptureMouse` on
  Loaded, cancel on lost capture).
- `FenceWindow`: rails + posts, Topmost, kept behind the pet with
  `PlaceWindowBehind`, and click-through via `WS_EX_TRANSPARENT`.
  `IsHitTestVisible` alone still lets the OS route clicks on painted pixels
  of a layered window to it.
- **Fit rules** (`OnFenceDrawn`): the window is 140 around a 128 sprite, and
  no skin's art reaches the outer ~10 (`FenceBodyInset`). So "fits" means
  120x120: the window may overhang the rails by 10, and the visible pet
  walks right up to them. Too small: scared "I can't even fit in that!" and
  no fence. Fits but under 2x its size either way: cramped, so it sulks.
  No skin has a sad sprite, so sad is turning its back (north, the eating
  pose), and half its mood bubbles become cramped lines. Otherwise "My own
  little yard!".
- **Confinement**: `StepToward` clamps every target into `GetMoveBounds()`,
  so arrival happens at the rails instead of never. `ApplySeparation` and
  `StartWander` clamp to the same bounds. `WalkBackIntoFence()` runs early
  in `Tick` and, when the pet is outside (fenced from afar or dragged out),
  walks it back in before anything else. It is skipped while `_dragging`
  (set around the modal `DragMove`). Socialising never starts while fenced,
  and one in progress is dropped. A ball that comes to rest, or food placed,
  out of reach gets a "can't reach it" and is dropped; food near the rails
  is eaten through them.
- Not persisted: the fence lives and dies with the pet.
- **Verified** with the in-process harness (#15) against the scratch build,
  24/24:
  - too small rejected; cramped sulks; roomy is happy
  - it walks into a fence drawn away from it, and back in after being moved out
  - zero frames outside the bounds over 8s of forced wander/follow
  - a fenced summon stays put; out-of-reach food is dropped, in-reach food is eaten
  - unfenced, summon reaches the centre and holds there for 3s

  Screenshots checked the fence art and the sulk. The drag itself was driven
  once with synthetic input (`SetProcessDPIAware`, `SetCursorPos` +
  `mouse_event`, after checking with `WindowFromPoint` that the overlay was
  under the cursor). The rectangle came back exactly as dragged and the overlay
  closed. Not yet drawn by hand inside the real pet.

## 18. Patpat + Codex — DONE 2026-12-18

Two user asks: replace the petting reaction with the petpet ("patpat") meme,
and make Claudy usable from ChatGPT/Codex.

**Patpat.** Same trigger as before (rub the cursor back and forth, 3
reversals), new reaction: a gloved hand pats the head, the pet squashes with
each pat, and it goes on for as long as the rubbing does. The old one was a
bounce and a heart on a 2s cooldown.

- `PatHand` (window) draws the hand, `MainWindow` owns the timing (`TickPat`,
  60ms a beat, 5 beats). `PatHand.Beats` is the whole animation: squash and
  hand height per beat. Art is our own drawing, `art/pathand.px.js`, built with
  pxl into `Assets/pat/` (which needed its own csproj glob).
- **The squash has its own transform** (`PatSquash` on `PetImage`).
  `BodyScale` is rewritten by `AnimateIdleBobAndSquish` every tick and scales
  around the middle, which would lift the feet.
- **The hand must be click-through at OS level**: it sits under the cursor
  that's doing the rubbing. `FenceWindow`'s `WS_EX_TRANSPARENT` code moved to
  `ClickThrough.cs` and both use it.
- **Keeping going is read off the real cursor, not mouse events.** The squash
  pulls the head out from under the cursor every beat, and WPF can raise moves
  for a cursor that isn't moving.
- Head and feet are measured from the sprite's pixels (`MeasureArt`), so a new
  skin needs no numbers. Median top edge over the middle third, so an antenna
  or a floating heart doesn't count as the head.
- The pet stands still while patted (so a ball in flight pauses too, as it does
  under a prompt). Casual bubbles move up to clear the hand; prompts stay put.
- A sibling's poke is a different gesture and is unchanged.
- **Verified** with the in-process harness (#15) and a real cursor, all checks
  passing: starts on a rub, never drops out in 4s of rubbing, hand drawn over
  the cursor but never the window under it, stops 0.8s after the cursor does
  while still on the pet, drag ends it, works with a question open. All 5
  skins x 5 beats checked by screenshot.

**Codex.** `index.js` already worked as it was; what it needed:

- `codex mcp add ask-user -- node <path>` plus `tool_timeout_sec = 3700`.
  **Codex CLI 0.177.4 cuts a tool call off at 300s** (measured: a 320s call
  fails by default and passes with the setting; OpenAI's docs say 60s). That's
  exactly `ask_user`'s own default wait.
- Cards said "Claude asks" whoever was asking. `index.js` now sends `asker`,
  from the MCP client's name (Codex calls itself `codex-mcp-client`); the pet
  and `prompt.ps1` show it. A pet built before this ignores the field.
- Tool annotations: without them Codex wants approval for every call (measured:
  a bare tool is refused in `codex exec`), which defeats a pet that asks on
  screen. `ask_user` is marked read-only, `summon` non-destructive.
- **Verified** with a real `codex exec`: `summon` and `ask_user` both worked,
  and the pet took the name of the folder Codex was started in. Codex kills the
  pet along with the session, so `Unpublish` never runs: `ReadOthers` now
  deletes `ClaudyPets` entries older than a minute, or they would pile up in a
  folder every pet reads 3x a second. The killed pet's tray icon also lingers
  until the mouse passes over it, which the pet can't do anything about.
- The VS Code extension's bundled Codex lists `ask-user` from the same config,
  but no question was asked through the extension itself. The ChatGPT desktop
  app isn't installed here; OpenAI's docs say it shares that config too. ChatGPT on the
  web can't work: it doesn't read that config, and a remote server would have
  to reach back into this desktop.
- Pulse still shows Claude Code's numbers on a Codex session's pet.

## 19. Crab skin + crab rave — DONE 2026-12-29

Sixth skin, `skins/crab/` (full set, plus `rave_0..7`), and a Rave menu item
that dances it with six small crabs to a beat.

- **Art**: `art/crab.px.js` (pxl) draws the skin and the small crabs
  (`Assets/rave/mini_<colour>_<0..7>.png`). Crabs walk sideways, so east/west
  still face the viewer; only the eyes and the lean say which way it's going.
  pxl wants Node 22.18+; on older 22.x, importing its `src/node/cli.ts` under
  `--experimental-strip-types` works.
- **Beat**: `art/ravebeat.js` synthesises `Assets/rave/beat.wav`. The real "Crab
  Rave" is copyrighted, so this is an original loop. Its loudness is baked in
  (`PEAK`), because `SoundPlayer` has no volume control.
- **Menu item is data-driven**: any skin with `rave_*.png` gets Rave.
- **Who does what**: `RaveParty` owns the small crabs, the music and the clock;
  `MainWindow` moves the pet and reads the same clock. `PetMode.Raving` covers
  the walk over and the dance. The crowd leaving outlives it by a second.
- **The beat is read once per tick**, before anything is posed. Reading the clock
  per crab put some of them a frame ahead whenever a frame change fell mid-loop.
- **One window for the whole crowd** (`RaveCrowd`), and it doesn't move. The first
  version had a window per crab, and moving six transparent windows every tick
  took a whole core and halved the pet's own frame rate.
- **Room**: the pet walks to where three crabs fit on each side. Fenced against
  a screen edge it can't, so those places move to the other side.
- **Arrival needs a tolerance**: on a scaled display `Left`/`Top` come back
  rounded to physical pixels, so an exact comparison may never be true.
- **What ends it**: the track running out, Stop rave, a click or drag, a question,
  Follow/Toy/summon/a new fence, or an outfit with no dance. Patting is ignored.
- **Verified** with an in-process harness (as in #15) at 150% scaling: every one
  of those endings except Toy and summon, a real question over the pipe,
  click-through, the crowd in step with the pet, and sound on the Windows
  output meter. The drag check called `CancelRave` directly, with no real mouse.
