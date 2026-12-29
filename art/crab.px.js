// Crab: a skin for Claudy (Assets/claudy/skins/crab/) and the small crabs that
// join its rave (Assets/rave/).
//
// The skin is drawn on 62x62 and outlined, so it exports at 64x64 like the other
// skins. Crabs walk sideways, so east/west still face the viewer and scuttle: only
// the eyes and the lean say which way it's going. Sprite names are the file names
// the app loads. Anims whose names start with "preview_" only exist for the GIFs.
//
// rave_0..7 is the dance: 8 frames over two beats, one step right and one step
// left, so frame 0 and frame 4 land on the beat. mini_<colour>_0..7 is the same
// dance at 32x32. RaveParty.cs plays both off one clock.
//
// Build (pxl skill, .claude/skills/pxl-pixel-art) to a folder outside Assets/, then
// copy sprites/mini_*.png into PetOverlay/Assets/rave/ and the other sprites/*.png
// into PetOverlay/Assets/claudy/skins/crab/:
//   node .claude/skills/pxl-pixel-art/bin/pxl.js build art/crab.px.js --out <dir>

pal({
  k: "#2b1020", // outline
  D: "#8f2430", R: "#c23a34", r: "#ea5a3c", l: "#ff8a5a", L: "#ffc39a", // shell, dark -> light
  w: "#ffffff", W: "#d5dcea", e: "#1b1420", // eyes
  p: "#ff9fa0", h: "#f4888a", H: "#d8506a", // blush, hearts
  m: "#5a1220", t: "#ff7f92", // open mouth, tongue
  b: "#8fd3ff", // sweat
})
ramps("kDRrlL")

const S = 62
const box = { w: S, h: S, outline: "k" }
const CX = 31 // everything is symmetric about this column
const TAU = Math.PI * 2

// ---- parts ---------------------------------------------------------------------

sprite("_heart", `
  .HH.HH.
  HhwHhhH
  HhhhhhH
  .HhhhH.
  ..HhH..
  ...H...`)

sprite("_drop", `
  .b.
  .b.
  bwb
  bbb
  .b.`)

// The viewer's left claw, pointing up; the right one is the same thing flipped.
// Open and shut have the same size and base, so swapping them reads as a snip.
sprite("_claw_open", `
  ...rr.....r..
  ..rrr....rrr.
  .rlrr....rrr.
  .rlrr....rrrr
  rrlrr...rrrrr
  rrlrrr..rrrrr
  rrlrrrrrrrrrR
  rrrlrrrrrrrrR
  .rrrrrrrrrrRR
  .rrrrrrrrrRR.
  ..rrrrrrRRR..
  ....RRRRR....`)
sprite("_claw_shut", `
  .............
  ....rrrkrr...
  ..rrrrrkrrr..
  .rrlrrrkrrrr.
  .rlrrrrkrrrr.
  rrlrrrkrrrrrR
  rrlrrrkrrrrrR
  rrrlrrrrrrrrR
  .rrrrrrrrrrRR
  .rrrrrrrrrRR.
  ..rrrrrrRRR..
  ....RRRRR....`)

// ---- the crab --------------------------------------------------------------------

const EYES = {
  // look: which way the pupils point, -1 / 0 / 1
  normal(c, x, y, look) {
    c.circ(x, y, 4, "w")
    c.hline(x - 2, y + 4, 5, "W")
    c.rect(x - 1 + look * 2, y - 2, 3, 5, "e")
    c.px(x - 1 + look * 2, y - 2, "w")
  },
  happy(c, x, y) { // ^ on a closed lid
    c.circ(x, y, 4, "r")
    c.light([x - 1, y - 2, 1], 1)
    c.line(x - 3, y + 1, x, y - 2, "e")
    c.line(x, y - 2, x + 3, y + 1, "e")
    c.line(x - 2, y + 1, x, y - 1, "e")
    c.line(x, y - 1, x + 2, y + 1, "e")
  },
  scared(c, x, y) {
    c.circ(x, y, 4, "w")
    c.hline(x - 2, y + 4, 5, "W")
    c.rect(x, y, 2, 2, "e")
  },
  back(c, x, y) {
    c.circ(x, y, 4, "r")
    c.light([x - 1, y - 2, 1], 1)
  },
}

