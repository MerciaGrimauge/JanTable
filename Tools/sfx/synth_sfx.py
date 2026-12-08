# JanTable - a mahjong table for VRChat worlds
# Copyright (C) 2026 The JanTable Authors
#
# This program is free software: you can redistribute it and/or modify
# it under the terms of the GNU General Public License as published by
# the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version, with the additional permission
# given in LICENSE-EXCEPTION.txt.
#
# This program is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU General Public License for more details.
#
# You should have received a copy of the GNU General Public License
# along with this program.  If not, see <https://www.gnu.org/licenses/>.
#
# SPDX-License-Identifier: GPL-3.0-or-later

# JanTable: synthesize short sound effects with the Python standard library only.
# Run from the repository root (Python 3):
#   python Tools/sfx/synth_sfx.py [--out DIR]
# --out DIR: output folder (environment variable JANTABLE_AUDIO_DIR; default Assets/JanTable/Audio)
# Output: *.wav (44.1 kHz, 16 bit, mono). The random seed is fixed, so every run gives the same files.
import math, os, random, struct, sys, wave

HERE = os.path.dirname(os.path.abspath(__file__))


def out_dir():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    if "--out" in a and a.index("--out") + 1 < len(a):
        return os.path.abspath(a[a.index("--out") + 1])
    v = os.environ.get("JANTABLE_AUDIO_DIR")
    return os.path.abspath(v) if v else os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "JanTable", "Audio"))


OUT = out_dir()
SR = 44100

def save(name, samples, peak):
    """Normalize to `peak` (0..1 of full scale), add 2 ms fade in/out, write 16-bit mono."""
    m = max(1e-9, max(abs(s) for s in samples))
    g = peak / m
    n = len(samples)
    f = int(0.002 * SR)
    out = bytearray()
    for i, s in enumerate(samples):
        e = 1.0
        if i < f:
            e = i / f
        elif i > n - f:
            e = (n - i) / f
        v = int(max(-1.0, min(1.0, s * g * e)) * 32767)
        out += struct.pack("<h", v)
    os.makedirs(OUT, exist_ok=True)
    p = os.path.join(OUT, name)
    with wave.open(p, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(bytes(out))
    print("SFX %s %.3f s peak=%.2f" % (name, n / SR, peak))

def lowpass(x, a):
    y, out = 0.0, []
    for s in x:
        y += a * (s - y)
        out.append(y)
    return out

def click(rnd, dur, freqs, decay, noise_amt, noise_decay):
    """Hard plastic click: a short filtered noise burst plus fast-decaying resonances."""
    n = int(dur * SR)
    noise = lowpass([rnd.uniform(-1, 1) for _ in range(n)], 0.55)
    out = []
    ph = [rnd.random() * 6.28 for _ in freqs]
    for i in range(n):
        t = i / SR
        s = noise_amt * noise[i] * math.exp(-t / noise_decay)
        for k, (f, a) in enumerate(freqs):
            s += a * math.sin(2 * math.pi * f * t + ph[k]) * math.exp(-t / decay)
        out.append(s)
    return out

def mix_into(buf, src, start, gain=1.0):
    for i, s in enumerate(src):
        j = start + i
        if j < len(buf):
            buf[j] += s * gain

def bell(f0, dur, partials, decay):
    n = int(dur * SR)
    out = []
    for i in range(n):
        t = i / SR
        s = 0.0
        for (r, a, d) in partials:
            s += a * math.sin(2 * math.pi * f0 * r * t) * math.exp(-t / (decay * d))
        out.append(s)
    return out

def main():
    rnd = random.Random(20261127)
    # tile discard clicks (3 variants)
    save("tile_click_1.wav", click(rnd, 0.09, [(2900, 1.0), (4700, 0.5), (1500, 0.35)], 0.012, 0.9, 0.006), 0.40)
    save("tile_click_2.wav", click(rnd, 0.10, [(2500, 1.0), (4100, 0.45), (1250, 0.4)], 0.014, 0.8, 0.007), 0.40)
    save("tile_click_3.wav", click(rnd, 0.08, [(3300, 1.0), (5200, 0.4), (1800, 0.3)], 0.010, 1.0, 0.005), 0.38)
    # shuffling: many small clicks with a soft rumbling bed, swelling in and out
    dur = 1.6
    n = int(dur * SR)
    buf = [0.0] * n
    bed = lowpass([rnd.uniform(-1, 1) for _ in range(n)], 0.08)
    for i in range(n):
        t = i / dur / SR
        buf[i] = 0.25 * bed[i] * math.sin(math.pi * t)
    for _ in range(140):
        t = rnd.random()
        env = math.sin(math.pi * t)
        c = click(rnd, 0.04, [(rnd.uniform(1800, 3800), 1.0), (rnd.uniform(3500, 5500), 0.4)],
                  rnd.uniform(0.004, 0.008), 0.7, 0.003)
        mix_into(buf, c, int(t * (n - len(c))), rnd.uniform(0.25, 0.7) * env)
    save("tile_shuffle.wav", buf, 0.32)
    # riichi: a point stick dropped on the table, "chirin" (two quick metallic hits)
    p = [(1.0, 1.0, 1.0), (2.76, 0.55, 0.6), (5.40, 0.35, 0.35), (8.93, 0.2, 0.2)]
    hit1 = bell(1650, 0.7, p, 0.22)
    hit2 = bell(1980, 0.6, p, 0.18)
    buf = [0.0] * int(0.8 * SR)
    mix_into(buf, click(rnd, 0.03, [(3500, 0.6)], 0.004, 0.8, 0.003), 0, 0.6)
    mix_into(buf, hit1, 0, 1.0)
    mix_into(buf, hit2, int(0.075 * SR), 0.7)
    save("riichi_chime.wav", buf, 0.30)
    # win: short rising arpeggio of soft bell tones (C6 E6 G6 C7)
    notes = [1046.5, 1318.5, 1568.0, 2093.0]
    pb = [(1.0, 1.0, 1.0), (2.0, 0.3, 0.5), (3.0, 0.12, 0.3)]
    buf = [0.0] * int(1.1 * SR)
    for k, f in enumerate(notes):
        mix_into(buf, bell(f, 0.9 - 0.1 * k, pb, 0.25 + 0.05 * k), int(k * 0.09 * SR), 0.8 if k < 3 else 1.0)
    save("agari_fanfare.wav", buf, 0.30)
    # your turn: a small soft two-tone ping
    n = int(0.22 * SR)
    buf = []
    for i in range(n):
        t = i / SR
        a = min(1.0, t / 0.008) * math.exp(-t / 0.06)
        f = 880.0 if t < 0.07 else 1320.0
        buf.append(a * (math.sin(2 * math.pi * f * t) + 0.2 * math.sin(4 * math.pi * f * t)))
    save("turn_ping.wav", buf, 0.22)

main()
