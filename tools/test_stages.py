#!/usr/bin/env python3
"""test_stages.py -- every stage of a game folder through the core: the scene
reads, its models (.tumo) read, and it evaluates at a few times.

    python tools/test_stages.py <game folder> [--limit N]
"""
import argparse
import ctypes as C
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from test_wwp_reader import load_dll, GameInfo, SLOTS  # noqa: E402


class Song(C.Structure):
    _fields_ = [('id', C.c_int32), ('genre', C.c_int32), ('level', C.c_int32 * SLOTS), ('has_chart', C.c_int32 * SLOTS),
                ('pv0', C.c_int32), ('pv1', C.c_int32), ('has_jacket', C.c_int32), ('dist', C.c_float), ('se_set', C.c_int32), ('fx_skin', C.c_int32)]


class StageInfo(C.Structure):
    _fields_ = [('object_count', C.c_int32), ('model_count', C.c_int32), ('models_loaded', C.c_int32), ('end_s', C.c_float)]


class Item(C.Structure):
    _fields_ = [('model', C.c_int32), ('wire', C.c_int32), ('m', C.c_float * 16), ('rgba', C.c_float * 4)]


class Env(C.Structure):
    _fields_ = [('has_bg', C.c_int32), ('bg', C.c_float * 16), ('bg_grid', C.c_int32), ('bg_mid', C.c_float * 20), ('fog_on', C.c_int32), ('fog_density', C.c_float),
                ('fog_rgba', C.c_float * 4), ('pulse', C.c_float), ('wbf', C.c_int32), ('wbt', C.c_int32), ('waf', C.c_int32),
                ('wat', C.c_int32), ('wa_rgba', C.c_float * 4), ('wb_rgba', C.c_float * 4), ('a0', C.c_float), ('a1', C.c_float),
                ('a2', C.c_float), ('fx_kind', C.c_int32), ('fx_rgba', C.c_float * 4), ('beat_ms', C.c_float),
                ('beat_phase', C.c_float), ('fx_rail_from', C.c_int32), ('fx_rail_to', C.c_int32)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game')
    ap.add_argument('--limit', type=int, default=0)
    a = ap.parse_args()
    dll = load_dll()
    P = C.c_void_p
    for name, res, args in (('ugcc_game_song', C.c_int32, [P, C.c_int32, C.POINTER(Song)]),
                            ('ugcc_stage_load', P, [P, P]), ('ugcc_stage_free', None, [P]),
                            ('ugcc_stage_info', None, [P, C.POINTER(StageInfo)]),
                            ('ugcc_stage_eval', C.c_int32, [P, C.c_int32, C.POINTER(Item), C.c_int32]),
                            ('ugcc_stage_env', None, [P, C.c_int32, C.POINTER(Env)]),
                            ('ugcc_stage_spawners', C.c_int32, [P, C.c_void_p, C.c_int32]),
                            ('ugcc_struct_size', C.c_int32, [C.c_int32])):
        f = getattr(dll, name)
        f.restype = res
        f.argtypes = args
    for i, s in enumerate((StageInfo, None, Item, Env)):
        if s is not None and C.sizeof(s) != dll.ugcc_struct_size(14 + i):
            sys.exit('struct %s: %d here, %d in the core' % (s.__name__, C.sizeof(s), dll.ugcc_struct_size(14 + i)))
    g = dll.ugcc_game_open(a.game.encode('utf-8'))
    if not g:
        sys.exit(dll.ugcc_last_error().decode())
    gi = GameInfo()
    dll.ugcc_game_info(g, C.byref(gi))
    loaded = failed = objs = models = models_ok = 0
    items_max = 0
    missing = {}
    fog = bg = 0
    fx_seen = set()
    spawners = with_spawners = 0
    buf = (Item * 65536)()
    n = gi.song_count if not a.limit else min(a.limit, gi.song_count)
    for i in range(n):
        s = Song()
        dll.ugcc_game_song(g, i, C.byref(s))
        k = next((k for k in (3, 2, 1, 0) if s.has_chart[k]), None)
        if k is None:
            continue
        c = dll.ugcc_game_chart_load(g, i, k)
        st = dll.ugcc_stage_load(g, c)
        if not st:
            failed += 1
            print('  FAIL %s: %s' % (dll.ugcc_game_song_text(g, i, 3).decode(), dll.ugcc_last_error().decode()))
            dll.ugcc_chart_free(c)
            continue
        inf = StageInfo()
        dll.ugcc_stage_info(st, C.byref(inf))
        loaded += 1
        objs += inf.object_count
        models += inf.model_count
        models_ok += inf.models_loaded
        if inf.models_loaded < inf.model_count:
            missing[dll.ugcc_game_song_text(g, i, 3).decode()] = inf.model_count - inf.models_loaded
        for t in (5000, 30000, 60000):
            cnt = dll.ugcc_stage_eval(st, t, buf, 65536)
            items_max = max(items_max, cnt)
            e = Env()
            dll.ugcc_stage_env(st, t, C.byref(e))
            fog += e.fog_on
            bg += e.has_bg
            if e.fx_kind: fx_seen.add(e.fx_kind)
        if i < 3:
            e = Env()
            dll.ugcc_stage_env(st, 30000, C.byref(e))
            cnt = dll.ugcc_stage_eval(st, 30000, buf, 65536)
            print('  %s: %d objects, %d / %d models; at 30 s %d drawn, bg %s, fog %s %.4f, pulse %.2f, way ahead %d..%d behind %d..%d' % (
                dll.ugcc_game_song_text(g, i, 3).decode(), inf.object_count, inf.models_loaded, inf.model_count, cnt,
                [round(x, 2) for x in e.bg[0:4]] if e.has_bg else '-', e.fog_on, e.fog_density, e.pulse, e.waf, e.wat, e.wbf, e.wbt))
        ns = dll.ugcc_stage_spawners(st, None, 0)
        spawners += ns
        with_spawners += 1 if ns else 0
        dll.ugcc_stage_free(st)
        dll.ugcc_chart_free(c)
    print('%d stages read, %d failed; %d objects; models %d / %d read; up to %d drawn at once; fog in %d, background in %d of %d samples'
          % (loaded, failed, objs, models_ok, models, items_max, fog, bg, 3 * loaded))
    print('section 5: %d spawner records in %d stages; section 6: screen effect kinds seen at the samples %s' % (spawners, with_spawners, sorted(fx_seen)))
    if missing:
        print('songs with unread models:', dict(list(missing.items())[:20]), '...' if len(missing) > 20 else '')
    return 0 if failed == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
