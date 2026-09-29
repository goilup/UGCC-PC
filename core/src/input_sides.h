#ifndef UGCC_INPUT_SIDES_H
#define UGCC_INPUT_SIDES_H
/*
 * input_sides.h -- the platform-free half of wwp3ds src/input.c (see
 * input_sides.c): the side derivation and the autoplay.
 */
#include "input.h"
#include "chart.h"

/* wwp3ds input.h: buttons (3DS HID bits) + the two sticks -> side[] and the
 * edges against `prev` (NULL = no previous frame).  A 3DS replay record
 * {held_mask, lx, ly, rx, ry} derives exactly as on the console. */
void input_derive_sides(InputFrame* out, u32 held, s16 cpad_x, s16 cpad_y,
                        s16 cstick_x, s16 cstick_y, const InputFrame* prev);

/* The PC's own mapping: per side "a press is held" and "a direction is
 * held (and which)", edges against `prev`. */
void input_sides_from_state(InputFrame* out, const bool held[IN_SIDES], const bool dir_valid[IN_SIDES],
                            const float dir_deg[IN_SIDES], const InputFrame* prev);

/* The autoplay: bind a chart from a judge time on, then per update the
 * sides that play every mark (the judge must be bound to the same chart:
 * the slide directions are its theta). */
void autoplay_begin(const Chart* chart, s32 from_judge_ms);
void autoplay_input(s32 judge_ms, InputFrame* out, const InputFrame* prev);

#endif
