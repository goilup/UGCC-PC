/*
 * json.c -- implements json.h.
 */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "json.h"

#define JS_MAX_DEPTH 64

typedef struct {
	const char* s;
	size_t      n, p;
	u32         line;
	size_t      line_at;      /* where the current line starts */
	const char* why;
	u32         why_line, why_col;
} P;

static bool fail(P* p, const char* why)
{
	if (!p->why) {
		p->why = why;
		p->why_line = p->line;
		p->why_col = (u32)(p->p - p->line_at) + 1;
	}
	return false;
}

/* blanks and comments */
static void skip(P* p)
{
	while (p->p < p->n) {
		char c = p->s[p->p];
		if (c == '\n') { p->p++; p->line++; p->line_at = p->p; }
		else if (c == ' ' || c == '\t' || c == '\r') p->p++;
		else if (c == '/' && p->p + 1 < p->n && p->s[p->p + 1] == '/') {
			while (p->p < p->n && p->s[p->p] != '\n') p->p++;
		} else if (c == '/' && p->p + 1 < p->n && p->s[p->p + 1] == '*') {
			p->p += 2;
			while (p->p < p->n && !(p->s[p->p] == '*' && p->p + 1 < p->n && p->s[p->p + 1] == '/')) {
				if (p->s[p->p] == '\n') { p->line++; p->line_at = p->p + 1; }
				p->p++;
			}
			p->p = p->p + 2 <= p->n ? p->p + 2 : p->n;
		} else break;
	}
}

static bool lit(P* p, const char* w)
{
	size_t l = strlen(w);
	if (p->p + l > p->n || memcmp(p->s + p->p, w, l)) return false;
	p->p += l;
	return true;
}

/* a growing byte buffer */
typedef struct { char* b; size_t n, cap; bool oom; } Buf;

static void put(Buf* b, char c)
{
	if (b->oom) return;
	if (b->n + 1 >= b->cap) {
		size_t cap = b->cap ? b->cap * 2 : 32;
		char* nb = (char*)realloc(b->b, cap);
		if (!nb) { b->oom = true; return; }
		b->b = nb;
		b->cap = cap;
	}
	b->b[b->n++] = c;
}

static void put_utf8(Buf* b, u32 cp)
{
	if (cp < 0x80) put(b, (char)cp);
	else if (cp < 0x800) { put(b, (char)(0xc0 | (cp >> 6))); put(b, (char)(0x80 | (cp & 0x3f))); }
	else if (cp < 0x10000) { put(b, (char)(0xe0 | (cp >> 12))); put(b, (char)(0x80 | ((cp >> 6) & 0x3f))); put(b, (char)(0x80 | (cp & 0x3f))); }
	else { put(b, (char)(0xf0 | (cp >> 18))); put(b, (char)(0x80 | ((cp >> 12) & 0x3f))); put(b, (char)(0x80 | ((cp >> 6) & 0x3f))); put(b, (char)(0x80 | (cp & 0x3f))); }
}

static bool hex4(P* p, u32* out)
{
	u32 v = 0, i;
	if (p->p + 4 > p->n) return false;
	for (i = 0; i < 4; i++) {
		char c = p->s[p->p + i];
		v <<= 4;
		if (c >= '0' && c <= '9') v |= (u32)(c - '0');
		else if (c >= 'a' && c <= 'f') v |= (u32)(c - 'a' + 10);
		else if (c >= 'A' && c <= 'F') v |= (u32)(c - 'A' + 10);
		else return false;
	}
	p->p += 4;
	*out = v;
	return true;
}

