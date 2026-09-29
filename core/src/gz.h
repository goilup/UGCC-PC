/*
 * gz.h -- gzip (RFC 1952) / raw deflate (RFC 1951) decoding for the native
 * readers: Wai Wai Party ships its charts as .dat.gz.  Self-contained (no
 * zlib); correctness over speed -- the inputs are charts of a few hundred KB.
 */
#ifndef UGCC_GZ_H
#define UGCC_GZ_H

#include "porttypes.h"

/* True if the bytes start with the gzip magic 1f 8b. */
bool gz_is_gzip(const u8* data, size_t size);

/* Decompress the gzip member in `data` into a new malloc block (*out,
 * *out_size), at most max_out bytes; the trailer's CRC-32 and length are
 * checked.  Returns NULL on success, else a short static reason (*out is
 * then NULL). */
const char* gz_gunzip(const u8* data, size_t size, u8** out, size_t* out_size, size_t max_out);

#endif /* UGCC_GZ_H */
