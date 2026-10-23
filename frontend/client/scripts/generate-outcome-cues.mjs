// Synthesises the two Outcome cue clips into public/sounds, so they carry no licence: a rising chime for a
// correct placement, a falling buzz for an incorrect one. Run from frontend/client:
//   node scripts/generate-outcome-cues.mjs
import { mkdirSync, writeFileSync } from 'node:fs';

const RATE = 22050;

/**
 * One note: `partials` are [harmonic, gain] pairs over `hz`, shaped by a 5 ms attack and an exponential decay.
 */
function note(hz, seconds, partials, decay) {
  const samples = new Float32Array(Math.round(RATE * seconds));
  for (let i = 0; i < samples.length; i++) {
    const t = i / RATE;
    const envelope = Math.min(1, t / 0.005) * Math.exp(-t * decay);
    let value = 0;
    for (const [harmonic, gain] of partials)
      value += gain * Math.sin(2 * Math.PI * hz * harmonic * t);
    samples[i] = value * envelope;
  }
  return samples;
}

/** Lays `notes` out one after another, each starting `stepSeconds` after the last, overlapping their tails. */
function sequence(notes, stepSeconds) {
  const step = Math.round(RATE * stepSeconds);
  const out = new Float32Array(step * (notes.length - 1) + Math.max(...notes.map((n) => n.length)));
  notes.forEach((n, k) => n.forEach((v, i) => (out[k * step + i] += v)));
  return out;
}

/** 16-bit mono PCM WAV, peak-normalised to `peak` of full scale. */
function wav(samples, peak = 0.7) {
  const max = samples.reduce((m, v) => Math.max(m, Math.abs(v)), 0) || 1;
  const data = Buffer.alloc(samples.length * 2);
  samples.forEach((v, i) => data.writeInt16LE(Math.round((v / max) * peak * 32767), i * 2));
  const header = Buffer.alloc(44);
  header.write('RIFF', 0);
  header.writeUInt32LE(36 + data.length, 4);
  header.write('WAVE', 8);
  header.write('fmt ', 12);
  header.writeUInt32LE(16, 16);
  header.writeUInt16LE(1, 20); // PCM
  header.writeUInt16LE(1, 22); // mono
  header.writeUInt32LE(RATE, 24);
  header.writeUInt32LE(RATE * 2, 28);
  header.writeUInt16LE(2, 32);
  header.writeUInt16LE(16, 34);
  header.write('data', 36);
  header.writeUInt32LE(data.length, 40);
  return Buffer.concat([header, data]);
}

const bell = [
  [1, 1],
  [2, 0.35],
  [3, 0.12],
];
const buzz = [
  [1, 1],
  [3, 0.33],
  [5, 0.2],
  [7, 0.14],
];

// E5 then B5: a bright rising fifth.
const correct = sequence([note(659.25, 0.4, bell, 7), note(987.77, 0.45, bell, 6)], 0.11);
// A3 then F3: a low falling sixth, buzzier.
const incorrect = sequence([note(220, 0.3, buzz, 8), note(174.61, 0.4, buzz, 7)], 0.17);

mkdirSync('public/sounds', { recursive: true });
writeFileSync('public/sounds/outcome-correct.wav', wav(correct));
writeFileSync('public/sounds/outcome-incorrect.wav', wav(incorrect, 0.6));
