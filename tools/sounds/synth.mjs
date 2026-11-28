// The approved sounds, ported verbatim from the brainstorm mockups so the rendered files match
// what the user picked in the browser. Only change: Math.random() -> env.rand() (seeded, reproducible).
//   ids 1-4: docs/superpowers/specs/2026-11-29-menubar-clawd-mockups/sound.html    (KEYS, RHYTHM)
//   ids 5-10: docs/superpowers/specs/2026-11-29-menubar-clawd-mockups/sound-v2.html (P; pen = this version)

export const SOUND_IDS = ['thock', 'marble', 'clicky', 'typewriter', 'chip', 'babble', 'kalimba', 'drop', 'knock', 'pen'];
export const KEYBOARD_IDS = new Set(['thock', 'marble', 'clicky', 'typewriter']);

/** Schedules sound `id`'s `kind` ('done' | 'wait') phrase at time t0 on env = {ctx, master, revSend, noiseBuf, rand}. */
export function renderPhrase(env, id, kind, t0) {
  if (KEYBOARD_IDS.has(id)) keyboardPhrase(env, id, kind, t0);
  else phrasesV2(env)[id][kind](t0);
}

// ---------------------------------------------------------------- sound.html (ids 1-4)

function keyboardPhrase(env, profile, rhythm, t0) {
  const { ctx, master, revSend, noiseBuf, rand } = env;

  function bus(t, sendAmt) {
    const g = ctx.createGain(); g.connect(master);
    const s = ctx.createGain(); s.gain.value = sendAmt; g.connect(s); s.connect(revSend);
    return g;
  }
  function noise(t, dest, { type = 'bandpass', f = 1000, q = 1, dur = 0.02, gain = 0.5 }) {
    const src = ctx.createBufferSource(); src.buffer = noiseBuf;
    const fl = ctx.createBiquadFilter(); fl.type = type; fl.frequency.value = f; fl.Q.value = q;
    const g = ctx.createGain(); g.gain.setValueAtTime(0.0001, t); g.gain.linearRampToValueAtTime(gain, t + 0.0006); g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
    src.connect(fl); fl.connect(g); g.connect(dest);
    src.start(t, rand() * 0.8, dur + 0.05);
  }
  function tone(t, dest, { type = 'sine', f = 200, f2, dur = 0.05, gain = 0.4 }) {
    const o = ctx.createOscillator(); o.type = type; o.frequency.setValueAtTime(f, t);
    if (f2) o.frequency.exponentialRampToValueAtTime(f2, t + dur);
    const g = ctx.createGain(); g.gain.setValueAtTime(0.0001, t); g.gain.linearRampToValueAtTime(gain, t + 0.001); g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
    o.connect(g); g.connect(dest); o.start(t); o.stop(t + dur + 0.03);
  }

  // One keystroke per profile. v = velocity, p = pitch multiplier, big = enter/spacebar-sized key
  const KEYS = {
    thock(t, v, p, big) {
      const b = bus(t, big ? 1.0 : 0.45), L = big ? 1.6 : 1, P = p * (big ? 0.78 : 1);
      noise(t, b, { f: 2300 * P, q: 0.9, dur: 0.012, gain: 0.28 * v });
      noise(t, b, { type: 'lowpass', f: 950 * P, q: 0.8, dur: 0.05 * L, gain: 0.75 * v });
      tone(t, b, { f: 220 * P, f2: 115 * P, dur: 0.055 * L, gain: 0.55 * v });
      if (big) noise(t + 0.009, b, { f: 3200, q: 5, dur: 0.01, gain: 0.08 * v });
      noise(t + (big ? 0.075 : 0.055), b, { f: 1700 * P, q: 1, dur: 0.016, gain: 0.12 * v });
    },
    marble(t, v, p, big) {
      const b = bus(t, big ? 1.0 : 0.55), L = big ? 1.7 : 1, P = p * (big ? 0.74 : 1);
      tone(t, b, { f: 1250 * P, f2: 1120 * P, dur: 0.04 * L, gain: 0.33 * v });
      tone(t, b, { f: 2650 * P, dur: 0.016 * L, gain: 0.09 * v });
      noise(t, b, { f: 1400 * P, q: 6, dur: 0.028 * L, gain: 0.32 * v });
      noise(t, b, { type: 'lowpass', f: 650 * P, q: 0.7, dur: 0.03 * L, gain: 0.3 * v });
      tone(t + 0.05, b, { f: 1550 * P, dur: 0.012, gain: 0.06 * v });
    },
    clicky(t, v, p, big) {
      const b = bus(t, big ? 0.9 : 0.35), L = big ? 1.5 : 1, P = p * (big ? 0.8 : 1);
      noise(t, b, { type: 'highpass', f: 3600 * P, q: 0.7, dur: 0.006, gain: 0.55 * v });
      noise(t, b, { f: 4600 * P, q: 3, dur: 0.01, gain: 0.32 * v });
      tone(t, b, { type: 'triangle', f: 1850 * P, f2: 1500 * P, dur: 0.012, gain: 0.12 * v });
      noise(t + 0.008, b, { f: 1250 * P, q: 0.8, dur: 0.032 * L, gain: 0.32 * v });
      tone(t + 0.008, b, { f: 260 * P, f2: 150 * P, dur: 0.03 * L, gain: 0.2 * v });
      noise(t + 0.046, b, { type: 'highpass', f: 3200 * P, q: 0.7, dur: 0.006, gain: 0.25 * v });
    },
    typewriter(t, v, p, big) {
      const b = bus(t, 0.5), P = p;
      noise(t, b, { f: 2500 * P, q: 1.4, dur: 0.022, gain: 0.6 * v });
      noise(t, b, { type: 'lowpass', f: 420 * P, q: 0.8, dur: 0.065, gain: 0.55 * v });
      tone(t, b, { type: 'square', f: 95 * P, f2: 60 * P, dur: 0.03, gain: 0.06 * v });
      tone(t + 0.002, b, { type: 'triangle', f: 3300 * P, dur: 0.03, gain: 0.05 * v });
      if (big) { // carriage-return bell
        const bb = bus(t, 1.0), tb = t + 0.09;
        tone(tb, bb, { f: 2093, dur: 1.3, gain: 0.22 });
        tone(tb, bb, { f: 4186, dur: 0.6, gain: 0.05 });
        tone(tb, bb, { f: 5470, dur: 0.3, gain: 0.03 });
      }
    }
  };

  // [time(s), velocity, isBigKey, pitch]
  const RHYTHM = {
    done: [[0, 0.9, false, 1], [0.095, 0.6, false, 1], [0.17, 0.66, false, 1], [0.24, 0.6, false, 1], [0.40, 1.0, true, 1]],
    wait: [[0, 0.8, false, 1], [0.32, 0.85, false, 1.25]]
  };

  RHYTHM[rhythm].forEach(([dt, v, big, pm]) => {
    const j = (rand() - 0.5) * 0.012, vj = v * (0.92 + rand() * 0.16), pj = pm * (0.96 + rand() * 0.08);
    KEYS[profile](t0 + dt + j, vj, pj, big);
  });
}

