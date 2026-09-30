/*
 * items.h -- UGCC: the chart items (EASY TARGET, ONE HAND), applied to a chart
 * as a play begins.  items.c.
 */
#ifndef UGCC_ITEMS_H
#define UGCC_ITEMS_H

#include "porttypes.h"

struct Chart;

/* Convert the chart's marks for `item` (boot/item.dat id); anything but EASY
 * TARGET / ONE HAND leaves it as it is.  Once per chart.  False: out of memory. */
bool chart_apply_item(struct Chart* c, int item);

#endif /* UGCC_ITEMS_H */
