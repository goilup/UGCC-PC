/*
 * importer.h -- a song of a game's folder made into a stage project
 * (docs/stage-project.md, "Importing a game's song"), so an official stage
 * can be opened in the stage editor, played with, and changed.
 *
 * Everything the game's charts hold that the project can say is said in
 * its terms -- notes in beats (a slide's direction as the game shows it on
 * screen), the course as its points, the camera as its keys, the way, fog,
 * background, screen effects and particles as the stage's cues -- and what
 * it cannot (the scene's keyed objects, a note's own effect ids, the timing
 * lists) is kept as the game has it, so the project builds back to the same
 * chart (tests/import_roundtrip.c proves it).  A difficulty whose course,
 * camera or stage differs from the others' gets <file>.<diff>.json of its
 * own.  The music, the hit tracks and the models stay in the game's folder:
 * the project names them where they are.
 */
#ifndef UGCC_IMPORTER_H
#define UGCC_IMPORTER_H

#include "gamedir.h"
#include "project.h"

typedef struct {
	int         style;          /* 0 Standard (the arcade's only), 1 Active (Wai Wai Party's) */
	const char* name;           /* the project folder's name without .ugcproj (NULL: the song's short name) */
	bool        replace;        /* over a project of that name (else " 2", " 3" ... after it) */
} ImOptions;

/* Song `index` of `g` (gamedir_open's list) as <projects_dir>/<name>.ugcproj; the folder made
 * goes to out.  False on an error (the reasons in `is`); notes and warnings say what was not
 * kept exactly. */
bool im_import(const GameDir* g, u32 index, const ImOptions* o, const char* projects_dir, char* out, size_t out_n, PjIssues* is);

#endif /* UGCC_IMPORTER_H */
