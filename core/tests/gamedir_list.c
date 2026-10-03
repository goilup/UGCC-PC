/*
 * gamedir_list.c -- what UGCC-PC reads of a game folder (gamedir.h): every song it lists, with the
 * files it found for it, then the notes (the list entries left out and why).  For a modded
 * folder's report ("my song is not in the list"), and to compare two builds of the reader.
 *
 *   gamedir_list <game folder> [--brief]
 *
 * --brief: the counts and the notes only.  Exit 1 if the folder does not open.
 */
#include <stdio.h>
#include <string.h>

#include "../src/gamedir.h"

int main(int argc, char** argv)
{
	GameDir g;
	const char* e;
	u32 i, k;
	bool brief = argc > 2 && !strcmp(argv[2], "--brief");
	if (argc < 2) { fprintf(stderr, "usage: gamedir_list <game folder> [--brief]\n"); return 2; }
	if ((e = gamedir_open(argv[1], &g)) != NULL) { printf("%s: %s\n", argv[1], e); return 1; }
	printf("%s: %s, %u songs, %u list entries left out, %u data roots\n", argv[1],
	       g.kind == GD_ARCADE ? "the arcade" : g.kind == GD_WWP ? "Wai Wai Party" : "?", g.count, g.skipped, g.root_count);
	if (!brief)
		for (i = 0; i < g.count; i++) {
			const GdSong* s = &g.songs[i];
			printf("%u\t%s\t%s\tgenre %u\tmusic %s\tjacket %s", s->id, s->text[GD_TEXT_SHORT], s->text[GD_TEXT_TITLE], s->genre,
			       s->text[GD_TEXT_MUSIC_PATH], s->text[GD_TEXT_JACKET_PATH]);
			for (k = 0; k < GD_SLOTS; k++) if (s->has_chart[k]) printf("\t%u:%u %s", k, s->level[k], s->text[GD_TEXT_CHART_PATH + k]);
			printf("\n");
		}
	for (i = 0; i < g.note_count; i++) printf("note: %s\n", g.notes[i]);
	gamedir_close(&g);
	return 0;
}
