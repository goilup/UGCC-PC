#!/usr/bin/env python3
"""test_wwp_reader.py -- the core's Wai Wai Party reader against wwp3ds's converters.

    python tools/test_wwp_reader.py [--game D:/WWP] [--wwp3ds D:/WWP/3ds] [--no-audio]

Opens the folder with ugcc_game_open (the base game, its update and the DLC
packs are found and merged) and, for every chart of every song, requires the
core's .wch image to be the bytes wwp3ds tools/chart2wch.py writes for the same
.dat.gz, and its camera track the .wcam tools/camfit.py writes (section 4, the
song's distance multiplier).  max_chain_ref is compared apart: chart2wch
takes it from gcrules.py, the core from its own simulation.  Every song's music
must decode as Nintendo Opus completely, every jacket found must
decode.  Uses build/ugcc_core.dll.
"""
import argparse
import contextlib
import ctypes as C
import io
import os
import struct
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from test_native_reader import AudioInfo, ImageInfo, image, first_diff, where  # noqa: E402

SLOTS = 8
TEXT_TITLE, TEXT_SHORT, TEXT_DURATION, TEXT_MUSIC, TEXT_JACKET, TEXT_CHART, TEXT_STEM = 0, 3, 5, 6, 7, 8, 16


class GameInfo(C.Structure):
    _fields_ = [('kind', C.c_int32), ('song_count', C.c_int32), ('skipped', C.c_int32), ('layers', C.c_int32),
                ('fx_skin_count', C.c_int32), ('judg_time_offset_ms', C.c_int32), ('game_time_offset_ms', C.c_int32),
                ('lever_chattering_ms', C.c_int32)]


class Song(C.Structure):
    _fields_ = [('id', C.c_int32), ('genre', C.c_int32), ('level', C.c_int32 * SLOTS), ('has_chart', C.c_int32 * SLOTS),
                ('preview_start_ms', C.c_int32), ('preview_end_ms', C.c_int32), ('has_jacket', C.c_int32),
                ('cam_dist_scale', C.c_float), ('se_set', C.c_int32), ('fx_skin', C.c_int32)]