/* at the opening quote */
static char* string(P* p)
{
	Buf b = { 0 };
	p->p++;
	for (;;) {
		char c;
		if (p->p >= p->n) { fail(p, "a string runs to the end of the file"); free(b.b); return NULL; }
		c = p->s[p->p++];
		if (c == '"') break;
		if (c == '\n') { fail(p, "a string runs past the end of its line"); free(b.b); return NULL; }
		if (c != '\\') { put(&b, c); continue; }
		if (p->p >= p->n) { fail(p, "a string runs to the end of the file"); free(b.b); return NULL; }
		c = p->s[p->p++];
		switch (c) {
		case '"': case '\\': case '/': put(&b, c); break;
		case 'b': put(&b, '\b'); break;
		case 'f': put(&b, '\f'); break;
		case 'n': put(&b, '\n'); break;
		case 'r': put(&b, '\r'); break;
		case 't': put(&b, '\t'); break;
		case 'u': {
			u32 cp, lo;
			if (!hex4(p, &cp)) { fail(p, "a \\u escape needs four hex digits"); free(b.b); return NULL; }
			if (cp >= 0xd800 && cp < 0xdc00 && p->p + 6 <= p->n && p->s[p->p] == '\\' && p->s[p->p + 1] == 'u') {
				size_t at = p->p;
				p->p += 2;
				if (hex4(p, &lo) && lo >= 0xdc00 && lo < 0xe000) cp = 0x10000 + ((cp - 0xd800) << 10) + (lo - 0xdc00);
				else p->p = at;
			}
			put_utf8(&b, cp);
			break;
		}
		default:
			fail(p, "an unknown escape in a string");
			free(b.b);
			return NULL;
		}
	}
	put(&b, '\0');
	if (b.oom) { fail(p, "out of memory"); free(b.b); return NULL; }
	return b.b;
}

/* -?digits(.digits)?([eE][+-]?digits)?, read digit by digit (no locale) */
static bool number(P* p, double* out)
{
	double v = 0.0, frac = 0.0, scale = 1.0;
	bool neg = false, any = false;
	int ex = 0, exsign = 1;
	if (p->p < p->n && (p->s[p->p] == '-' || p->s[p->p] == '+')) neg = p->s[p->p++] == '-';
	while (p->p < p->n && p->s[p->p] >= '0' && p->s[p->p] <= '9') { v = v * 10.0 + (p->s[p->p++] - '0'); any = true; }
	if (p->p < p->n && p->s[p->p] == '.') {
		p->p++;
		while (p->p < p->n && p->s[p->p] >= '0' && p->s[p->p] <= '9') { scale *= 10.0; frac = frac * 10.0 + (p->s[p->p++] - '0'); any = true; }
	}
	if (!any) return fail(p, "a number has no digits");
	v += frac / scale;
	if (p->p < p->n && (p->s[p->p] == 'e' || p->s[p->p] == 'E')) {
		bool exd = false;
		p->p++;
		if (p->p < p->n && (p->s[p->p] == '-' || p->s[p->p] == '+')) exsign = p->s[p->p++] == '-' ? -1 : 1;
		while (p->p < p->n && p->s[p->p] >= '0' && p->s[p->p] <= '9') { if (ex < 400) ex = ex * 10 + (p->s[p->p] - '0'); p->p++; exd = true; }
		if (!exd) return fail(p, "a number's exponent has no digits");
		v *= pow(10.0, (double)(ex * exsign));
	}
	*out = neg ? -v : v;
	return true;
}

static bool value(P* p, Js* v, u32 depth);

static bool add_item(P* p, Js* v, u32* cap, char* key)
{
	if (v->n == *cap) {
		u32 nc = *cap ? *cap * 2 : 8;
		Js* ni = (Js*)realloc(v->items, nc * sizeof *ni);
		if (!ni) { free(key); return fail(p, "out of memory"); }
		v->items = ni;
		if (v->kind == JS_OBJ) {
			char** nk = (char**)realloc(v->keys, nc * sizeof *nk);
			if (!nk) { free(key); return fail(p, "out of memory"); }
			v->keys = nk;
		}
		*cap = nc;
	}
	memset(&v->items[v->n], 0, sizeof *v->items);
	if (v->kind == JS_OBJ) v->keys[v->n] = key;
	v->n++;
	return true;
}

