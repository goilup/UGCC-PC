#!/usr/bin/env python3
"""test_bound.py -- GC4MAX's BOUND notes (a fly-in that bounces in) through the core: every chart of a game folder
is loaded with ugcc_game_chart_load and each note's bounce read back (ugcc_chart_notes: bounce_a, bounce_ph).

    python tools/test_bound.py <game folder> [--song yoake --diff 3 --note 142]

The rule (game.decrypted.exe 0x5eb1e0 / 0x5e8f40, docs/stage-project.md "bounces"): a fly-in that is not a SLIDE
HOLD with small >= 1 bounces, its head at pos + fly x (a - |sin(ph x p)|), a = g43 folded at 1 (2 - g43 above it),
ph = asin(a) + small x pi.  This counts the notes that bounce, checks every one has a in [-1, 1] and lands on its
rail point at p = 1, and prints one note (by default yoake EXTRA's note 142, the hop of the real-hardware video:
small 1, g43 2 -> a 0, ph = pi) with where its head is at a few times of its flight.
"""
import argparse
import ctypes as C
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from test_wwp_reader import load_dll, GameInfo  # noqa: E402
from test_stages import Song  # noqa: E402


class ChartInfo(C.Structure):
    _fields_ = [('note_count', C.c_int32), ('dual_count', C.c_int32), ('rail_count', C.c_int32), ('bpm_count', C.c_int32),
                ('last_note_ms', C.c_int32), ('rail_end_ms', C.c_int32), ('end_ms', C.c_int32), ('src_version', C.c_int32),
                ('max_chain_ref', C.c_int32), ('cam_key_count', C.c_int32), ('cam_dist_scale', C.c_float), ('stem', C.c_char * 32)]


class Note(C.Structure):
    _fields_ = [('time_ms', C.c_int32), ('end_ms', C.c_int32), ('type', C.c_int32), ('flags', C.c_int32), ('dual', C.c_int32),
                ('dir_deg', C.c_float), ('theta_deg', C.c_float), ('pos', C.c_float * 3), ('appear_ms', C.c_int32), ('vanish_ms', C.c_int32),
                ('fx_list', C.c_int16), ('fx_clip', C.c_int16), ('fx_dir', C.c_int16), ('spark_list', C.c_int16), ('spark_clip', C.c_int16),
                ('guide', C.c_int16), ('rgba', C.c_uint32), ('fx_rgba', C.c_uint32), ('fly', C.c_float * 3),
                ('fly_from_ms', C.c_int32), ('fly_to_ms', C.c_int32), ('bounce_a', C.c_float), ('bounce_ph', C.c_float),
                ('arrow', C.c_float * 3), ('guide_reach', C.c_float)]


