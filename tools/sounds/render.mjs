// Renders every approved sound to Resources/Sounds/<id>/<kind>-<n>.caf (lossless ALAC) with the same signal chain
// the mockups used (compressor -14 dB / 3:1, master 0.8, reverb send 0.25). Each variant uses its own
// seed, so playback can pick one at random and keep the natural per-play variation.
//   cd tools/sounds && npm ci && node render.mjs
// The Windows app plays WAV: `node render.mjs --wav <dir>` writes <dir>/<id>/<kind>-<n>.wav from the same seeds
// instead (no afconvert, Resources/Sounds untouched). The Windows build runs it; the WAVs are not committed.
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { OfflineAudioContext } from 'node-web-audio-api';
import { KEYBOARD_IDS, SOUND_IDS, renderPhrase } from './synth.mjs';
import { writeWav } from './wav.mjs';

const SAMPLE_RATE = 48000;
const SECONDS = 3;
const VARIANTS = 4;
const T0 = 0.02;
const wavFlag = process.argv.indexOf('--wav');
const WAV_OUT = wavFlag >= 0 ? process.argv[wavFlag + 1] : null;
if (wavFlag >= 0 && !WAV_OUT) throw new Error('--wav needs an output folder');
const OUT = WAV_OUT ?? join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'Resources', 'Sounds');

function mulberry32(seed) {
  let a = seed;
  return () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function hash(text) {
  let h = 2166136261;
  for (const ch of text) { h ^= ch.codePointAt(0); h = Math.imul(h, 16777619); }
  return h >>> 0;
}

async function render(id, kind, variant) {
  const rand = mulberry32(hash(`${id}/${kind}/${variant}`));
  const ctx = new OfflineAudioContext(2, SAMPLE_RATE * SECONDS, SAMPLE_RATE);
  const comp = ctx.createDynamicsCompressor(); comp.threshold.value = -14; comp.ratio.value = 3;
  const master = ctx.createGain(); master.gain.value = 0.8;
  master.connect(comp); comp.connect(ctx.destination);
  // Impulse response exactly as each mockup built it: sound.html 0.9 s ^3.2, sound-v2.html 1.1 s ^3.
  const keyboard = KEYBOARD_IDS.has(id);
  const len = Math.floor(SAMPLE_RATE * (keyboard ? 0.9 : 1.1)), power = keyboard ? 3.2 : 3;
  const ir = ctx.createBuffer(2, len, SAMPLE_RATE);
  for (let ch = 0; ch < 2; ch++) { const d = ir.getChannelData(ch); for (let i = 0; i < len; i++) d[i] = (rand() * 2 - 1) * Math.pow(1 - i / len, power); }
  const conv = ctx.createConvolver(); conv.buffer = ir;
  const revSend = ctx.createGain(); revSend.gain.value = 0.25;
  revSend.connect(conv); conv.connect(master);
  const noiseBuf = ctx.createBuffer(1, SAMPLE_RATE, SAMPLE_RATE);
  const nd = noiseBuf.getChannelData(0); for (let i = 0; i < nd.length; i++) nd[i] = rand() * 2 - 1;

  renderPhrase({ ctx, master, revSend, noiseBuf, rand }, id, kind, T0);
  const out = await ctx.startRendering();
  return trim([out.getChannelData(0), out.getChannelData(1)]);
}

/** Cuts trailing silence (below 1e-4), keeps 30 ms of padding, fades the last 10 ms. */
function trim(channels) {
  let last = 0;
  for (let i = channels[0].length - 1; i >= 0; i--) {
    if (Math.abs(channels[0][i]) > 1e-4 || Math.abs(channels[1][i]) > 1e-4) { last = i; break; }
  }
  const end = Math.min(channels[0].length, last + Math.round(0.03 * SAMPLE_RATE));
  const fade = Math.round(0.01 * SAMPLE_RATE);
  return channels.map(c => {
    const s = c.slice(0, end);
    for (let i = 0; i < fade && i < s.length; i++) s[s.length - 1 - i] *= i / fade;
    return s;
  });
}

// The WAV folder is only written into (never emptied), so a wrong --wav path cannot delete anything.
if (!WAV_OUT) rmSync(OUT, { recursive: true, force: true });
const scratch = mkdtempSync(join(tmpdir(), 'notifier-sounds-'));
for (const id of SOUND_IDS) {
  mkdirSync(join(OUT, id), { recursive: true });
  for (const kind of ['done', 'wait']) {
    for (let n = 1; n <= VARIANTS; n++) {
      const channels = await render(id, kind, n);
      if (WAV_OUT) {
        writeWav(join(OUT, id, `${kind}-${n}.wav`), channels, SAMPLE_RATE);
        continue;
      }
      const wav = join(scratch, `${id}-${kind}-${n}.wav`);
      writeWav(wav, channels, SAMPLE_RATE);
      // macOS afconvert: lossless ALAC is ~5x smaller than WAV and plays natively.
      execFileSync('/usr/bin/afconvert', ['-f', 'caff', '-d', 'alac', wav, join(OUT, id, `${kind}-${n}.caf`)]);
    }
  }
  console.log('rendered', id);
}
rmSync(scratch, { recursive: true, force: true });