/* [ ... ] or { ... }, at the opening bracket */
static bool container(P* p, Js* v, u32 depth)
{
	bool obj = p->s[p->p] == '{';
	char close = obj ? '}' : ']';
	u32 cap = 0;
	v->kind = obj ? JS_OBJ : JS_ARR;
	if (depth >= JS_MAX_DEPTH) return fail(p, "nested too deep");
	p->p++;
	for (;;) {
		char* key = NULL;
		skip(p);
		if (p->p >= p->n) return fail(p, obj ? "an object runs to the end of the file" : "an array runs to the end of the file");
		if (p->s[p->p] == close) { p->p++; return true; }
		if (obj) {
			if (p->s[p->p] != '"') return fail(p, "expected a \"key\"");
			key = string(p);
			if (!key) return false;
			skip(p);
			if (p->p >= p->n || p->s[p->p] != ':') { free(key); return fail(p, "expected : after a key"); }
			p->p++;
		}
		if (!add_item(p, v, &cap, key)) return false;
		if (!value(p, &v->items[v->n - 1], depth + 1)) return false;
		skip(p);
		if (p->p < p->n && p->s[p->p] == ',') { p->p++; continue; }
		if (p->p < p->n && p->s[p->p] == close) { p->p++; return true; }
		return fail(p, obj ? "expected , or } in an object" : "expected , or ] in an array");
	}
}

static bool value(P* p, Js* v, u32 depth)
{
	char c;
	skip(p);
	v->line = p->line;
	if (p->p >= p->n) return fail(p, "expected a value");
	c = p->s[p->p];
	if (c == '{' || c == '[') return container(p, v, depth);
	if (c == '"') {
		v->kind = JS_STR;
		v->str = string(p);
		return v->str != NULL;
	}
	if (c == '-' || c == '+' || c == '.' || (c >= '0' && c <= '9')) {
		v->kind = JS_NUM;
		return number(p, &v->num);
	}
	if (lit(p, "true")) { v->kind = JS_BOOL; v->b = true; return true; }
	if (lit(p, "false")) { v->kind = JS_BOOL; v->b = false; return true; }
	if (lit(p, "null")) { v->kind = JS_NULL; return true; }
	return fail(p, "expected a value (a number, \"text\", true, false, null, [ or {)");
}

const char* js_parse(const char* text, size_t n, Js* out, char* err, size_t err_n)
{
	P p;
	memset(out, 0, sizeof *out);
	memset(&p, 0, sizeof p);
	p.s = text;
	p.n = n;
	p.line = 1;
	if (n >= 3 && (u8)text[0] == 0xef && (u8)text[1] == 0xbb && (u8)text[2] == 0xbf) p.p = p.line_at = 3;   /* a UTF-8 BOM */
	if (value(&p, out, 0)) {
		skip(&p);
		if (p.p < p.n) fail(&p, "more after the value");
	}
	if (p.why) {
		if (err && err_n) snprintf(err, err_n, "line %u, column %u: %s", (unsigned)p.why_line, (unsigned)p.why_col, p.why);
		js_free(out);
		return p.why;
	}
	if (err && err_n) err[0] = '\0';
	return NULL;
}

void js_free(Js* v)
{
	u32 i;
	if (!v) return;
	for (i = 0; i < v->n; i++) {
		js_free(&v->items[i]);
		if (v->keys) free(v->keys[i]);
	}
	free(v->items);
	free(v->keys);
	free(v->str);
	memset(v, 0, sizeof *v);
}

const Js* js_get(const Js* obj, const char* key)
{
	u32 i;
	if (!obj || obj->kind != JS_OBJ || !key) return NULL;
	for (i = 0; i < obj->n; i++) if (!strcmp(obj->keys[i], key)) return &obj->items[i];
	return NULL;
}

const Js* js_at(const Js* arr, u32 i)
{
	return (arr && arr->kind == JS_ARR && i < arr->n) ? &arr->items[i] : NULL;
}

u32 js_len(const Js* v)
{
	return (v && (v->kind == JS_ARR || v->kind == JS_OBJ)) ? v->n : 0;
}

double js_num(const Js* v, double def)
{
	return (v && v->kind == JS_NUM && isfinite(v->num)) ? v->num : def;
}

const char* js_str(const Js* v, const char* def)
{
	return (v && v->kind == JS_STR) ? v->str : def;
}

bool js_bool(const Js* v, bool def)
{
	return (v && v->kind == JS_BOOL) ? v->b : def;
}
