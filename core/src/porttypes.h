/*
 * porttypes.h -- implements PLAN.md section 8 (the "portable" rule for
 * formats/config/chart/judge/score): the fixed-width integer names libctru
 * gives the 3DS side (u8/u16/u32/u64, s8/s16/s32/s64, from <3ds/types.h>),
 * defined from <stdint.h> when a module is compiled on the PC (clang x86-64,
 * unit tests against tools/gcrules.py, tools/wchdump.c).
 *
 * Rule: a portable header includes THIS file and never <3ds.h>.  On the 3DS
 * (-D__3DS__, Makefile.skeleton CFLAGS) it is exactly libctru's types.h, so a
 * .c that also includes <3ds.h> sees one definition of every name.
 *
 * WWP_STATIC_ASSERT expands to C11 _Static_assert on every compiler in use
 * (arm-none-eabi-gcc 16, clang 22, both default to gnu17); the fallback keeps
 * a strict -std=c99 build compiling with the same checks.
 */
#ifndef WWP_PORTTYPES_H
#define WWP_PORTTYPES_H

#ifdef __3DS__
#include <3ds/types.h>
#else
#include <stdint.h>
#include <stddef.h>
#include <stdbool.h>
typedef uint8_t  u8;
typedef uint16_t u16;
typedef uint32_t u32;
typedef uint64_t u64;
typedef int8_t   s8;
typedef int16_t  s16;
typedef int32_t  s32;
typedef int64_t  s64;
/* The two citro handle types the 3DS-facing headers (sys, dbg, render,
 * result) name in prototypes, so those headers syntax-check on the PC too.
 * Same tags as c3d/renderqueue.h:4 and c2d/text.h:9-10. */
typedef struct C3D_RenderTarget_tag C3D_RenderTarget;
typedef struct C2D_TextBuf_s* C2D_TextBuf;
#endif

#if defined(__STDC_VERSION__) && __STDC_VERSION__ >= 201112L
#define WWP_STATIC_ASSERT(cond, msg) _Static_assert(cond, msg)
#else
/* strict -std=c99: a negative array size is the classic compile-time check */
#define WWP_STATIC_ASSERT_CAT2(a, b) a##b
#define WWP_STATIC_ASSERT_CAT(a, b) WWP_STATIC_ASSERT_CAT2(a, b)
#define WWP_STATIC_ASSERT(cond, msg) \
	typedef char WWP_STATIC_ASSERT_CAT(wwp_static_assert_, __LINE__)[(cond) ? 1 : -1]
#endif

#endif /* WWP_PORTTYPES_H */
