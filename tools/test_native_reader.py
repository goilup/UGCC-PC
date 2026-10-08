#!/usr/bin/env python3
"""test_native_reader.py -- the core's native readers against the converters.

    python tools/test_native_reader.py [--game C:/.../GC1EX] [--data data] [--gz N]

The core reads a game folder as it ships (ugcc_game_open / ugcc_game_chart_load,
core/src/gamedir.c + src_chart.c).  tools/import_gc1ex.py wrote the same charts
through wwp3ds's Python converters (chart2wch.py, camfit.py) into data/.  For
every chart this requires the two to be the same bytes:

  * the .wch image (ugcc_chart_image) == data/songs/<short>/<stem>.wch
  * the camera track (ugcc_chart_camera_image) == its .wcam

but for one difference on purpose: a sustain that crosses a tempo change ends at the tempo where it starts
(t + length x 60000 / bpm(t), as the game does), where chart2wch.py integrates over the change; such charts
must match once the reference's ends are moved there, and are listed.

and it checks the gzip path (Wai Wai Party's .dat.gz): --gz N charts are
gzipped here at levels 0 / 1 / 6 / 9 (stored, fixed and dynamic blocks) and
must read identically to the plain .dat.  Also: every song's music opens as
WAV and every jacket decodes.  Uses the built DLL (build/ugcc_core.dll).
"""
import argparse
import ctypes as C
import gzip
import os
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)

TEXT_TITLE, TEXT_SHORT, TEXT_MUSIC, TEXT_JACKET, TEXT_CHART, TEXT_STEM = 0, 3, 6, 7, 8, 16


class Song(C.Structure):
    _fields_ = [('id', C.c_int32), ('genre', C.c_int32), ('level', C.c_int32 * 8), ('has_chart', C.c_int32 * 8),
                ('preview_start_ms', C.c_int32), ('preview_end_ms', C.c_int32), ('has_jacket', C.c_int32),
                ('cam_dist_scale', C.c_float), ('se_set', C.c_int32), ('fx_skin', C.c_int32)]


class GameInfo(C.Structure):
    _fields_ = [('kind', C.c_int32), ('song_count', C.c_int32), ('skipped', C.c_int32), ('layers', C.c_int32),
                ('fx_skin_count', C.c_int32), ('judg_time_offset_ms', C.c_int32), ('game_time_offset_ms', C.c_int32),
                ('lever_chattering_ms', C.c_int32)]


class AudioInfo(C.Structure):
    _fields_ = [('rate', C.c_int32), ('channels', C.c_int32), ('frames', C.c_int32)]


class ImageInfo(C.Structure):
    _fields_ = [('width', C.c_int32), ('height', C.c_int32)]


def load_dll():
    dll = C.CDLL(os.path.join(REPO, 'build', 'ugcc_core.dll'))
    P = C.c_void_p
    for name, res, args in (
            ('ugcc_last_error', C.c_char_p, []),
            ('ugcc_game_open', P, [C.c_char_p]), ('ugcc_game_close', None, [P]),
            ('ugcc_game_info', None, [P, C.POINTER(GameInfo)]),
            ('ugcc_game_song', C.c_int32, [P, C.c_int32, C.POINTER(Song)]),
            ('ugcc_game_song_text', C.c_char_p, [P, C.c_int32, C.c_int32]),
            ('ugcc_game_chart_load', P, [P, C.c_int32, C.c_int32]),
            ('ugcc_chart_load', P, [C.c_char_p]), ('ugcc_chart_free', None, [P]),
            ('ugcc_chart_image', C.c_int32, [P, C.c_char_p, C.c_int32]),
            ('ugcc_chart_camera_image', C.c_int32, [P, C.c_char_p, C.c_int32]),
            ('ugcc_audio_open', P, [C.c_char_p]), ('ugcc_audio_close', None, [P]),
            ('ugcc_audio_info', None, [P, C.POINTER(AudioInfo)]),
            ('ugcc_audio_read', C.c_int32, [P, C.POINTER(C.c_float), C.c_int32]),
            ('ugcc_image_load', P, [C.c_char_p]), ('ugcc_image_free', None, [P]),
            ('ugcc_image_info', None, [P, C.POINTER(ImageInfo)])):
        f = getattr(dll, name)
        f.restype = res
        f.argtypes = args
    return dll


def image(dll, fn, h):
    n = fn(h, None, 0)
    buf = C.create_string_buffer(n)
    fn(h, buf, n)
    return buf.raw


def first_diff(a, b):
    for i in range(min(len(a), len(b))):
        if a[i] != b[i]:
            return i
    return min(len(a), len(b))


