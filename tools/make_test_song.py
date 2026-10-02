"""make_test_song.py -- music and a jacket for a stage project, synthesized
(so the example project ships no audio): audio/song.wav and art/jacket.png.

    python tools/make_test_song.py "examples/First Stage.ugcproj" [beats]

Reads the project's bpm and offset; writes 16-bit stereo 44.1 kHz WAV of a
four-chord loop (kick, snare, hats, bass, a lead from beat 32), `beats` long
(default 96) plus two seconds, and a 512 x 512 PNG.  Standard library only.
"""
import json, math, os, re, struct, sys, zlib

RATE = 44100


def load_project(folder):
    text = open(os.path.join(folder, 'project.json'), encoding='utf-8').read()
    text = re.sub(r'^\s*//.*$', '', text, flags=re.M)          # the project files allow // comments
    return json.loads(text)


def note_hz(n):                                                  # MIDI note -> Hz
    return 440.0 * 2.0 ** ((n - 69) / 12.0)


def render(bpm, offset_ms, beats):
    beat = 60.0 / bpm
    total = int(RATE * (offset_ms / 1000.0 + beats * beat + 2.0))
    L = [0.0] * total
    R = [0.0] * total
    chords = [(57, 60, 64), (53, 57, 60), (48, 52, 55), (55, 59, 62)]   # Am F C G
    lead = [76, 74, 72, 74, 76, 79, 76, 72]

    def add(t0, dur, fn, pan=0.0, gain=1.0):
        a = int(t0 * RATE)
        n = int(dur * RATE)
        gl, gr = gain * (1.0 - max(pan, 0.0)), gain * (1.0 + min(pan, 0.0))
        for i in range(n):
            k = a + i
            if 0 <= k < total:
                v = fn(i / RATE)
                L[k] += v * gl
                R[k] += v * gr

    t0 = offset_ms / 1000.0
    for b in range(beats):
        t = t0 + b * beat
        bar = b // 4
        ch = chords[bar % 4]
        add(t, 0.25, lambda x: math.sin(2 * math.pi * (50 + 90 * math.exp(-x * 30)) * x) * math.exp(-x * 9), 0.0, 0.9)   # kick
        if b % 2 == 1:
            seed = [12345]

            def noise(x, s=seed):
                s[0] = (s[0] * 1103515245 + 12345) & 0x7fffffff
                return (s[0] / 0x3fffffff - 1.0) * math.exp(-x * 18)
            add(t, 0.2, noise, 0.0, 0.35)                                                                              # snare
        for h in (0.0, 0.5):
            hs = [b * 7 + int(h * 2)]

            def hat(x, s=hs):
                s[0] = (s[0] * 1103515245 + 12345) & 0x7fffffff
                return (s[0] / 0x3fffffff - 1.0) * math.exp(-x * 60)
            add(t + h * beat, 0.05, hat, 0.3 if h else -0.3, 0.12)                                                    # hats
        f = note_hz(ch[0] - 24)
        add(t, beat * 0.9, lambda x, f=f: (2.0 * ((x * f) % 1.0) - 1.0) * 0.5 * math.exp(-x * 3), 0.0, 0.35)        # bass
        if b % 4 == 0:
            for k, n in enumerate(ch):
                fq = note_hz(n)
                add(t, beat * 4, lambda x, fq=fq: math.sin(2 * math.pi * fq * x) * min(1.0, x * 8) * math.exp(-x * 0.6), (k - 1) * 0.4, 0.08)  # pad
        if 32 <= b < 64:
            for h in (0.0, 0.5):
                fq = note_hz(lead[(b * 2 + int(h * 2)) % len(lead)])
                add(t + h * beat, beat * 0.45, lambda x, fq=fq: (1.0 if (x * fq) % 1.0 < 0.5 else -1.0) * math.exp(-x * 6), 0.2, 0.06)  # lead
    peak = max(1e-9, max(max(abs(v) for v in L), max(abs(v) for v in R)))
    g = 0.89 / peak
    out = bytearray()
    for i in range(total):
        out += struct.pack('<hh', int(L[i] * g * 32767), int(R[i] * g * 32767))
    return bytes(out)


def write_wav(path, pcm):
    hdr = b'RIFF' + struct.pack('<I', 36 + len(pcm)) + b'WAVE'
    hdr += b'fmt ' + struct.pack('<IHHIIHH', 16, 1, 2, RATE, RATE * 4, 4, 16)
    hdr += b'data' + struct.pack('<I', len(pcm))
    with open(path, 'wb') as f:
        f.write(hdr + pcm)


def write_png(path, w, h, pixel):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        for x in range(w):
            raw += bytes(pixel(x, y))

    def chunk(t, d):
        return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0))   # 8-bit RGB
    png += chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b'')
    with open(path, 'wb') as f:
        f.write(png)


def jacket(x, y):
    # a dark gradient with a cyan course curving through it
    u, v = x / 511.0, y / 511.0
    r, g, b = 10 + 40 * v, 10 + 20 * v, 40 + 80 * v
    cy = 0.5 + 0.25 * math.sin(u * math.pi * 2.0)
    d = abs(v - cy)
    if d < 0.02:
        r, g, b = 80, 255, 255
    elif d < 0.05:
        k = (0.05 - d) / 0.03
        r, g, b = r + 40 * k, g + 180 * k, b + 150 * k
    return (int(min(r, 255)), int(min(g, 255)), int(min(b, 255)))


def main():
    folder = sys.argv[1]
    beats = int(sys.argv[2]) if len(sys.argv) > 2 else 96
    p = load_project(folder)
    bpm = p.get('bpm') or p['tempo'][0]['bpm']
    os.makedirs(os.path.join(folder, 'audio'), exist_ok=True)
    os.makedirs(os.path.join(folder, 'art'), exist_ok=True)
    write_wav(os.path.join(folder, 'audio', 'song.wav'), render(bpm, p.get('offset', 0), beats))
    write_png(os.path.join(folder, 'art', 'jacket.png'), 512, 512, jacket)
    print('wrote audio/song.wav (%d beats at %d BPM) and art/jacket.png in %s' % (beats, bpm, folder))


if __name__ == '__main__':
    main()
