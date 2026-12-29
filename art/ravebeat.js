// The rave beat: an original 16-beat dance loop, synthesised here from scratch (no
// samples, and not the "Crab Rave" song, which is copyrighted). RaveParty.cs loops it.
//
// 125 BPM makes a beat exactly 480ms, which RaveParty and the dance art count on.
// Notes ringing past the end wrap round to the start, so the loop has no seam. The
// file itself is quiet, because SoundPlayer has no volume control.
//
// Build: node art/ravebeat.js PetOverlay/Assets/rave/beat.wav

import { writeFileSync } from "node:fs"

const RATE = 22050
const STEP = (RATE * 60) / 125 / 4 // samples in a sixteenth note
const STEPS = 64 // four bars
const PEAK = 0.2 // of full scale

const total = Math.round(STEP * STEPS)
const mix = new Float64Array(total)
const hz = (midi) => 440 * 2 ** ((midi - 69) / 12)

function play(step, seconds, voice) {
  const start = Math.round(step * STEP)
  const length = Math.round(seconds * RATE)
  for (let i = 0; i < length; i++) {
    const fadeOut = Math.min(1, (length - i) / 200)
    mix[(start + i) % total] += voice(i / RATE) * fadeOut
  }
}

let seed = 1
const noise = () => ((seed = (seed * 48271) % 2147483647) / 2147483647) * 2 - 1
const attack = (t, s) => Math.min(1, t / s)
const square = (f, t) => (Math.sin(2 * Math.PI * f * t) >= 0 ? 1 : -1)
const triangle = (f, t) => (2 / Math.PI) * Math.asin(Math.sin(2 * Math.PI * f * t))

const kick = (step) =>
  play(step, 0.22, (t) => 0.95 * Math.exp(-t * 14) * Math.sin(2 * Math.PI * (48 * t + 5.5 * (1 - Math.exp(-t * 28)))))

function clap(step) {
  let last = 0
  play(step, 0.16, (t) => {
    const n = noise()
    const bright = n - last // knocks the rumble out of the noise
    last = n
    return 0.22 * bright * Math.exp(-t * 26)
  })
}

function hat(step, loud) {
  let last = 0
  play(step, 0.05, (t) => {
    const n = noise()
    const bright = n - last
    last = n
    return loud * bright * Math.exp(-t * 90)
  })
}

const bass = (step, note) =>
  play(step, 0.2, (t) => 0.42 * attack(t, 0.004) * Math.exp(-t * 7) * triangle(hz(note), t))

const stab = (step, notes) => {
  for (const n of notes)
    play(step, 0.24, (t) => 0.055 * attack(t, 0.006) * Math.exp(-t * 11) * square(hz(n), t))
}

// a bright, woody pluck, somewhere near a steel drum
const pluck = (step, note) =>
  play(step, 0.5, (t) => {
    const f = hz(note)
    const w = 2 * Math.PI * f * t
    return attack(t, 0.003) * 0.3 *
      (Math.exp(-t * 7) * Math.sin(w) + 0.5 * Math.exp(-t * 12) * Math.sin(2 * w) + 0.22 * Math.exp(-t * 22) * Math.sin(3.98 * w))
  })

// One line a bar: bass root, chord, and the tune in sixteenths (0 = rest).
const BARS = [
  { root: 41, chord: [65, 69, 72], tune: [81, 0, 0, 77, 0, 0, 84, 0, 81, 0, 0, 77, 0, 79, 81, 0] },
  { root: 43, chord: [67, 71, 74], tune: [83, 0, 0, 79, 0, 0, 86, 0, 0, 83, 0, 79, 0, 81, 0, 0] },
  { root: 40, chord: [64, 67, 71], tune: [79, 0, 76, 0, 83, 0, 0, 79, 0, 0, 76, 0, 79, 0, 74, 0] },
  { root: 45, chord: [69, 72, 76], tune: [76, 0, 0, 72, 0, 76, 0, 0, 81, 0, 79, 0, 76, 0, 77, 79] },
]

BARS.forEach(({ root, chord, tune }, bar) => {
  const at = bar * 16
  for (let beat = 0; beat < 4; beat++) {
    const s = at + beat * 4
    kick(s)
    if (beat % 2) clap(s)
    hat(s + 2, 0.12)
    hat(s + 3, 0.05)
    bass(s + 2, root)
    bass(s + 3, beat === 3 ? root + 7 : root)
    stab(s + 2, chord)
  }
  tune.forEach((note, i) => note && pluck(at + i, note))
})

const loudest = mix.reduce((a, v) => Math.max(a, Math.abs(v)), 0)
const wav = Buffer.alloc(44 + total * 2)
wav.write("RIFF", 0)
wav.writeUInt32LE(36 + total * 2, 4)
wav.write("WAVEfmt ", 8)
wav.writeUInt32LE(16, 16)
wav.writeUInt16LE(1, 20) // PCM
wav.writeUInt16LE(1, 22) // mono
wav.writeUInt32LE(RATE, 24)
wav.writeUInt32LE(RATE * 2, 28)
wav.writeUInt16LE(2, 32)
wav.writeUInt16LE(16, 34)
wav.write("data", 36)
wav.writeUInt32LE(total * 2, 40)
for (let i = 0; i < total; i++) wav.writeInt16LE(Math.round((mix[i] / loudest) * PEAK * 32767), 44 + i * 2)

const out = process.argv[2]
if (!out) throw new Error("usage: node art/ravebeat.js <out.wav>")
writeFileSync(out, wav)
console.log(`${out}: ${(total / RATE).toFixed(3)}s, ${(wav.length / 1024).toFixed(0)} KB`)