def where(off, blob):
    """Name the .wch field at byte `off` (header / bpm / rail / note k +x / dual k +x)."""
    import struct
    hdr = struct.unpack_from('<4sIIIIIIIIIII', blob, 0)
    nb, nr, nn, nd, ob, orl, on, od = hdr[7], hdr[6], hdr[4], hdr[5], hdr[8], hdr[9], hdr[10], hdr[11]
    if off < 128:
        return 'header +0x%x' % off
    if off < orl:
        return 'bpm %d' % ((off - ob) // 8)
    if off < on:
        return 'rail %d +%d' % ((off - orl) // 24, (off - orl) % 24)
    if off < od:
        return 'note %d +0x%x' % ((off - on) // 120, (off - on) % 120)
    return 'dual %d +0x%x' % ((off - od) // 120, (off - od) % 120)


def start_tempo_ends(blob):
    """The converter's .wch with each sustain that crosses a tempo change ending where the game ends it: t + length
    x 60000 / bpm(t), the tempo where it starts (core/src/src_chart.c end_ms), where chart2wch.py integrates over the
    change.  Returns (the .wch so changed, how many ends changed)."""
    import struct
    hdr = struct.unpack_from('<4sIIIIIIIIIII', blob, 0)
    nn, nd, nb, ob, on, od = hdr[4], hdr[5], hdr[7], hdr[8], hdr[10], hdr[11]
    bpm = [struct.unpack_from('<II', blob, ob + 8 * k) for k in range(nb)]
    out, changed = bytearray(blob), 0
    for base, count in ((on, nn), (od, nd)):
        for k in range(count):
            o = base + 120 * k
            t, end = struct.unpack_from('<II', blob, o)
            length = struct.unpack_from('<f', blob, o + 0x38)[0]
            if not end or not bpm:
                continue
            b = bpm[0][1]
            for bt, v in bpm[1:]:
                if bt <= t:
                    b = v
            mine = int(t + length * (60000.0 / b))
            if mine != end and any(t < bt < max(mine, end) for bt, _ in bpm):
                struct.pack_into('<I', out, o + 4, mine)
                changed += 1
    return bytes(out), changed


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    ap.add_argument('--game', default=os.environ.get('UGCC_GC1EX', 'C:/Users/ted/Downloads/GC1EX'))
    ap.add_argument('--data', default=os.path.join(REPO, 'data'))
    ap.add_argument('--gz', type=int, default=24, help='charts to round-trip through gzip (0 = none)')
    a = ap.parse_args()
    dll = load_dll()

    g = dll.ugcc_game_open(a.game.encode('utf-8'))
    if not g:
        sys.exit('ugcc_game_open: %s' % dll.ugcc_last_error().decode())
    info = GameInfo()
    dll.ugcc_game_info(g, C.byref(info))
    print('game kind %d: %d songs (%d list entries skipped)' % (info.kind, info.song_count, info.skipped))

    same = diff = missing = failed = cam_diff = 0
    audio_bad = jacket_bad = 0
    mc_diff = []
    tempo_ends = []
    gz_pool = []
    for i in range(info.song_count):
        s = Song()
        dll.ugcc_game_song(g, i, C.byref(s))
        short = dll.ugcc_game_song_text(g, i, TEXT_SHORT).decode('utf-8')
        for d in range(4):
            if not s.has_chart[d]:
                continue
            stem = dll.ugcc_game_song_text(g, i, TEXT_STEM + d).decode('utf-8')
            src = dll.ugcc_game_song_text(g, i, TEXT_CHART + d).decode('utf-8')
            c = dll.ugcc_game_chart_load(g, i, d)
            if not c:
                failed += 1
                print('  FAIL %s %s: %s' % (short, stem, dll.ugcc_last_error().decode()))
                continue
            mine, mycam = image(dll, dll.ugcc_chart_image, c), image(dll, dll.ugcc_chart_camera_image, c)
            dll.ugcc_chart_free(c)
            ref_path = os.path.join(a.data, 'songs', short, stem + '.wch')
            if not os.path.isfile(ref_path):
                missing += 1
                continue
            r = dll.ugcc_chart_load(ref_path.encode('utf-8'))
            ref, refcam = image(dll, dll.ugcc_chart_image, r), image(dll, dll.ugcc_chart_camera_image, r)
            dll.ugcc_chart_free(r)
            mc_mine, mc_ref = mine[0x40:0x44], ref[0x40:0x44]
            if mc_mine != mc_ref:
                # WchHeader.max_chain_ref: the core's all-GREAT simulation vs gcrules.py
                # (a cross-check field, reported apart; see docs/PLAN.md 5)
                mc_diff.append('%s %d vs %d' % (stem, int.from_bytes(mc_mine, 'little'), int.from_bytes(mc_ref, 'little')))
                mine = mine[:0x40] + mc_ref + mine[0x44:]
            if mine != ref:
                # the core ends a sustain that crosses a tempo change at its start tempo, as the game does
                fixed, n_ends = start_tempo_ends(ref)
                if n_ends and mine == fixed:
                    tempo_ends.append('%s (%d)' % (stem, n_ends))
                    ref = fixed
            if mine == ref:
                same += 1
            else:
                diff += 1
                if diff <= 12:
                    o = first_diff(mine, ref)
                    print('  DIFF %s %s: %d vs %d bytes, first at %d (%s)' % (short, stem, len(mine), len(ref), o,
                                                                            where(o, ref)))
            if mycam != refcam:
                cam_diff += 1
                if cam_diff <= 6:
                    print('  CAM DIFF %s %s: %d vs %d bytes, first at %d' % (short, stem, len(mycam), len(refcam),
                                                                           first_diff(mycam, refcam)))
            if len(gz_pool) < a.gz and (len(gz_pool) % 3 == 0 or d == 3):
                gz_pool.append((src, stem))
        music = dll.ugcc_game_song_text(g, i, TEXT_MUSIC)
        au = dll.ugcc_audio_open(music)
        if not au:
            audio_bad += 1
            print('  AUDIO %s: %s' % (short, dll.ugcc_last_error().decode()))
        else:
            ai = AudioInfo()
            dll.ugcc_audio_info(au, C.byref(ai))
            buf = (C.c_float * (4096 * ai.channels))()
            if ai.rate <= 0 or ai.frames <= 0 or dll.ugcc_audio_read(au, buf, 4096) != 4096:
                audio_bad += 1
                print('  AUDIO %s: %d Hz %d ch %d frames, read failed' % (short, ai.rate, ai.channels, ai.frames))
            dll.ugcc_audio_close(au)
        if s.has_jacket:
            im = dll.ugcc_image_load(dll.ugcc_game_song_text(g, i, TEXT_JACKET))
            if not im:
                jacket_bad += 1
                print('  JACKET %s: %s' % (short, dll.ugcc_last_error().decode()))
            else:
                dll.ugcc_image_free(im)
    dll.ugcc_game_close(g)
    print('charts: %d identical to the converters, %d differ, %d failed, %d without a reference; camera: %d differ'
          % (same, diff, failed, missing, cam_diff))
    print('  of them %d with sustains crossing a tempo change ended at their start tempo, as the game does (not as chart2wch.py)%s'
          % (len(tempo_ends), (': ' + ', '.join(tempo_ends)) if tempo_ends else ''))
    print('music: %d failed; jackets: %d failed' % (audio_bad, jacket_bad))
    print('max_chain_ref (core simulation vs gcrules.py, not an error): %d differ%s'
          % (len(mc_diff), (': ' + ', '.join(mc_diff)) if mc_diff else ''))

    # gzip: the same chart through gz_gunzip (stored / fixed / dynamic blocks)
    gz_bad = 0
    tmp = tempfile.mkdtemp(prefix='ugcc_gz_')
    try:
        for k, (src, stem) in enumerate(gz_pool):
            level = (0, 1, 6, 9)[k % 4]
            base = os.path.join(tmp, stem)
            with open(src, 'rb') as f, gzip.open(base + '.dat.gz', 'wb', compresslevel=level) as o:
                o.write(f.read())
            ext = src[:-4] + '_ext.dat'
            if os.path.isfile(ext):
                with open(ext, 'rb') as f, gzip.open(base + '_ext.dat.gz', 'wb', compresslevel=level) as o:
                    o.write(f.read())
            c1, c2 = dll.ugcc_chart_load(src.encode('utf-8')), dll.ugcc_chart_load((base + '.dat.gz').encode('utf-8'))
            if not c1 or not c2:
                gz_bad += 1
                print('  GZ %s level %d: %s' % (stem, level, dll.ugcc_last_error().decode()))
            elif image(dll, dll.ugcc_chart_image, c1) != image(dll, dll.ugcc_chart_image, c2):
                gz_bad += 1
                print('  GZ %s level %d: the images differ' % (stem, level))
            for c in (c1, c2):
                if c:
                    dll.ugcc_chart_free(c)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print('gzip: %d / %d charts read identically' % (len(gz_pool) - gz_bad, len(gz_pool)))
    ok = diff == 0 and failed == 0 and cam_diff == 0 and audio_bad == 0 and jacket_bad == 0 and gz_bad == 0
    print('PASS' if ok else 'FAIL')
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main())
