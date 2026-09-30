#!/usr/bin/env python3
"""test_all_charts_game.py -- build/core_test.exe on every chart of a game folder
(read natively through the core): each autoplayed at 30 / 60 / 144 / 540 fps and
with random frame times must give the same result; it should be PERFECT.

    python tools/test_all_charts_game.py <game folder> [--jobs N]
"""
import argparse
import concurrent.futures as cf
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from test_wwp_reader import load_dll, GameInfo, Song, SLOTS, TEXT_CHART, TEXT_STEM  # noqa: E402
import ctypes as C  # noqa: E402


def run(exe, path, diff):
    r = subprocess.run([exe, path, str(diff)], capture_output=True, text=True)
    return r.returncode, r.stdout + r.stderr


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game')
    ap.add_argument('--jobs', type=int, default=max(1, (os.cpu_count() or 2) - 1))
    ap.add_argument('--exe', default=os.path.join(REPO, 'build', 'core_test.exe'))
    a = ap.parse_args()
    dll = load_dll()
    g = dll.ugcc_game_open(a.game.encode('utf-8'))
    if not g:
        sys.exit(dll.ugcc_last_error().decode())
    info = GameInfo()
    dll.ugcc_game_info(g, C.byref(info))
    jobs = []
    for i in range(info.song_count):
        s = Song()
        dll.ugcc_game_song(g, i, C.byref(s))
        for k in range(SLOTS):
            if s.has_chart[k]:
                jobs.append((dll.ugcc_game_song_text(g, i, TEXT_CHART + k).decode('utf-8'),
                             dll.ugcc_game_song_text(g, i, TEXT_STEM + k).decode('utf-8'), k & 3))
    dll.ugcc_game_close(g)
    agree = perfect = 0
    odd = []
    with cf.ThreadPoolExecutor(a.jobs) as ex:
        futs = {ex.submit(run, a.exe, p, d): stem for p, stem, d in jobs}
        for f in cf.as_completed(futs):
            code, out = f.result()
            stem = futs[f]
            if code == 0 and 'OK: identical at every frame rate' in out:
                agree += 1
            else:
                odd.append((stem, 'DIFFERS / FAILED', out.strip().splitlines()[-1] if out.strip() else ''))
                continue
            m = re.search(r'540 fps\s+total\s+([\d.]+).*MISS\s+(\d+)', out)
            if 'PERFECT' in out.split('540 fps')[1].splitlines()[0]:
                perfect += 1
            else:
                odd.append((stem, 'not PERFECT', m.group(0) if m else ''))
    for stem, what, line in sorted(odd):
        print('  %-28s %s  %s' % (stem, what, line[:110]))
    print('%d charts: %d identical at every frame rate, %d PERFECT on autoplay' % (len(jobs), agree, perfect))
    return 0 if agree == len(jobs) else 1


if __name__ == '__main__':
    sys.exit(main())