def left(n, now):
    """How much of fly the head is still off its rail point (PlayfieldRenderer / Note.FlyLeft)."""
    if n.fly_to_ms <= n.fly_from_ms or now >= n.fly_to_ms:
        p = 1.0
    elif now <= n.fly_from_ms:
        p = 0.0
    else:
        p = (now - n.fly_from_ms) / (n.fly_to_ms - n.fly_from_ms)
    return n.bounce_a - abs(math.sin(n.bounce_ph * p)) if n.bounce_ph else 1.0 - p


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game')
    ap.add_argument('--song', default='yoake')
    ap.add_argument('--diff', type=int, default=3)
    ap.add_argument('--note', type=int, default=142)
    a = ap.parse_args()
    dll = load_dll()
    P = C.c_void_p
    for name, res, args in (('ugcc_game_song', C.c_int32, [P, C.c_int32, C.POINTER(Song)]),
                            ('ugcc_game_song_text', C.c_char_p, [P, C.c_int32, C.c_int32]),
                            ('ugcc_chart_info', None, [P, C.POINTER(ChartInfo)]),
                            ('ugcc_chart_notes', C.c_int32, [P, C.c_int32, C.c_int32, C.POINTER(Note)]),
                            ('ugcc_struct_size', C.c_int32, [C.c_int32])):
        f = getattr(dll, name)
        f.restype = res
        f.argtypes = args
    for k, s in ((0, ChartInfo), (1, Note)):
        if C.sizeof(s) != dll.ugcc_struct_size(k):
            sys.exit('struct %s: %d here, %d in the core' % (s.__name__, C.sizeof(s), dll.ugcc_struct_size(k)))
    g = dll.ugcc_game_open(a.game.encode('utf-8'))
    if not g:
        sys.exit(dll.ugcc_last_error().decode())
    gi = GameInfo()
    dll.ugcc_game_info(g, C.byref(gi))
    charts = flies = bounce = bad = 0
    with_bounce = set()
    by_a = {}
    shown = None
    for i in range(gi.song_count):
        s = Song()
        dll.ugcc_game_song(g, i, C.byref(s))
        short = dll.ugcc_game_song_text(g, i, 3).decode('utf-8')
        for d in range(4):
            if not s.has_chart[d]:
                continue
            c = dll.ugcc_game_chart_load(g, i, d)
            if not c:
                continue
            charts += 1
            ci = ChartInfo()
            dll.ugcc_chart_info(c, C.byref(ci))
            notes = (Note * max(1, ci.note_count))()
            n = dll.ugcc_chart_notes(c, 0, ci.note_count, notes)
            for k in range(n):
                q = notes[k]
                if q.fly[0] or q.fly[1] or q.fly[2]:
                    flies += 1
                if not q.bounce_ph:
                    continue
                bounce += 1
                with_bounce.add('%s %d' % (short, d))
                by_a[round(q.bounce_a, 3)] = by_a.get(round(q.bounce_a, 3), 0) + 1
                if not (-1.0 <= q.bounce_a <= 1.0) or abs(left(q, q.fly_to_ms)) > 1e-3 or q.type == 10:          # (the game's own sine is a table, within 0.002)
                    bad += 1
                    if bad <= 6:
                        print('  ODD %s %d note %d: type %d, a %g, phase %g, left at its landing %g, flight %d..%d'
                              % (short, d, k, q.type, q.bounce_a, q.bounce_ph, left(q, q.fly_to_ms), q.fly_from_ms, q.fly_to_ms))
                if short == a.song and d == a.diff and k == a.note:
                    shown = Note.from_buffer_copy(q)
            if short == a.song and d == a.diff and shown is None and a.note < n:
                shown = Note.from_buffer_copy(notes[a.note])
            dll.ugcc_chart_free(c)
    dll.ugcc_game_close(g)
    print('%d charts: %d fly-in notes, %d of them bounce (BOUND) in %d charts; %d with a bounce point outside -1..1, '
          'not landing on the rail, or a SLIDE HOLD' % (charts, flies, bounce, len(with_bounce), bad))
    print('bounce points: ' + ', '.join('%g x%d' % (k, v) for k, v in sorted(by_a.items(), key=lambda kv: -kv[1])[:8]))
    if shown is not None:
        q = shown
        print('%s %d note %d at %d ms: fly (%.3f, %.3f, %.3f), flight %d..%d ms, bounce a %.3f, phase %.4f (%s)'
              % (a.song, a.diff, a.note, q.time_ms, q.fly[0], q.fly[1], q.fly[2], q.fly_from_ms, q.fly_to_ms,
                 q.bounce_a, q.bounce_ph, 'pi' if abs(q.bounce_ph - math.pi) < 1e-5 else 'no bounce' if not q.bounce_ph else ''))
        span = q.fly_to_ms - q.fly_from_ms
        for f in (0.0, 0.25, 0.5, 0.75, 1.0):
            now = q.fly_from_ms + int(round(f * span))
            k = left(q, now)
            print('  %6d ms (p %.2f): head at its rail point + (%.3f, %.3f, %.3f)' % (now, f, q.fly[0] * k, q.fly[1] * k, q.fly[2] * k))
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