const MOUTHS = {
  closed(c, x, y) {
    c.px(x - 3, y, "k")
    c.px(x + 3, y, "k")
    c.hline(x - 2, y + 1, 5, "k")
  },
  ajar(c, x, y) {
    c.rect(x - 2, y, 5, 3, "m")
    c.hline(x - 1, y + 2, 3, "t")
  },
  open(c, x, y) {
    c.rect(x - 4, y - 1, 9, 3, "m")
    c.rect(x - 3, y + 2, 7, 2, "m")
    c.hline(x - 2, y + 4, 5, "m")
    c.rect(x - 2, y + 2, 5, 2, "t")
  },
  wobble(c, x, y) {
    for (const [dx, dy] of [[-4, 1], [-3, 0], [-2, 0], [-1, 1], [0, 2], [1, 1], [2, 0], [3, 0], [4, 1]])
      c.px(x + dx, y + dy, "k")
  },
  none() {},
}

// Three legs a side, planted on the floor whatever the body does above them.
// step(i, side) lifts a foot off the floor and slides it sideways.
function legs(c, bx, by, step) {
  for (const side of [-1, 1]) {
    for (let i = 2; i >= 0; i--) { // outermost first, so the inner legs overlap it
      const { lift = 0, slide = 0 } = step(i, side)
      const hip = [bx + side * (7 + i * 3), by + 7 - i]
      const knee = [CX + Math.round((bx - CX) / 2) + side * (11 + i * 5) + slide, by + 7 - i - (lift ? 1 : 0)]
      const foot = [CX + side * (10 + i * 5) + slide, 57 - i - lift]
      const col = i === 1 ? "R" : "r"
      c.line(hip[0], hip[1], knee[0], knee[1], col, 3)
      c.line(knee[0], knee[1], foot[0], foot[1], col, 2)
    }
  }
}

const still = () => ({})

const REST = { x: 22, y: -8 } // claw centre, out from the body's middle

function crab(c, {
  x = 0, y = 0, eyes = "normal", mouth = "closed", look = 0, step = still,
  left = REST, right = REST, snip = [false, false], back = false,
} = {}) {
  const bx = CX + x
  const by = 43 + y
  legs(c, bx, by, step)

  // arms, then claws on the end of them
  for (const [side, at, shut] of [[-1, left, snip[0]], [1, right, snip[1]]]) {
    const cx = bx + side * at.x
    const cy = by + at.y
    const elbow = [bx + side * 21, by - 1 + Math.round(at.y / 3)] // bows out as the claw goes up
    c.line(bx + side * 13, by - 2, elbow[0], elbow[1], "R", 4)
    c.line(elbow[0], elbow[1], cx, cy + 5, "R", 3)
    c.stamp(shut ? "_claw_shut" : "_claw_open", cx - 6, cy - 6, side > 0 ? { flip: "x" } : {})
  }

  // eye stalks
  for (const side of [-1, 1]) {
    c.line(bx + side * 6, by - 8, bx + side * 7, by - 15, "R", 3)
  }

  // body: a wide dome with a pale belly line
  c.ellipse(bx, by, 17, 10, "r")
  c.clip((px, py) => py > by + 3, () => c.ellipse(bx, by, 17, 10, "R"))
  c.clip((px, py) => py > by + 3, () => c.ellipse(bx, by - 2, 16, 9, "r"))
  c.light([bx - 7, by - 5, 4], 1)
  c.light([bx - 8, by - 6, 1], 1)

  for (const side of [-1, 1]) EYES[back ? "back" : eyes](c, bx + side * 7, by - 19, look)

  if (back) {
    // spots on the shell
    for (const [x, y, r] of [[0, -5, 1], [9, -3, 1], [-5, 0, 1], [4, 1, 1]]) c.circ(bx + x, by + y, r, "R")
    return
  }
  MOUTHS[mouth](c, bx + look, by - 1)
  for (const side of [-1, 1]) c.hline(bx + side * 10 - 1 + look, by - 1, 3, "p")
}

