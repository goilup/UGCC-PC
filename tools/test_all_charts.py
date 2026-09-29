#!/usr/bin/env python3
"""test_all_charts.py -- build/core_test.exe on every chart in data/songs.json:
each chart autoplayed at 30 / 60 / 144 / 540 fps and with random frame times
must give the same result (docs/PLAN.md 2); the result should be PERFECT.

    python tools/test_all_charts.py [--data data] [--exe build/core_test.exe]
"""
import argparse
import json
import os
import re
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--data', default=os.path.join(REPO, 'data'))
    ap.add_argument('--exe', default=os.path.join(REPO, 'build', 'core_test.exe'))
    a = ap.parse_args()
    songs = json.load(open(os.path.join(a.data, 'songs.json'), encoding='utf-8'))['songs']
    n = agree = perfect = 0
    odd = []
    for s in songs:
        for c in s['charts']:
            n += 1
            r = subprocess.run([a.exe, os.path.join(a.data, c['file']), str(c['difficulty'])],
                               capture_output=True, text=True)
            out = r.stdout
            if r.returncode == 0:
                agree += 1
            if 'PERFECT' in out and out.count('PERFECT') >= 5:
                perfect += 1
            else:
                m = re.search(r'30 fps\s+total\s+([\d.]+).*MISS\s+(\d+)', out)
                odd.append('%-14s %-8s %s%s' % (s['short'], c['name'], 'total %s miss %s' % m.groups() if m else out.strip()[-120:],
                                                '' if r.returncode == 0 else '  FRAME-RATE MISMATCH'))
    for o in odd:
        print('  ' + o)
    print('test_all_charts: %d charts, %d identical at every frame rate, %d perfect on autoplay' % (n, agree, perfect))
    return 0 if agree == n else 1


if __name__ == '__main__':
    sys.exit(main())
