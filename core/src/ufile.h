/*
 * ufile.h -- file access for the native readers: UTF-8 paths on every
 * platform (Windows goes through the wide API), whole-file reads, existence
 * tests and path joining.
 */
#ifndef UGCC_UFILE_H
#define UGCC_UFILE_H

#include <stdio.h>
#include "porttypes.h"

FILE* u_fopen(const char* utf8_path, const char* mode);
bool  u_is_file(const char* utf8_path);
bool  u_remove(const char* utf8_path);     /* a file deleted; false if it could not be */
bool  u_is_dir(const char* utf8_path);

/* The whole file in a new malloc block (+1 zero byte past the end, not
 * counted), at most `max` bytes.  NULL on failure. */
u8*   u_read_all(const char* utf8_path, size_t* size, size_t max);

/* Write `n` bytes as the whole file (replacing it): to <path>.tmp first, then
 * renamed over it, so a failed write leaves the old file.  False on failure. */
bool  u_write_all(const char* utf8_path, const void* data, size_t n);

/* Make a folder and any missing folders above it.  True if it exists after. */
bool  u_mkdirs(const char* utf8_path);

/* dst = a "/" b (either separator accepted in a; the result uses "/").
 * False if it does not fit. */
bool  u_join(char* dst, size_t n, const char* a, const char* b);

/* Call fn(name, is_dir, ctx) for each entry of `dir` (not . and ..), names in
 * UTF-8.  False if the directory cannot be read. */
bool u_dir_each(const char* dir, void (*fn)(const char* name, bool is_dir, void* ctx), void* ctx);

/* True for an absolute path ("/x", "\x", "C:/x"). */
bool u_is_abs(const char* utf8_path);

/* `path` as it is when absolute, else dir "/" path (u_join).  For files a
 * project or a song folder names, which the stage editor may give whole. */
bool u_resolve(char* dst, size_t n, const char* dir, const char* path);

/* The file name part of a path (after the last / or \). */
const char* u_basename(const char* path);

#endif /* UGCC_UFILE_H */
