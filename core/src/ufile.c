/*
 * ufile.c -- implements ufile.h.
 */
#ifdef _WIN32
#ifndef _CRT_SECURE_NO_WARNINGS
#define _CRT_SECURE_NO_WARNINGS
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <sys/stat.h>
#endif
#include <stdlib.h>
#include <string.h>

#include "ufile.h"

#ifdef _WIN32
static wchar_t* widen(const char* s)
{
	int n = MultiByteToWideChar(CP_UTF8, 0, s, -1, NULL, 0);
	wchar_t* w;
	if (n <= 0) return NULL;
	w = (wchar_t*)malloc((size_t)n * sizeof *w);
	if (w && MultiByteToWideChar(CP_UTF8, 0, s, -1, w, n) <= 0) { free(w); w = NULL; }
	return w;
}

static DWORD attrs(const char* path)
{
	wchar_t* w = widen(path);
	DWORD a;
	if (!w) return INVALID_FILE_ATTRIBUTES;
	a = GetFileAttributesW(w);
	free(w);
	return a;
}
#endif

FILE* u_fopen(const char* path, const char* mode)
{
#ifdef _WIN32
	wchar_t *w = widen(path), wm[8];
	FILE* f;
	size_t i;
	if (!w) return NULL;
	for (i = 0; mode[i] && i < 7; i++) wm[i] = (wchar_t)mode[i];
	wm[i] = 0;
	f = _wfopen(w, wm);
	free(w);
	return f;
#else
	return fopen(path, mode);
#endif
}

bool u_is_file(const char* path)
{
#ifdef _WIN32
	DWORD a = attrs(path);
	return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
#else
	struct stat st;
	return stat(path, &st) == 0 && S_ISREG(st.st_mode);
#endif
}

bool u_is_dir(const char* path)
{
#ifdef _WIN32
	DWORD a = attrs(path);
	return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY);
#else
	struct stat st;
	return stat(path, &st) == 0 && S_ISDIR(st.st_mode);
#endif
}

u8* u_read_all(const char* path, size_t* size, size_t max)
{
	FILE* f = u_fopen(path, "rb");
	long end;
	u8* p;
	*size = 0;
	if (!f) return NULL;
	if (fseek(f, 0, SEEK_END) != 0 || (end = ftell(f)) < 0 || (size_t)end > max || fseek(f, 0, SEEK_SET) != 0) {
		fclose(f);
		return NULL;
	}
	p = (u8*)malloc((size_t)end + 1);
	if (!p) { fclose(f); return NULL; }
	if (fread(p, 1, (size_t)end, f) != (size_t)end) { fclose(f); free(p); return NULL; }
	fclose(f);
	p[end] = 0;
	*size = (size_t)end;
	return p;
}

bool u_join(char* dst, size_t n, const char* a, const char* b)
{
	size_t la = strlen(a), lb = strlen(b), i;
	bool sep = la > 0 && a[la - 1] != '/' && a[la - 1] != '\\';
	if (la + (sep ? 1 : 0) + lb + 1 > n) return false;
	memmove(dst, a, la);
	for (i = 0; i < la; i++) if (dst[i] == '\\') dst[i] = '/';
	if (sep) dst[la++] = '/';
	memcpy(dst + la, b, lb + 1);
	return true;
}

const char* u_basename(const char* path)
{
	const char *a = strrchr(path, '/'), *b = strrchr(path, '\\');
	if (b && (!a || b > a)) a = b;
	return a ? a + 1 : path;
}
