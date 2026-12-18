// The patting hand: a white cartoon glove, five frames of one pat (the petpet
// meme's motion, drawn from scratch). Shown by PetOverlay/PatHand.xaml.cs.
//
// Every frame is 46x36. The palm side lands on row 28 (CONTACT): PatHand puts
// that row on the pet's head, and moves the whole window for the up/down, so
// the frames themselves only differ in how the hand bends.
//
// Build (pxl skill, .claude/skills/pxl-pixel-art) to a folder outside Assets/,
// then copy its sprites/hand_*.png into PetOverlay/Assets/pat/:
//   node .claude/skills/pxl-pixel-art/bin/pxl.js build art/pathand.px.js --out <dir>

pal({
  k: "#1c1b2e", // outline
  W: "#ffffff", w: "#e3e8f4", s: "#b4bdd6", // glove, light -> dark
  a: "#e8834f", A: "#b8552e", // cuff trim, Claudy's clay orange
})

const CONTACT = 27 // before the 1px outline shifts everything down by one

function capsule(c, [x0, y0], [x1, y1], r, col) {
  const n = Math.max(Math.abs(x1 - x0), Math.abs(y1 - y0), 1)
  for (let i = 0; i <= n; i++) {
    c.circ(Math.round(x0 + ((x1 - x0) * i) / n), Math.round(y0 + ((y1 - y0) * i) / n), r, col)
  }
}

// One bent finger: knuckle -> joint -> tip. Its own dark rim separates it from
// the finger behind it; the sprite's outline does the rest.
function finger(c, knuckle, joint, tip) {
  for (const [grow, col] of [[1, "k"], [0, "W"]]) {
    capsule(c, knuckle, joint, 2 + grow, col)
    capsule(c, joint, tip, 2 + grow, col)
  }
  c.px(tip[0], tip[1] + 2, "w")
  c.px(tip[0] + 1, tip[1] + 2, "w")
}

// bend: 0 = open, fingers lifted; 1 = wrapped flat over the head.
// wrist: how far the wrist rides above the knuckles.
function hand(c, { bend, wrist }) {
  const mix = (a, b) => Math.round(a + (b - a) * bend)
  const palmY = 17 + Math.round(bend * 2)

  // sleeve end, then the cuff, coming in from the upper right
  capsule(c, [30, palmY - 2], [39, palmY - 6 - wrist], 4, "w")
  capsule(c, [37, palmY - 5 - wrist], [40, palmY - 7 - wrist], 5, "a")
  c.line(35, palmY - 10 - wrist, 40, palmY - 1 - wrist, "A")

  // back of the hand
  c.ellipse(25, palmY, 10, 7, "W")
  c.ellipse(27, palmY + 4, 8, 3, "w")

  // far finger first, so nearer ones overlap it
  finger(c, [17, palmY - 3], [mix(9, 10), mix(10, 17)], [mix(3, 5), mix(11, 24)])
  finger(c, [19, palmY], [mix(12, 14), mix(16, 20)], [mix(6, 11), mix(19, CONTACT - 2)])
  finger(c, [23, palmY + 2], [mix(18, 20), mix(21, 22)], [mix(13, 18), mix(25, CONTACT - 2)])
  // thumb, tucked at the near side
  finger(c, [29, palmY + 3], [mix(27, 28), mix(23, 23)], [mix(24, 26), mix(26, CONTACT - 2)])

  // knuckles blend back into the hand
  c.ellipse(24, palmY - 1, 7, 4, "W")
}

const FRAMES = [
  { bend: 0.15, wrist: 0 },  // up
  { bend: 0.5, wrist: 1 },   // coming down
  { bend: 0.85, wrist: 3 },  // touching
  { bend: 1, wrist: 4 },     // pressed
  { bend: 0.6, wrist: 2 },   // lifting off
]

const box = { w: 44, h: 34, outline: "k" }
FRAMES.forEach((f, i) => sprite(`hand_${i}`, box, (c) => hand(c, f)))
anim("preview_hand", { ...box, frames: 5, fps: 16 }, (c) => hand(c, FRAMES[c.frame]))
