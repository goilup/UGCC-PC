/*
 * ugcc_build.c -- build a stage project into a song UGCC-PC plays
 * (docs/stage-project.md; docs/chart-editor.md step E1).
 *
 *   ugcc_build <project folder> [-o <Songs folder>] [--check]
 *   ugcc_build <project folder> --export <game folder> --song <id> -o <folder> [--check]
 *   ugcc_build --import <game folder> --song <id or short name> [--style 1] -o <projects folder>
 *
 * Reads <project>/project.json and the rest, builds every chart, checks it,
 * and writes <Songs>/<name>/ (song.ini, the charts, the music, the jacket).
 * The default Songs folder is UGCC-PC's own (on Windows
 * %USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC\Songs), which the game lists
 * beside the game folder's songs.  --check builds and checks without writing.
 * --export puts the stage in place of a song of a real game (export.h): Wai Wai
 * Party's LayeredFS folder or the arcade's data folder, under -o; --song lists
 * the songs that can be replaced when its id is not one.  --import makes a song of a game into a
 * stage project under -o (importer.h): every chart of the style (1: Wai Wai Party's Active).
 * Exit 0 when it was built (warnings allowed), 1 on any error, 2 on usage.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "../src/export.h"
#include "../src/gamedir.h"
#include "../src/importer.h"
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
	const char* folder = NULL, *game = NULL, *import = NULL, *song_s = NULL;
	int style = 0;
	char songs[1100] = "", made[1100];
	long song = -1;
	bool check = false, ok;
	Project p;
	PjIssues is;
	int i, d;
	for (i = 1; i < argc; i++) {
		if (!strcmp(argv[i], "-o") && i + 1 < argc) snprintf(songs, sizeof songs, "%s", argv[++i]);
		else if (!strcmp(argv[i], "--check")) check = true;
		else if (!strcmp(argv[i], "--export") && i + 1 < argc) game = argv[++i];
		else if (!strcmp(argv[i], "--song") && i + 1 < argc) { song_s = argv[++i]; song = strtol(song_s, NULL, 10); }
		else if (!strcmp(argv[i], "--import") && i + 1 < argc) import = argv[++i];
		else if (!strcmp(argv[i], "--style") && i + 1 < argc) style = atoi(argv[++i]);
		else if (argv[i][0] == '-') { fprintf(stderr, "unknown option %s\n", argv[i]); return 2; }
		else folder = argv[i];
	}
	if (import) {
		/* a game's song made into a stage project */
		GameDir g;
		const char* e;
		u32 k, at = 0xffffffffu;
		ImOptions o = { style, NULL, false };
		if (!songs[0] || !song_s) { fprintf(stderr, "--import needs --song <id or short name> and -o <projects folder>\n"); return 2; }
		if ((e = gamedir_open(import, &g)) != NULL) { fprintf(stderr, "%s: %s\n", import, e); return 1; }
		for (k = 0; k < g.count; k++)
			if ((long)g.songs[k].id == song || !strcmp(g.songs[k].text[GD_TEXT_SHORT], song_s)) { at = k; break; }
		if (at == 0xffffffffu) {
			printf("no song %s in %s; its songs:\n", song_s, import);
			for (k = 0; k < g.count; k++) if (!g.songs[k].text[GD_TEXT_CUSTOM_DIR][0]) printf("  %5u  %-16s %s\n", (unsigned)g.songs[k].id, g.songs[k].text[GD_TEXT_SHORT], g.songs[k].text[GD_TEXT_TITLE]);
			gamedir_close(&g);
			return 2;
		}
		memset(&is, 0, sizeof is);
		ok = im_import(&g, at, &o, songs, made, sizeof made, &is);
		print_issues(&is);
		if (ok) printf("imported \"%s\" as %s\n", g.songs[at].text[GD_TEXT_TITLE], made);
		else printf("not imported: %u errors\n", (unsigned)is.errors);
		pj_issues_free(&is);
		gamedir_close(&g);
		return ok ? 0 : 1;
	}
	if (!folder) {		fprintf(stderr, "usage: ugcc_build <project folder> [-o <Songs folder>] [--check]\n"
		                "       ugcc_build <project folder> --export <game folder> --song <id> -o <folder> [--check]\n"
		                "       ugcc_build --import <game folder> --song <id or short name> [--style 1] -o <projects folder>\n");
		return 2;
	}
	if (game && !songs[0]) { fprintf(stderr, "--export needs -o <folder>\n"); return 2; }
	if (!songs[0] && !default_songs(songs, sizeof songs)) { fprintf(stderr, "no Songs folder: give -o\n"); return 2; }
	memset(&is, 0, sizeof is);
	ok = pj_load(folder, &p, &is);
	if (ok) {
		printf("%s: \"%s\"", folder, p.title ? p.title : "");
		for (d = 0; d < PJ_DIFFS; d++)
			if (p.charts[d].present) printf(", %s %u (%u notes)", pj_diff_names[d], (unsigned)p.charts[d].level, (unsigned)p.charts[d].n);
		printf("\n");
	}
	if (ok && game) {
		GameDir g;
		const char* e = gamedir_open(game, &g);
		ExOptions eo;
		ExResult r;
		u32 k, found = 0;
		if (e) { fprintf(stderr, "%s: %s\n", game, e); pj_free(&p); pj_issues_free(&is); return 1; }
		for (k = 0; k < g.count; k++) if ((long)g.songs[k].id == song) found = 1;
		if (!found) {
			char why[300];
			printf("the songs of %s that can be replaced (--song <id>):\n", game);
			for (k = 0; k < g.count; k++)
				if (ex_song_replaceable(&g, &g.songs[k], why, sizeof why)) printf("  %5u  %s\n", (unsigned)g.songs[k].id, g.songs[k].text[GD_TEXT_TITLE]);
			gamedir_close(&g);
			pj_free(&p);
			pj_issues_free(&is);
			return 2;
		}
		memset(&eo, 0, sizeof eo);
		eo.song_id = (u32)song;
		eo.out_dir = songs;
		eo.check_only = check;
		ok = ex_export(&p, &g, &eo, &r, &is);
		print_issues(&is);
		for (k = 0; k < r.n; k++)
			printf("  %s %s/%s\n", r.v[k].written ? "wrote" : r.v[k].kind == EX_HIT_TRACK ? "(the hit track, not rendered here)" : "would write", r.root, r.v[k].rel);
		printf(ok ? "exported: %u warnings\n" : "not exported: %u errors\n", (unsigned)(ok ? is.warnings : is.errors));
		ex_result_free(&r);
		gamedir_close(&g);
		pj_free(&p);
		pj_issues_free(&is);
		return ok ? 0 : 1;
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