// ---- standing, talking, moods ------------------------------------------------------

sprite("south", { ...box }, (c) => crab(c))
sprite("north", { ...box }, (c) => crab(c, { back: true }))
sprite("east", { ...box }, (c) => crab(c, { x: 1, look: 1, right: { x: 22, y: -11 } }))
sprite("west", { base: "east", flip: "x" })

// talk: at the app's 180ms talk tick, one claw keeping time
const TALK = ["closed", "ajar", "open", "ajar"]
const talking = (i) => ({ mouth: TALK[i], right: { x: 22, y: i === 2 ? -11 : -9 }, snip: [false, i === 0] })
TALK.forEach((_, i) => sprite("talk_" + i, { ...box }, (c) => crab(c, talking(i))))
anim("preview_talk", { ...box, frames: TALK.length, fps: 1000 / 180 }, (c) => crab(c, talking(c.frame)))

sprite("mood_happy", { ...box },
  (c) => crab(c, { eyes: "happy", mouth: "open", left: { x: 21, y: -15 }, right: { x: 21, y: -15 } }),
  stamp("_heart", 28, 5), stamp("_heart", 1, 3), stamp("_heart", 54, 7))

sprite("mood_scared", { ...box },
  (c) => crab(c, { eyes: "scared", mouth: "wobble", left: { x: 20, y: -4 }, right: { x: 20, y: -4 }, snip: [true, true] }),
  (c) => {
    for (const [x, y] of [[4, 24], [3, 28]]) {
      c.hline(x, y, 3, "w")
      c.hline(61 - x - 2, y, 3, "w")
    }
  },
  stamp("_drop", 46, 14))

// ---- walk cycles (the app flips walk frames every 90ms) --------------------------------

const WALK = 6

// Alternate legs lift and reach the way it's going (dir -1 / 0 / 1).
const gait = (i, dir) => (leg, side) => {
  const s = Math.sin((i / WALK) * TAU + leg * Math.PI + (side > 0 ? Math.PI : 0))
  const reach = Math.cos((i / WALK) * TAU + leg * Math.PI + (side > 0 ? Math.PI : 0))
  return { lift: s > 0.3 ? 3 : 0, slide: Math.round(-reach * 2 * dir) }
}
const bounce = (i) => (i % 3 === 1 ? -1 : 0)

const scuttle = (i) => ({
  x: 1, y: bounce(i), look: 1, step: gait(i, 1),
  left: { x: 22, y: -8 + (i < 3 ? 1 : 0) }, right: { x: 22, y: -11 - (i < 3 ? 1 : 0) },
})
const march = (i, back) => ({
  y: bounce(i), back, step: gait(i, 0),
  left: { x: 22, y: -8 + (i < 3 ? 1 : -1) }, right: { x: 22, y: -8 + (i < 3 ? -1 : 1) },
})

for (let i = 0; i < WALK; i++) {
  sprite("walk_east_" + i, { ...box }, (c) => crab(c, scuttle(i)))
  sprite("walk_west_" + i, { base: "walk_east_" + i, flip: "x" })
  sprite("walk_south_" + i, { ...box }, (c) => crab(c, march(i, false)))
  sprite("walk_north_" + i, { ...box }, (c) => crab(c, march(i, true)))
}
anim("preview_walk_east", { ...box, frames: WALK, fps: 1000 / 90 }, (c) => crab(c, scuttle(c.frame)))
anim("preview_walk_south", { ...box, frames: WALK, fps: 1000 / 90 }, (c) => crab(c, march(c.frame, false)))

// ---- the rave ----------------------------------------------------------------------

const RAVE = 8
const PUMP = [-4, -2, 2, 0] // claw height through one beat: punched up on it, dropped off it
const DIP = [2, 1, -2, -1] // body: down on the beat, up between

function dance(f) {
  const q = f % 4
  const x = Math.round(4 * Math.cos((f / RAVE) * TAU)) // right on beat 1, left on beat 2
  const lead = f < 2 || f > 6 ? 1 : f > 2 && f < 6 ? -1 : 0 // the claw on that side goes higher
  return { q, x, lead }
}

