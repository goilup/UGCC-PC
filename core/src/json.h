/*
 * json.h -- a small JSON reader for the stage editor's project files
 * (docs/chart-editor.md 10): the whole text parsed into a tree.
 *
 * Plain JSON, plus what a hand-written file needs: // and slash-star
 * comments, and a comma before a closing ] or }.  Strings are UTF-8 (\u
 * escapes, surrogate pairs included, become UTF-8); numbers are doubles,
 * read without the C locale.  Objects keep their keys in file order; a key
 * given twice keeps both (js_get finds the first).
 */
#ifndef UGCC_JSON_H
#define UGCC_JSON_H

#include "porttypes.h"

typedef enum { JS_NULL = 0, JS_BOOL, JS_NUM, JS_STR, JS_ARR, JS_OBJ } JsKind;

typedef struct Js Js;
struct Js {
	JsKind kind;
	bool   b;
	double num;
	char*  str;          /* JS_STR: NUL-terminated (may hold a NUL from \u0000) */
	u32    n;            /* JS_ARR / JS_OBJ: the items */
	Js*    items;
	char** keys;         /* JS_OBJ: keys[i] names items[i] */
	u32    line;         /* where the value starts (1-based), for messages */
};

/* Parse `n` bytes.  NULL on success (free *out with js_free), else a reason
 * with the line and column in `err` (optional). */
const char* js_parse(const char* text, size_t n, Js* out, char* err, size_t err_n);
void        js_free(Js* v);

/* An object's member, or NULL (also when `obj` is NULL or not an object). */
const Js* js_get(const Js* obj, const char* key);
/* An array's item, or NULL. */
const Js* js_at(const Js* arr, u32 i);
/* The item count of an array or object (0 for anything else). */
u32 js_len(const Js* v);

/* The value as a number / string / bool, or `def` when it is missing or of
 * another kind. */
double      js_num(const Js* v, double def);
const char* js_str(const Js* v, const char* def);
bool        js_bool(const Js* v, bool def);

#endif /* UGCC_JSON_H */
