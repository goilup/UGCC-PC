/*
 * ugcc_build.c -- build a stage project into a song UGCC-PC plays
 * (docs/stage-project.md; docs/chart-editor.md step E1).
 *
 *   ugcc_build <project folder> [-o <Songs folder>] [--check]
 *
 * Reads <project>/project.json and the rest, builds every chart, checks it,
 * and writes <Songs>/<name>/ (song.ini, the charts, the music, the jacket).
 * The default Songs folder is UGCC-PC's own (on Windows
 * %USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC\Songs), which the game lists
 * beside the game folder's songs.  --check builds and checks without writing.
 * Exit 0 when it was built (warnings allowed), 1 on any error, 2 on usage.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../src/project.h"
#include "../src/stagebuild.h"
#include "../src/ufile.h"

static void print_issues(const PjIssues* is)
{
	static const char* const sev[3] = { "note ", "WARN ", "ERROR" };
	u32 i;
	for (i = 0; i < is->n; i++) {
		const PjIssue* x = &is->v[i];
		char where[96] = "";
		if (x->file[0] && !isnan(x->beat)) snprintf(where, sizeof where, "%s, beat %g: ", x->file, x->beat);
		else if (x->file[0]) snprintf(where, sizeof where, "%s: ", x->file);
		else if (!isnan(x->beat)) snprintf(where, sizeof where, "beat %g: ", x->beat);
		printf("  %s  %s%s\n", sev[x->severity < 3 ? x->severity : 2], where, x->text);
	}
}

static bool default_songs(char* out, size_t n)
{
#ifdef _WIN32
	const char* home = getenv("USERPROFILE");
	if (!home) return false;
	return snprintf(out, n, "%s/AppData/LocalLow/UGCC/UGCC-PC/Songs", home) < (int)n;
#else
	const char* home = getenv("HOME");
	if (!home) return false;
	return snprintf(out, n, "%s/.config/unity3d/UGCC/UGCC-PC/Songs", home) < (int)n;
#endif
}

int main(int argc, char** argv)
{
	const char* folder = NULL;
	char songs[1100] = "", made[1100];
	bool check = false, ok;
	Project p;
	PjIssues is;
	int i, d;
	for (i = 1; i < argc; i++) {
		if (!strcmp(argv[i], "-o") && i + 1 < argc) snprintf(songs, sizeof songs, "%s", argv[++i]);
		else if (!strcmp(argv[i], "--check")) check = true;
		else if (argv[i][0] == '-') { fprintf(stderr, "unknown option %s\n", argv[i]); return 2; }
		else folder = argv[i];
	}
	if (!folder) {
		fprintf(stderr, "usage: ugcc_build <project folder> [-o <Songs folder>] [--check]\n");
		return 2;
	}
	if (!songs[0] && !default_songs(songs, sizeof songs)) { fprintf(stderr, "no Songs folder: give -o\n"); return 2; }
	memset(&is, 0, sizeof is);
	ok = pj_load(folder, &p, &is);
	if (ok) {
		printf("%s: \"%s\"", folder, p.title ? p.title : "");
		for (d = 0; d < PJ_DIFFS; d++)
			if (p.charts[d].present) printf(", %s %u (%u notes)", pj_diff_names[d], (unsigned)p.charts[d].level, (unsigned)p.charts[d].n);
		printf("\n");
	}
	if (ok) {
		SbOptions opt;
		memset(&opt, 0, sizeof opt);
		opt.check_only = check;
		opt.only_diff = -1;
		opt.from_beat = NAN;
		ok = sb_write_song(&p, songs, &opt, made, sizeof made, &is);
	}
	print_issues(&is);
	if (ok && !check) printf("built %s (%u warnings)\n", made, (unsigned)is.warnings);
	else if (ok) printf("checked: no errors, %u warnings\n", (unsigned)is.warnings);
	else printf("not built: %u errors, %u warnings\n", (unsigned)is.errors, (unsigned)is.warnings);
	pj_free(&p);
	pj_issues_free(&is);
	return ok ? 0 : 1;
}
