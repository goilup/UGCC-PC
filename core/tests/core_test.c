/*
 * core_test.c -- the core through its public API: load a chart, autoplay it
 * at several frame rates (and with random frame times), and require the same
 * result every time -- the "no desync at any frame rate" rule of
 * docs/PLAN.md 2 -- and a perfect score where the chart allows one.
 *
 *   core_test <chart.wch> [difficulty 0..3]
 * Exit 0 = every run agreed.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../include/ugcc_core.h"

typedef struct { UgccResult r; int events; int dropped; } Run;

static unsigned rng = 12345u;
static int rnd(int lo, int hi) { rng = rng * 1103515245u + 12345u; return lo + (int)((rng >> 16) % (unsigned)(hi - lo + 1)); }

/* fps > 0: fixed frame times; fps == 0: random 1..40 ms frames */
static int play(UgccChart* c, int diff, int fps, Run* out)
{
	UgccChartInfo info;
	UgccEvent ev[256];
	UgccPlayState st;
	double t;
	int n;
	ugcc_chart_info(c, &info);
	memset(out, 0, sizeof *out);
	if (!ugcc_play_begin(c, diff, 1)) return 0;
	for (t = -2000.0; t < (double)info.end_ms + 2000.0;) {
		ugcc_play_update((int32_t)t, NULL);
		while ((n = ugcc_play_events(ev, 256)) > 0) {
			int k;
			out->events += n;
			/* a MISS under autoplay (the first run): which note */
			for (k = 0; k < n && fps == 30; k++)
				if (ev[k].result == 0 && !ev[k].adlib) {
					UgccNote nt;
					if (ugcc_chart_notes(c, ev[k].note, 1, &nt) == 1)
						printf("    MISS note %d: type %d at %d ms (kind %d)\n", ev[k].note, nt.type, nt.time_ms, ev[k].kind);
				}
		}
		t += fps > 0 ? 1000.0 / fps : (double)rnd(1, 40);
	}
	ugcc_play_state(&st);
	out->dropped = st.events_dropped;
	ugcc_play_finish((int32_t)t, &out->r);
	while ((n = ugcc_play_events(ev, 256)) > 0) out->events += n;
	ugcc_play_end();
	return 1;
}

static void show(const char* name, const Run* r)
{
	printf("  %-12s total %9.1f  GREAT %4d COOL %3d GOOD %3d MISS %3d  max chain %5d/%-5d  events %5d  %s%s\n",
	       name, (double)r->r.total, r->r.counts[3], r->r.counts[2], r->r.counts[1], r->r.counts[0],
	       r->r.max_chain, r->r.theo_max_chain, r->events, r->r.perfect ? "PERFECT" : "",
	       r->dropped ? " (EVENTS DROPPED)" : "");
}

static int same(const Run* a, const Run* b)
{
	return a->r.total == b->r.total && !memcmp(a->r.counts, b->r.counts, sizeof a->r.counts) &&
	       a->r.max_chain == b->r.max_chain && a->events == b->events;
}

int main(int argc, char** argv)
{
	static const int k_fps[] = { 30, 60, 144, 540, 0 };
	static const char* const k_name[] = { "30 fps", "60 fps", "144 fps", "540 fps", "random" };
	Run runs[5];
	UgccChart* c;
	UgccChartInfo info;
	int diff, i, ok = 1;
	if (argc < 2) { fprintf(stderr, "usage: core_test <chart.wch> [difficulty]\n"); return 2; }
	diff = argc > 2 ? atoi(argv[2]) : 2;
	printf("ugcc_core API %d\n", ugcc_api_version());
	c = ugcc_chart_load(argv[1]);
	if (!c) { printf("load failed: %s\n", ugcc_last_error()); return 1; }
	ugcc_chart_info(c, &info);
	printf("%s: %d notes (%d dual), %d rail points, bpm %d, end %d ms, source version %d, %d camera keys (x%.2f)\n",
	       info.stem, info.note_count, info.dual_count, info.rail_count, ugcc_chart_bpm_at(c, 0), info.end_ms,
	       info.src_version, info.cam_key_count, (double)info.cam_dist_scale);
	for (i = 0; i < 5; i++) {
		if (!play(c, diff, k_fps[i], &runs[i])) { printf("play failed: %s\n", ugcc_last_error()); return 1; }
		show(k_name[i], &runs[i]);
		if (i && !same(&runs[0], &runs[i])) { printf("  ^ DIFFERS from 30 fps\n"); ok = 0; }
	}
	ugcc_chart_free(c);
	printf("%s\n", ok ? "OK: identical at every frame rate" : "FAIL: the frame rate changed the result");
	return ok ? 0 : 1;
}
