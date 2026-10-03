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
#include <dirent.h>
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

#ifndef _WIN32
/* The game data was made on Windows and names its files in whatever case
 * (the arcade's song list asks for ac_hello31337_easy.dat, the file is
 * ac_HELLO31337_easy.dat).  On a case-sensitive file system a path that does
 * not exist as written is resolved component by component against each
 * directory's entries, ignoring ASCII case; the listings are cached (the data
 * does not change while the game runs). */
#include <ctype.h>
#include <stdio.h>
#include <strings.h>

typedef struct { char* dir; char** lower; char** name; u32 n; } CiDir;
#define CI_CACHE 64
static CiDir ci_cache[CI_CACHE];
static u32 ci_next;

static void lower_copy(char* d, const char* s) { while ((*d++ = (char)tolower((unsigned char)*s++)) != 0) {} }

static int ci_cmp(const void* a, const void* b) { return strcmp(*(char* const*)a, *(char* const*)b); }

static const CiDir* ci_list(const char* dir)
{
	u32 i, cap = 0;
	DIR* d;
	struct dirent* e;
	CiDir* c;
	char** tmp;
	for (i = 0; i < CI_CACHE; i++) if (ci_cache[i].dir && !strcmp(ci_cache[i].dir, dir)) return &ci_cache[i];
	d = opendir(dir);
	if (!d) return NULL;
	c = &ci_cache[ci_next++ % CI_CACHE];
	for (i = 0; i < c->n; i++) free(c->lower[i]);          /* the entry this one replaces */
	free(c->lower); free(c->name); free(c->dir);
	memset(c, 0, sizeof *c);
	c->dir = (char*)malloc(strlen(dir) + 1);
	if (c->dir) strcpy(c->dir, dir);
	while ((e = readdir(d)) != NULL) {
		size_t l = strlen(e->d_name);
		char* s;
		if (c->n == cap) {
			cap = cap ? cap * 2 : 64;
			tmp = (char**)realloc(c->lower, cap * sizeof *tmp);
			if (!tmp) break;
			c->lower = tmp;
		}
		/* one block per entry: the lowercased name, then the name itself */
		s = (char*)malloc(2 * l + 2);
		if (!s) break;
		lower_copy(s, e->d_name);
		strcpy(s + l + 1, e->d_name);
		c->lower[c->n++] = s;
	}
	closedir(d);
	if (c->n) qsort(c->lower, c->n, sizeof *c->lower, ci_cmp);
	return c;
}

/* `path` as it is on disk (into out), or false */
static bool ci_resolve(const char* path, char* out, size_t n)
{
	char cur[1100], comp[512], key[512];
	const char* p = path;
	size_t len = 0;
	struct stat st;
	if (stat(path, &st) == 0) {
		if (strlen(path) + 1 > n) return false;
		strcpy(out, path);
		return true;
	}
	if (*p == '/') { cur[len++] = '/'; p++; }
	cur[len] = 0;
	while (*p) {
		const char* s = strchr(p, '/');
		size_t cl = s ? (size_t)(s - p) : strlen(p);
		const CiDir* d;
		char* k = key;
		char** hit;
		if (cl == 0) { p++; continue; }
		if (cl >= sizeof comp || len + cl + 2 > sizeof cur) return false;
		memcpy(comp, p, cl);
		comp[cl] = 0;
		lower_copy(key, comp);
		d = ci_list(len ? cur : ".");
		if (!d) return false;
		hit = d->n ? (char**)bsearch(&k, d->lower, d->n, sizeof *d->lower, ci_cmp) : NULL;
		if (!hit) return false;
		if (len && cur[len - 1] != '/') cur[len++] = '/';
		strcpy(cur + len, *hit + cl + 1);                        /* the entry's own spelling */
		len = strlen(cur);
		p += cl;
		if (*p == '/') p++;
	}
	if (len + 1 > n) return false;
	strcpy(out, cur);
	return true;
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
	char real[1100];
	FILE* f = fopen(path, mode);
	if (!f && ci_resolve(path, real, sizeof real)) f = fopen(real, mode);
	return f;
#endif
}

bool u_remove(const char* path)
{
#ifdef _WIN32
	wchar_t* w = widen(path);
	bool ok;
	if (!w) return false;
	ok = _wremove(w) == 0;
	free(w);
	return ok;
#else
	return remove(path) == 0;
#endif
}

bool u_is_file(const char* path)
{
#ifdef _WIN32
	DWORD a = attrs(path);
	return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
#else
	struct stat st;
	char real[1100];
	return ci_resolve(path, real, sizeof real) && stat(real, &st) == 0 && S_ISREG(st.st_mode);
#endif
}

