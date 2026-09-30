/*
 * items.c -- UGCC: the chart items, applied as a play begins (docs/items.md 4;
 * Wai Wai Party's chart loader 0x4feac..0x50300).  EASY TARGET and ONE HAND
 * change the marks' types on a copy of the notes; the judge still takes each
 * mark's window from the chart's own type (the game computes the windows
 * before the conversion: a SLIDE turned HIT keeps the SLIDE's window).  The
 * colours and the hit-effect fields are untouched; AD-LIBs are never changed.
 *
 *   chart type      EASY TARGET          ONE HAND
 *   SLIDE           HIT                  --
 *   SCRATCH, BEAT   HOLD                 --
 *   SLIDE HOLD      HOLD                 --
 *   DUAL HOLD       HOLD                 HOLD
 *   CRITICAL        --                   HIT
 *   DUAL SLIDE      one CRITICAL         one SLIDE (the first arrow)
 */
#include <stdlib.h>
#include <string.h>

#include "chart.h"
#include "item_ids.h"
#include "items.h"

static u8 cls_of(u8 t)
{
	u8 c = 0;
	if (t == WCH_TYPE_SLIDE || t == WCH_TYPE_SLIDE_HOLD) c |= WCH_CLS_DIRECTION;
	if (t == WCH_TYPE_HOLD || t == WCH_TYPE_SCRATCH || t == WCH_TYPE_BEAT || t == WCH_TYPE_SLIDE_HOLD || t == WCH_TYPE_DUAL_HOLD) c |= WCH_CLS_SUSTAINED;
	return c;
}

static void set_type(WchNote* n, u8 type, s16 gfx)
{
	n->type = type;
	n->gfx = gfx;
	n->cls = cls_of(type);
}

bool chart_apply_item(Chart* c, int item)
{
	u32 i;
	WchNote* ex;
	u8* orig;
	if (item != ITEM_EASYTARGET && item != ITEM_ONEHAND) return true;
	if (c->orig_type || c->note_count == 0) return true;          /* once per chart */
	ex = (WchNote*)malloc((size_t)c->note_count * sizeof(WchNote));
	orig = (u8*)malloc(c->note_count);
	if (!ex || !orig) { free(ex); free(orig); return false; }
	memcpy(ex, c->notes, (size_t)c->note_count * sizeof(WchNote));
	for (i = 0; i < c->note_count; i++) {
		WchNote* n = &ex[i];
		bool dual = n->type == WCH_TYPE_SLIDE && n->dual != WCH_DUAL_NONE && n->dual < c->dual_count;
		orig[i] = n->type;
		if (n->flags != 0) continue;                              /* AD-LIBs stay */
		if (item == ITEM_EASYTARGET) {
			switch (n->type) {
			case WCH_TYPE_SLIDE:
				/* a DUAL SLIDE's two HITs merge into one CRITICAL (the pair pass 0x50158..0x502f8) */
				if (dual) { set_type(n, WCH_TYPE_CRITICAL, 32); n->dual = WCH_DUAL_NONE; }
				else set_type(n, WCH_TYPE_HIT, 1);
				break;
			case WCH_TYPE_SCRATCH: case WCH_TYPE_BEAT: case WCH_TYPE_SLIDE_HOLD: case WCH_TYPE_DUAL_HOLD:
				set_type(n, WCH_TYPE_HOLD, 9);
				break;
			default: break;
			}
		} else {
			switch (n->type) {
			case WCH_TYPE_CRITICAL: set_type(n, WCH_TYPE_HIT, 1); break;
			case WCH_TYPE_DUAL_HOLD: set_type(n, WCH_TYPE_HOLD, 9); break;
			case WCH_TYPE_SLIDE: if (dual) n->dual = WCH_DUAL_NONE; break;   /* one arrow: the first */
			default: break;
			}
		}
	}
	free(c->notes_owned);
	c->notes_owned = ex;
	c->notes = ex;
	c->orig_type = orig;
	return true;
}
