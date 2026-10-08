/*
 * press_and_direction.c -- one button that is a press and a direction at once (Wai Wai Party's
 * button mode: the d-pad, the face buttons) on a HIT with a SLIDE right after it.  The judge
 * (judge.c) gives a side's frame to the first mark that takes it; fed as ONE input the HIT takes the
 * press and its direction goes with it, as in the game.  Fed as two inputs at one time (the press,
 * then the direction: the play used to pass them so) the direction reaches the SLIDE, judged early --
 * the testers' "hit-hit-slide down counts the slide as an early input".  PlaySession feeds them as
 * one (the changes of one millisecond merged); this shows both feedings against the real judge.
 *
 *   press_and_direction <a WAV for the project's music>
 *
 * Exit 1 if the one-input feeding does not judge the SLIDE at its own time.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../include/ugcc_core.h"
#include "../src/ufile.h"

static int write_text(const char* path, const char* text)
{
	FILE* f = fopen(path, "wb");
	if (!f) return 0;
	fputs(text, f);
	fclose(f);
	return 1;
}

/* the play of the built chart: the HITs at 3200 and 3600 ms, the SLIDE (down) at 3700 ms, pressed with
 * the right side's "down" button each time; `split`: the second HIT's press and direction as two inputs */
static int run(UgccChart* c, int split, int32_t* slide_delta, int32_t* slide_at)
{
	UgccInput none, press, both;
	UgccEvent ev[64];
	int32_t t, n, i, judged = 0;
	memset(&none, 0, sizeof none);
	press = none; press.held[1] = 1;
	both = press; both.dir_valid[1] = 1; both.dir_deg[1] = 180.0f;
	if (!ugcc_play_begin(c, 2, 0)) return 0;
	*slide_at = -1;
	for (t = 0; t <= 5000; t += 2) {
		if (t == 3200) ugcc_play_update(t, &both);
		else if (t == 3600 && split) { ugcc_play_update(t, &press); ugcc_play_update(t, &both); }
		else if (t == 3600) ugcc_play_update(t, &both);
		else if (t == 3700) ugcc_play_update(t, &both);
		else if (t == 3240 || t == 3640 || t == 3740) ugcc_play_update(t, &none);
		else ugcc_play_update(t, NULL);
		while ((n = ugcc_play_events(ev, 64)) > 0)
			for (i = 0; i < n; i++)
				if (ev[i].note == 3 && ev[i].kind == 0 && !judged) { judged = 1; *slide_delta = ev[i].delta_ms; *slide_at = t; }
	}
	ugcc_play_end();
	return 1;
}

int main(int argc, char** argv)
{
	char dir[600], path[700], text[1500];
	UgccBuildOptions o;
	UgccBuildResult r;
	UgccChart* c;
	int32_t d1 = 0, a1 = -1, d2 = 0, a2 = -1;
	int fail = 0;
	if (argc < 2) { fprintf(stderr, "usage: press_and_direction <a WAV for the project's music>\n"); return 2; }
	snprintf(dir, sizeof dir, "build/press_and_direction/test.ugcproj");
	u_mkdirs("build/press_and_direction/test.ugcproj/charts");
	snprintf(path, sizeof path, "%s/project.json", dir);
	snprintf(text, sizeof text, "{ \"format\": \"ugcproj 1\", \"title\": \"press and direction\", \"music\": \"%s\", \"offset\": 0, \"bpm\": 150, \"levels\": { \"hard\": 5 } }\n", argv[1]);
	for (char* p = text; *p; p++) if (*p == '\\') *p = '/';
	write_text(path, text);
	snprintf(path, sizeof path, "%s/charts/hard.json", dir);
	/* beat 8 = 3200 ms, 9 = 3600, 9.25 = 3700 at 150 BPM */
	write_text(path, "{ \"notes\": [ { \"beat\": 4, \"type\": \"adlib\" }, { \"beat\": 8, \"type\": \"hit\" }, { \"beat\": 9, \"type\": \"hit\" }, { \"beat\": 9.25, \"type\": \"slide\", \"dir\": \"down\" } ] }\n");
	memset(&o, 0, sizeof o);
	o.link_media = 1;
	o.only_diff = -1;
	o.from_beat = NAN;
	if (!ugcc_project_build(dir, "build/press_and_direction/songs", &o, NULL, &r)) { printf("the test project does not build (%d errors)\n", r.errors); return 1; }
	snprintf(path, sizeof path, "%s/hard.dat", r.folder);
	if (!(c = ugcc_chart_load(path))) { printf("cannot load %s\n", path); return 1; }
	run(c, 1, &d1, &a1);
	run(c, 0, &d2, &a2);
	ugcc_chart_free(c);
	/* note 0 is the AD-LIB, 1 and 2 the HITs, 3 the SLIDE */
	printf("press, then its direction (two inputs): the SLIDE judged at %d ms, %+d ms\n", a1, d1);
	printf("press and direction as one input:       the SLIDE judged at %d ms, %+d ms\n", a2, d2);
	if (a2 != 3700 || d2 != 0) { printf("FAILED: as one input the SLIDE must wait for its own press\n"); fail = 1; }
	else printf("ok: as one input the HIT takes the press with its direction\n");
	return fail;
}
