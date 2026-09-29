#!/usr/bin/env python3
"""import_gc1ex.py -- the Groove Coaster ARCADE data (GC1EX) -> UGCC-PC's data/.

    python tools/import_gc1ex.py [--gc1ex C:/.../GC1EX/data] [--out data] [--song NAME ...] [--limit N]

What it writes (nothing of the arcade is committed: data/ is git-ignored):

    data/songs.json                   the song list (from boot/stage_param.dat)
    data/songs/<short>/<stem>.wch     each chart in the engine's format (wwp3ds chart2wch)
    data/songs/<short>/<stem>.wcam    its camera track (section 4, wwp3ds camfit)
    data/songs/<short>/jacket.png     stage/2d/<short>_menu.dds
The music is NOT copied (280 WAVs, 5 GB): songs.json names each BGM by its path
under the GC1EX root, and the game reads it from there.

The arcade formats (docs/PLAN.md 4):
  * charts: stage/<stem>.dat, the Wai Wai Party chart with the 44-byte legacy
    header (wwp3ds tools/arcade_chart.py normalises it) and header version
    10702 -- the extension area has blocks 0-1 only; every one of the 877
    arcade charts parses as 10702, 673 of them fail as 10705.  The .wch keeps
    src_version 10702 and the core accepts it.
  * boot/stage_param.dat (the song list), measured here -- big-endian, strings
    are u8 length + UTF-8:
        u16 count (256)
        count x { u32 id; str title, short, artist, sort; u8 genre; str duration;
                  u8 level[4] (easy normal hard extra; 0 = none); str bpm; u8 vol[5];
                  u32 u0, preview_start_ms, preview_end_ms; u8 u1[2];
                  str bgm; str bgm_alt[3]; str variant; str chart[4];
                  str region; u32 u2; u8 u3[3] }
        142 bytes of trailer
    All 256 records land exactly; RANDOM entries have no BGM and no charts.

The converters are wwp3ds's (tools/), which reach D:/WWP/tools themselves:
--wwp3ds points at that repo (default D:/WWP/3ds, env UGCC_WWP3DS).
"""
import argparse
import contextlib
import gzip
import io
import json
import os
import shutil
import struct
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
DIFFS = ('easy', 'normal', 'hard', 'extra')
ARCADE_VERSION = 10702


# ---- boot/stage_param.dat --------------------------------------------------------

class _R:
    def __init__(self, b):
        self.b, self.o = b, 0

    def u8(self):
        v = self.b[self.o]
        self.o += 1
        return v

    def u16(self):
        v = struct.unpack_from('>H', self.b, self.o)[0]
        self.o += 2
        return v

    def u32(self):
        v = struct.unpack_from('>I', self.b, self.o)[0]
        self.o += 4
        return v

    def st(self):
        n = self.u8()
        if self.o + n > len(self.b):
            raise ValueError('stage_param: a string runs past the end at %d' % self.o)
        s = self.b[self.o:self.o + n].decode('utf-8', 'replace')
        self.o += n
        return s


def read_stage_param(path):
    r = _R(open(path, 'rb').read())
    out = []
    for _ in range(r.u16()):
        d = {'id': r.u32()}
        d['title'], d['short'], d['artist'], d['sort'] = r.st(), r.st(), r.st(), r.st()
        d['genre'] = r.u8()
        d['duration'] = r.st()
        d['level'] = [r.u8() for _ in range(4)]
        d['bpm'] = r.st()
        d['vol'] = [r.u8() for _ in range(5)]
        u0, d['preview_start_ms'], d['preview_end_ms'] = r.u32(), r.u32(), r.u32()
        r.u8(); r.u8()
        d['bgm'] = r.st()
        d['bgm_alt'] = [r.st() for _ in range(3)]
        d['variant'] = r.st()
        d['chart'] = [r.st() for _ in range(4)]
        d['region'] = r.st()
        r.u32(); r.u8(); r.u8(); r.u8()
        out.append(d)
    return out


# ---- one chart ---------------------------------------------------------------------

def _wwp3ds_tools(root):
    tools = os.path.join(root, 'tools')
    if not os.path.isfile(os.path.join(tools, 'chart2wch.py')):
        sys.exit('import_gc1ex: no wwp3ds tools at %s (--wwp3ds / UGCC_WWP3DS)' % tools)
    sys.path.insert(0, tools)
    with contextlib.redirect_stdout(io.StringIO()):
        import arcade_chart  # noqa: F401
        import chart2wch  # noqa: F401
        import camfit  # noqa: F401
        import wchfmt  # noqa: F401
        import fmt_chart_sections  # noqa: F401  (D:/WWP/tools, put on the path by chart_dump)
    return sys.modules


