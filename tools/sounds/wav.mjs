import { writeFileSync } from 'node:fs';

/** Writes channels (Float32Array[]) as 16-bit PCM WAV. */
export function writeWav(path, channels, sampleRate) {
  const frames = channels[0].length, count = channels.length, bytesPerFrame = 2 * count;
  const buf = Buffer.alloc(44 + frames * bytesPerFrame);
  buf.write('RIFF', 0); buf.writeUInt32LE(36 + frames * bytesPerFrame, 4); buf.write('WAVE', 8);
  buf.write('fmt ', 12); buf.writeUInt32LE(16, 16); buf.writeUInt16LE(1, 20); buf.writeUInt16LE(count, 22);
  buf.writeUInt32LE(sampleRate, 24); buf.writeUInt32LE(sampleRate * bytesPerFrame, 28);
  buf.writeUInt16LE(bytesPerFrame, 32); buf.writeUInt16LE(16, 34);
  buf.write('data', 36); buf.writeUInt32LE(frames * bytesPerFrame, 40);
  let o = 44;
  for (let i = 0; i < frames; i++) {
    for (let c = 0; c < count; c++) {
      const s = Math.max(-1, Math.min(1, channels[c][i]));
      buf.writeInt16LE(Math.round(s < 0 ? s * 0x8000 : s * 0x7fff), o);
      o += 2;
    }
  }
  writeFileSync(path, buf);
}