bool u_is_dir(const char* path)
{
#ifdef _WIN32
	DWORD a = attrs(path);
	return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY);
#else
	struct stat st;
	char real[1100];
	return ci_resolve(path, real, sizeof real) && stat(real, &st) == 0 && S_ISDIR(st.st_mode);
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

bool u_write_all(const char* path, const void* data, size_t n)
{
	char tmp[1100];
	FILE* f;
	bool ok;
	if (strlen(path) + 5 > sizeof tmp) return false;
	strcpy(tmp, path);
	strcat(tmp, ".tmp");
	f = u_fopen(tmp, "wb");
	if (!f) return false;
	ok = fwrite(data, 1, n, f) == n;
	ok = fclose(f) == 0 && ok;
	if (ok) {
#ifdef _WIN32
		wchar_t *wa = widen(tmp), *wb = widen(path);
		ok = wa && wb && MoveFileExW(wa, wb, MOVEFILE_REPLACE_EXISTING);
		free(wa);
		free(wb);
#else
		ok = rename(tmp, path) == 0;
#endif
	}
	if (!ok) {
#ifdef _WIN32
		wchar_t* w = widen(tmp);
		if (w) { DeleteFileW(w); free(w); }
#else
		remove(tmp);
#endif
	}
	return ok;
}

bool u_mkdirs(const char* path)
{
	char p[1100];
	size_t i, l = strlen(path);
	if (l + 1 > sizeof p) return false;
	strcpy(p, path);
	for (i = 0; i < l; i++) if (p[i] == '\\') p[i] = '/';
	while (l > 1 && p[l - 1] == '/') p[--l] = '\0';
	for (i = 1; i <= l; i++) {
		if (p[i] != '/' && p[i] != '\0') continue;
		if (i == 2 && p[1] == ':') continue;                   /* "C:" */
		p[i] = '\0';
		if (!u_is_dir(p)) {
#ifdef _WIN32
			wchar_t* w = widen(p);
			if (w) { CreateDirectoryW(w, NULL); free(w); }
#else
			mkdir(p, 0777);
#endif
		}
		if (i < l) p[i] = '/';
	}
	return u_is_dir(path);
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

bool u_is_abs(const char* p)
{
	if (!p || !p[0]) return false;
	if (p[0] == '/' || p[0] == '\\') return true;
	return ((p[0] >= 'A' && p[0] <= 'Z') || (p[0] >= 'a' && p[0] <= 'z')) && p[1] == ':';
}

bool u_resolve(char* dst, size_t n, const char* dir, const char* path)
{
	size_t l, i;
	if (!u_is_abs(path)) return u_join(dst, n, dir, path);
	l = strlen(path);
	if (l + 1 > n) return false;
	memcpy(dst, path, l + 1);
	for (i = 0; i < l; i++) if (dst[i] == '\\') dst[i] = '/';
	return true;
}

const char* u_basename(const char* path)
{
	const char *a = strrchr(path, '/'), *b = strrchr(path, '\\');
	if (b && (!a || b > a)) a = b;
	return a ? a + 1 : path;
}

bool u_dir_each(const char* dir, void (*fn)(const char* name, bool is_dir, void* ctx), void* ctx)
{
#ifdef _WIN32
	char pat[1100];
	wchar_t* w;
	WIN32_FIND_DATAW fd;
	HANDLE h;
	if (!u_join(pat, sizeof pat, dir, "*")) return false;
	w = widen(pat);
	if (!w) return false;
	h = FindFirstFileW(w, &fd);
	free(w);
	if (h == INVALID_HANDLE_VALUE) return false;
	do {
		char name[1024];
		if (!wcscmp(fd.cFileName, L".") || !wcscmp(fd.cFileName, L"..")) continue;
		if (WideCharToMultiByte(CP_UTF8, 0, fd.cFileName, -1, name, sizeof name, NULL, NULL) <= 0) continue;
		fn(name, (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0, ctx);
	} while (FindNextFileW(h, &fd));
	FindClose(h);
	return true;
#else
	char real[1100];
	DIR* d = opendir(dir);
	if (!d && ci_resolve(dir, real, sizeof real)) d = opendir(real);
	struct dirent* e;
	if (!d) return false;
	while ((e = readdir(d)) != NULL) {
		char p[1100];
		if (!strcmp(e->d_name, ".") || !strcmp(e->d_name, "..")) continue;
		fn(e->d_name, u_join(p, sizeof p, dir, e->d_name) && u_is_dir(p), ctx);
	}
	closedir(d);
	return true;
#endif
}