// ---------------------------------------------------------------- sound-v2.html (ids 5-10)

function phrasesV2(environment) {
  const { ctx, master, revSend, noiseBuf, rand } = environment;
  const midi = n => 440 * Math.pow(2, (n - 69) / 12);
  function bus(sendAmt) {
    const g = ctx.createGain(); g.connect(master);
    const s = ctx.createGain(); s.gain.value = sendAmt; g.connect(s); s.connect(revSend);
    return g;
  }
  function env(g, t, peak, a, dur) {
    g.gain.setValueAtTime(0.0001, t); g.gain.linearRampToValueAtTime(peak, t + a); g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
  }
  function tone(t, dest, { type = 'sine', f = 440, f2, slide = 'exp', dur = 0.1, gain = 0.3, a = 0.002, lp }) {
    const o = ctx.createOscillator(); o.type = type; o.frequency.setValueAtTime(f, t);
    if (f2) (slide === 'lin' ? o.frequency.linearRampToValueAtTime(f2, t + dur) : o.frequency.exponentialRampToValueAtTime(f2, t + Math.min(dur, 0.05)));
    const g = ctx.createGain(); env(g, t, gain, a, dur);
    if (lp) { const f_ = ctx.createBiquadFilter(); f_.type = 'lowpass'; f_.frequency.value = lp; o.connect(f_); f_.connect(g); } else o.connect(g);
    g.connect(dest); o.start(t); o.stop(t + dur + 0.05);
    return o;
  }
  function noise(t, dest, { type = 'bandpass', f = 1000, q = 1, dur = 0.02, gain = 0.5, a = 0.0006 }) {
    const src = ctx.createBufferSource(); src.buffer = noiseBuf;
    const fl = ctx.createBiquadFilter(); fl.type = type; fl.frequency.value = f; fl.Q.value = q;
    const g = ctx.createGain(); env(g, t, gain, a, dur);
    src.connect(fl); fl.connect(g); g.connect(dest);
    src.start(t, rand() * 0.8, dur + 0.05);
  }

  return {
    chip: {
      done(t) {
        const b = bus(0.25), notes = [76, 79, 84, 88], at = [0, 0.075, 0.15, 0.225];
        notes.forEach((n, i) => {
          const last = i === notes.length - 1;
          tone(t + at[i], b, { type: 'square', f: midi(n), dur: last ? 0.34 : 0.075, gain: 0.08, a: 0.001, lp: 4500 });
          if (last) tone(t + at[i], b, { type: 'triangle', f: midi(n - 12), dur: 0.34, gain: 0.1 });
        });
      },
      wait(t) {
        const b = bus(0.25);
        tone(t, b, { type: 'square', f: midi(79), dur: 0.09, gain: 0.08, a: 0.001, lp: 4500 });
        tone(t + 0.24, b, { type: 'square', f: midi(84), dur: 0.2, gain: 0.08, a: 0.001, lp: 4500 });
      }
    },
    babble: {
      syl(t, dest, f, f2, dur, gain) {
        const o = tone(t, dest, { type: 'triangle', f, f2, slide: 'lin', dur, gain, a: 0.012, lp: f * 3.5 });
        const lfo = ctx.createOscillator(); lfo.frequency.value = 26;
        const lg = ctx.createGain(); lg.gain.value = f * 0.035; lfo.connect(lg); lg.connect(o.frequency);
        lfo.start(t); lfo.stop(t + dur + 0.05);
        tone(t, dest, { type: 'square', f, f2, slide: 'lin', dur, gain: gain * 0.12, a: 0.012, lp: f * 2.5 });
      },
      done(t) {
        const b = bus(0.2), at = [0, 0.085, 0.17, 0.255];
        at.forEach(x => { const f = 470 + rand() * 260; this.syl(t + x, b, f, f * (0.92 + rand() * 0.16), 0.065, 0.32); });
        this.syl(t + 0.36, b, 760, 1020, 0.15, 0.34);
      },
      wait(t) {
        const b = bus(0.2);
        this.syl(t, b, 600, 580, 0.08, 0.32);
        this.syl(t + 0.26, b, 620, 900, 0.17, 0.34);
      }
    },
    kalimba: {
      note(t, dest, n, gain = 0.32) {
        const f = midi(n);
        tone(t, dest, { f, dur: 1.3, gain, a: 0.002 });
        tone(t, dest, { f: f * 3.01, dur: 0.16, gain: gain * 0.18 });
        tone(t, dest, { f: f * 5.3, dur: 0.07, gain: gain * 0.08 });
        noise(t, dest, { f: 3200, q: 2, dur: 0.006, gain: 0.05 });
      },
      done(t) {
        const b = bus(0.6), notes = [72, 76, 79, 84], at = [0, 0.11, 0.22, 0.37];
        notes.forEach((n, i) => this.note(t + at[i], b, n, i === 3 ? 0.36 : 0.3));
      },
      wait(t) {
        const b = bus(0.6);
        this.note(t, b, 76); this.note(t + 0.3, b, 81);
      }
    },
    drop: {
      one(t, dest, f, gain = 0.3, dur = 0.13) {
        tone(t, dest, { f: f * 0.55, f2: f * 1.5, dur, gain, a: 0.003 });
        tone(t + 0.004, dest, { f: f * 1.1, f2: f * 2.2, dur: dur * 0.5, gain: gain * 0.15 });
      },
      done(t) {
        const b = bus(0.8), fs = [650, 850, 1120], at = [0, 0.15, 0.31];
        fs.forEach((f, i) => this.one(t + at[i], b, f, i === 2 ? 0.34 : 0.28, i === 2 ? 0.2 : 0.13));
      },
      wait(t) {
        const b = bus(0.8);
        this.one(t, b, 800); this.one(t + 0.34, b, 1150, 0.3, 0.18);
      }
    },
    knock: {
      one(t, dest, v = 1, p = 1) {
        noise(t, dest, { f: 850 * p, q: 7, dur: 0.07, gain: 0.55 * v });
        tone(t, dest, { f: 640 * p, f2: 560 * p, dur: 0.06, gain: 0.3 * v });
        noise(t, dest, { type: 'lowpass', f: 320 * p, q: 0.8, dur: 0.05, gain: 0.35 * v });
        noise(t, dest, { type: 'highpass', f: 3000, q: 0.7, dur: 0.004, gain: 0.12 * v });
      },
      done(t) {
        const b = bus(0.5), at = [0, 0.15, 0.3];
        at.forEach((x, i) => this.one(t + x, b, i === 2 ? 1.05 : 0.85, 1 + (rand() - 0.5) * 0.04));
      },
      wait(t) {
        const b = bus(0.5);
        this.one(t, b, 0.75); this.one(t + 0.38, b, 0.8, 1.12);
      }
    },
    pen: {
      click(t, dest, p = 1, v = 1) {
        noise(t, dest, { type: 'highpass', f: 2600 * p, q: 0.7, dur: 0.005, gain: 0.5 * v });
        tone(t, dest, { type: 'triangle', f: 2400 * p, dur: 0.012, gain: 0.14 * v });
        noise(t + 0.028, dest, { f: 1500 * p, q: 1.2, dur: 0.01, gain: 0.3 * v });
        tone(t + 0.028, dest, { type: 'triangle', f: 1300 * p, dur: 0.012, gain: 0.08 * v });
      },
      done(t) {
        const b = bus(0.3);
        let x = 0;
        for (let i = 0; i < 9; i++) {
          const d = 0.03 + rand() * 0.02;
          noise(t + x, b, { f: 3300 + rand() * 1800, q: 1.4, dur: d, gain: 0.07 + rand() * 0.05, a: 0.008 });
          x += d * (0.8 + rand() * 0.5);
        }
        this.click(t + 0.5, b);
      },
      wait(t) {
        const b = bus(0.3);
        this.click(t, b, 1, 0.85); this.click(t + 0.36, b, 1.15, 0.9);
      }
    }
  };
}