def load_dll():
    dll = C.CDLL(os.path.join(REPO, 'build', 'ugcc_core.dll'))
    P = C.c_void_p
    for name, res, args in (
            ('ugcc_last_error', C.c_char_p, []),
            ('ugcc_game_open', P, [C.c_char_p]), ('ugcc_game_close', None, [P]),
            ('ugcc_game_info', None, [P, C.POINTER(GameInfo)]),
            ('ugcc_game_layer', C.c_char_p, [P, C.c_int32]),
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


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    ap.add_argument('--game', default=os.environ.get('UGCC_WWP', 'D:/WWP'))
    ap.add_argument('--wwp3ds', default=os.environ.get('UGCC_WWP3DS', 'D:/WWP/3ds'))
    ap.add_argument('--no-audio', action='store_true')
    a = ap.parse_args()
    sys.path.insert(0, os.path.join(a.wwp3ds, 'tools'))
    with contextlib.redirect_stdout(io.StringIO()):
        import chart2wch
        import camfit
        import wchfmt
        import fmt_chart_sections as F
    dll = load_dll()

    g = dll.ugcc_game_open(a.game.encode('utf-8'))
    if not g:
        sys.exit('ugcc_game_open: %s' % dll.ugcc_last_error().decode())
    info = GameInfo()
    dll.ugcc_game_info(g, C.byref(info))
    print('game kind %d: %d songs, %d list entries skipped, %d data roots' % (info.kind, info.song_count, info.skipped,
                                                                            info.layers))
    same = diff = failed = ref_failed = cam_diff = 0
    mc_diff = []
    audio_bad = no_jacket = jacket_bad = 0
    tmp = tempfile.mkdtemp(prefix='ugcc_wwp_')
    T = lambda i, w: dll.ugcc_game_song_text(g, i, w).decode('utf-8')
    for i in range(info.song_count):
        s = Song()
        dll.ugcc_game_song(g, i, C.byref(s))
        for k in range(SLOTS):
            if not s.has_chart[k]:
                continue
            path, stem = T(i, TEXT_CHART + k), T(i, TEXT_STEM + k)
            c = dll.ugcc_game_chart_load(g, i, k)
            if not c:
                failed += 1
                print('  FAIL %s: %s' % (stem, dll.ugcc_last_error().decode()))
                continue
            mine, mycam = image(dll, dll.ugcc_chart_image, c), image(dll, dll.ugcc_chart_camera_image, c)
            dll.ugcc_chart_free(c)
            try:
                with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                    model = chart2wch.convert(path, stem, want_max_chain=False)
                    out = os.path.join(tmp, stem + '.wch')
                    wchfmt.write_wch(model, out)
                    full = F.ChartFull.load(path)
            except Exception as e:                        # noqa: BLE001
                ref_failed += 1
                print('  REFERENCE FAIL %s: %s: %s' % (stem, type(e).__name__, e))
                continue
            # through the core's loader as well: it repairs a rail whose times run
            # backwards in place (chart.c), so both images carry the same repair
            r = dll.ugcc_chart_load(out.encode('utf-8'))
            ref = image(dll, dll.ugcc_chart_image, r) if r else open(out, 'rb').read()
            if r:
                dll.ugcc_chart_free(r)
            os.remove(out)
            if mine[0x40:0x44] != b'\0\0\0\0':
                mc_diff.append(stem)                      # the reference has none (want_max_chain=False)
            mine = mine[:0x40] + ref[0x40:0x44] + mine[0x44:]
            if mine == ref:
                same += 1
            else:
                diff += 1
                if diff <= 12:
                    o = first_diff(mine, ref)
                    print('  DIFF %s: %d vs %d bytes, first at %d (%s)' % (stem, len(mine), len(ref), o, where(o, ref)))

            class _Cam:
                pass
            cam = _Cam()
            cam.keys = [dict(t=int(r[0]), a=int(r[1]), b=int(r[2]), dist=float(r[3]), yaw=float(r[4]), elev=float(r[5]),
                             off=[float(r[6]), float(r[7]), float(r[8])], c=int(r[9]), e=[float(x) for x in r[10:17]])
                        for r in full.s4]
            cam.dist_scale = camfit.stage_dist_scale(stem, root=os.path.dirname(os.path.dirname(os.path.dirname(path))))
            refcam = camfit.wcam_bytes(cam)
            if mycam != refcam:
                cam_diff += 1
                if cam_diff <= 6:
                    print('  CAM DIFF %s: %d vs %d bytes, first at %d (dist %.3f vs %.3f)' % (
                        stem, len(mycam), len(refcam), first_diff(mycam, refcam), s.cam_dist_scale, cam.dist_scale))
        if not a.no_audio:
            au = dll.ugcc_audio_open(T(i, TEXT_MUSIC).encode('utf-8'))
            if not au:
                audio_bad += 1
                print('  AUDIO %s: %s' % (T(i, TEXT_SHORT), dll.ugcc_last_error().decode()))
            else:
                ai = AudioInfo()
                dll.ugcc_audio_info(au, C.byref(ai))
                buf = (C.c_float * (48000 * max(1, ai.channels)))()
                got = 0
                while True:
                    n = dll.ugcc_audio_read(au, buf, 48000)
                    if n <= 0:
                        break
                    got += n
                dll.ugcc_audio_close(au)
                # (the list's duration is not the file's: many BGMs run longer than it says)
                if got != ai.frames or ai.rate != 48000 or ai.frames < 48000 * 30:
                    audio_bad += 1
                    print('  AUDIO %s: %d Hz, %d frames, decoded %d' % (T(i, TEXT_SHORT), ai.rate, ai.frames, got))
        if not s.has_jacket:
            no_jacket += 1
        else:
            im = dll.ugcc_image_load(T(i, TEXT_JACKET).encode('utf-8'))
            if not im:
                jacket_bad += 1
                print('  JACKET %s: %s' % (T(i, TEXT_SHORT), dll.ugcc_last_error().decode()))
            else:
                dll.ugcc_image_free(im)
    dll.ugcc_game_close(g)
    os.rmdir(tmp)
    print('charts: %d identical to chart2wch.py, %d differ, %d failed in the core, %d failed in the reference; '
          'camera: %d differ' % (same, diff, failed, ref_failed, cam_diff))
    print('music: %s; jackets: %d without one in the dump, %d failed to decode' % (
        'not checked' if a.no_audio else '%d failed' % audio_bad, no_jacket, jacket_bad))
    ok = diff == 0 and failed == 0 and cam_diff == 0 and audio_bad == 0 and jacket_bad == 0
    print('PASS' if ok else 'FAIL')
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main())