function raving(f) {
  const { q, x, lead } = dance(f)
  const claw = (side) => ({ x: 20, y: -26 + PUMP[q] - (lead === side ? 3 : 0) })
  return {
    x, y: DIP[q], eyes: "happy", mouth: q < 2 ? "open" : "ajar",
    left: claw(-1), right: claw(1), snip: [q >= 2, q >= 2],
    // the feet on the side it's leaving come off the floor between beats
    step: (leg, side) => ({ lift: (q === 2 || q === 1) && side === (f < 4 ? 1 : -1) && leg !== 1 ? 3 : 0 }),
  }
}

for (let f = 0; f < RAVE; f++) sprite("rave_" + f, { ...box }, (c) => crab(c, raving(f)))
anim("preview_rave", { ...box, frames: RAVE, fps: 1000 / 120 }, (c) => crab(c, raving(c.frame)))

// ---- small crabs -------------------------------------------------------------------

sprite("_mini_open", `
  .rr..r.
  rlr..rr
  rlr.rrr
  rlrrrrR
  rrrrrrR
  .rrrRR.`)
sprite("_mini_shut", `
  .......
  .rrkrr.
  rlrkrrr
  rlrrrrR
  rrrrrrR
  .rrrRR.`)

function mini(c, f) {
  const { q, x, lead } = dance(f)
  const bx = 15 + Math.round(x / 4)
  const by = 21 + (q === 0 ? 1 : q === 2 ? -1 : 0)
  for (const side of [-1, 1]) {
    for (let i = 0; i < 3; i++) {
      const lift = q === 2 && side === (f < 4 ? 1 : -1) && i !== 1 ? 2 : 0
      const col = i === 1 ? "R" : "r"
      const knee = [bx + side * (6 + i * 2), by + 3 - i]
      c.line(bx + side * (4 + i), by + 3 - i, knee[0], knee[1], col)
      c.line(knee[0], knee[1], 15 + side * (5 + i * 3), 28 - (i === 2 ? 1 : 0) - lift, col)
    }
    // arm and claw
    const cy = by - 11 + [-2, -1, 1, 0][q] - (lead === side ? 2 : 0)
    c.line(bx + side * 7, by - 1, bx + side * 10, cy + 3, "R", 2)
    c.stamp(q >= 2 ? "_mini_shut" : "_mini_open", bx + side * 10 - 3, cy - 3, side > 0 ? { flip: "x" } : {})
    // eye stalk
    c.vline(bx + side * 3, by - 7, 4, "R")
  }
  c.ellipse(bx, by, 8, 5, "r")
  c.clip((px, py) => py > by + 2, () => c.ellipse(bx, by, 8, 5, "R"))
  c.light([bx - 4, by - 2, 1], 1)
  for (const side of [-1, 1]) {
    c.circ(bx + side * 3, by - 8, 2, "w")
    c.rect(bx + side * 3, by - 9, 1, 3, "e")
  }
  c.hline(bx - 1, by, 3, "m")
  c.px(bx, by + 1, "m")
  c.px(bx - 5, by, "p")
  c.px(bx + 5, by, "p")
}

const COLOURS = {
  red: {},
  orange: { D: "#8a4310", R: "#c9681c", r: "#f7962f", l: "#ffc163" },
  yellow: { D: "#8a6410", R: "#cf9a1c", r: "#f8d043", l: "#fff09a" },
  green: { D: "#1f6136", R: "#2f9450", r: "#57c968", l: "#a5ec97" },
  blue: { D: "#1d4a8c", R: "#2f74c9", r: "#4fa8f2", l: "#a2dcff" },
  purple: { D: "#55308c", R: "#7f4bc4", r: "#ad78ec", l: "#dab6ff" },
}

const small = { w: 30, h: 30, outline: "k" }
for (let f = 0; f < RAVE; f++) {
  for (const [name, swap] of Object.entries(COLOURS)) {
    sprite(`mini_${name}_${f}`, { ...small, swap }, (c) => mini(c, f))
  }
}
anim("preview_mini", { ...small, frames: RAVE, fps: 1000 / 120 }, (c) => mini(c, c.frame))