def convert_chart(mods, src_dat, out_dir, tmp):
    """stage/<stem>.dat (+ _ext.dat) -> out_dir/<stem>.wch + .wcam; returns (notes, rail, keys)."""
    arcade_chart, chart2wch, camfit, wchfmt, F = (mods['arcade_chart'], mods['chart2wch'], mods['camfit'],
                                                   mods['wchfmt'], mods['fmt_chart_sections'])
    stem = os.path.basename(src_dat)[:-4]
    norm = bytearray(arcade_chart.normalize(open(src_dat, 'rb').read()))
    struct.pack_into('>I', norm, 48, ARCADE_VERSION)
    gz = os.path.join(tmp, stem + '.dat.gz')
    with gzip.open(gz, 'wb') as f:
        f.write(bytes(norm))
    ext = src_dat[:-4] + '_ext.dat'
    if os.path.exists(ext):
        with gzip.open(os.path.join(tmp, stem + '_ext.dat.gz'), 'wb') as f:
            f.write(open(ext, 'rb').read())
    wchfmt.WCH_SRC_VERSION = ARCADE_VERSION          # chart2wch refuses any other source version
    with contextlib.redirect_stdout(io.StringIO()):
        path, model = chart2wch.convert_file(gz, out_dir, quiet=True)
    full = F.ChartFull(bytes(norm), stem)

    class _Cam:
        pass
    cam = _Cam()
    cam.keys = [dict(t=int(r[0]), a=int(r[1]), b=int(r[2]), dist=float(r[3]), yaw=float(r[4]), elev=float(r[5]),
                     off=[float(r[6]), float(r[7]), float(r[8])], c=int(r[9]), e=[float(x) for x in r[10:17]])
                for r in full.s4]
    cam.dist_scale = 1.0                              # the arcade frame is the native 9:16 one
    with open(os.path.join(out_dir, stem + '.wcam'), 'wb') as f:
        f.write(camfit.wcam_bytes(cam))
    h = model['header']
    return h['note_count'], h['rail_count'], len(cam.keys)


# ---- main ------------------------------------------------------------------------------

def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    ap.add_argument('--gc1ex', default=os.environ.get('UGCC_GC1EX', 'C:/Users/ted/Downloads/GC1EX/data'))
    ap.add_argument('--out', default=os.path.join(REPO, 'data'))
    ap.add_argument('--wwp3ds', default=os.environ.get('UGCC_WWP3DS', 'D:/WWP/3ds'))
    ap.add_argument('--song', action='append', help='only these songs (short name or id); repeatable')
    ap.add_argument('--limit', type=int, default=0)
    a = ap.parse_args()

    root = os.path.abspath(a.gc1ex)
    songs = read_stage_param(os.path.join(root, 'boot', 'stage_param.dat'))
    mods = _wwp3ds_tools(a.wwp3ds)
    try:
        from PIL import Image
    except ImportError:
        Image = None
        print('import_gc1ex: Pillow missing -- no jackets')

    out_songs = os.path.join(a.out, 'songs')
    os.makedirs(out_songs, exist_ok=True)
    manifest, errors, charts = [], [], 0
    want = set(s.lower() for s in (a.song or []))
    tmp = tempfile.mkdtemp(prefix='ugcc_import_')
    try:
        for s in songs:
            if not s['bgm'] or not any(s['chart']):
                continue                                  # RANDOM entries, tutorials
            if want and s['short'].lower() not in want and str(s['id']) not in want:
                continue
            if a.limit and len(manifest) >= a.limit:
                break
            bgm = os.path.join('stage', 'sound', s['bgm'] + '_BGM.wav')
            if not os.path.isfile(os.path.join(root, bgm)):
                errors.append('%s: no %s' % (s['short'], bgm))
                continue
            sdir = os.path.join(out_songs, s['short'])
            os.makedirs(sdir, exist_ok=True)
            entry = {'id': s['id'], 'short': s['short'], 'title': s['title'], 'artist': s['artist'],
                     'sort': s['sort'], 'genre': s['genre'], 'duration': s['duration'], 'bpm': s['bpm'],
                     'preview_start_ms': s['preview_start_ms'], 'preview_end_ms': s['preview_end_ms'],
                     'bgm': bgm.replace('\\', '/'), 'charts': []}
            for k, stem in enumerate(s['chart']):
                if not stem:
                    continue
                src = os.path.join(root, 'stage', stem + '.dat')
                if not os.path.isfile(src):
                    errors.append('%s: no chart %s' % (s['short'], stem))
                    continue
                try:
                    notes, rail, keys = convert_chart(mods, src, sdir, tmp)
                except Exception as e:                    # noqa: BLE001 -- report and go on
                    errors.append('%s %s: %s: %s' % (s['short'], stem, type(e).__name__, e))
                    continue
                charts += 1
                entry['charts'].append({'difficulty': k, 'name': DIFFS[k], 'level': s['level'][k],
                                        'file': 'songs/%s/%s.wch' % (s['short'], stem), 'notes': notes,
                                        'camera_keys': keys})
            jacket = os.path.join(root, 'stage', '2d', s['short'] + '_menu.dds')
            if Image and os.path.isfile(jacket):
                Image.open(jacket).save(os.path.join(sdir, 'jacket.png'))
                entry['jacket'] = 'songs/%s/jacket.png' % s['short']
            if entry['charts']:
                manifest.append(entry)
                print('  %4d %-14s %-40s %d chart(s)' % (s['id'], s['short'], s['title'][:40], len(entry['charts'])))
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    with open(os.path.join(a.out, 'songs.json'), 'w', encoding='utf-8') as f:
        json.dump({'source': 'GC1EX', 'gc1ex_root': root.replace('\\', '/'), 'songs': manifest}, f,
                  ensure_ascii=False, indent=1)
    for e in errors:
        print('  ERROR ' + e)
    print('import_gc1ex: %d songs, %d charts, %d error(s) -> %s' % (len(manifest), charts, len(errors),
                                                                     os.path.join(a.out, 'songs.json')))
    return 1 if errors else 0


if __name__ == '__main__':
    sys.exit(main())
