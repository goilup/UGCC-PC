// Json.cs -- the stage editor's JSON: the project files read and written
// (docs/stage-project.md).  Reads what the core's json.c reads -- plain JSON
// plus // and /* */ comments and a comma before a closing bracket -- into
// JObj (keys in file order), List<object>, double, string, bool and null.
// Writes compact one-line values (Inline) for the files' writers to lay out.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Ugcc
{
	/// <summary>A JSON object: its members in file order.</summary>
	public sealed class JObj
	{
		public readonly List<string> Keys = new List<string>();
		readonly Dictionary<string, object> map = new Dictionary<string, object>();

		public bool Has(string k) { return map.ContainsKey(k); }
		public object this[string k]
		{
			get { object v; return map.TryGetValue(k, out v) ? v : null; }
			set { if (!map.ContainsKey(k)) Keys.Add(k); map[k] = value; }
		}
		public void Remove(string k) { if (map.Remove(k)) Keys.Remove(k); }

		public double Num(string k, double def) { object v = this[k]; return v is double ? (double)v : def; }
		public string Str(string k, string def) { object v = this[k]; return v is string ? (string)v : def; }
		public bool Bool(string k, bool def) { object v = this[k]; return v is bool ? (bool)v : def; }
		public JObj Obj(string k) { return this[k] as JObj; }
		public List<object> Arr(string k) { return this[k] as List<object>; }
	}

	public static class Json
	{
		static readonly double NegZero = BitConverter.Int64BitsToDouble(long.MinValue);

		/// <summary>The value in `text`; FormatException (with the line and column) when it is not JSON.</summary>
		public static object Parse(string text)
		{
			Reader r = new Reader(text);
			r.Skip();
			object v = r.Value(0);
			r.Skip();
			if (r.P < text.Length) r.Fail("more after the value");
			return v;
		}

		sealed class Reader
		{
			readonly string s;
			public int P;
			int line = 1, lineAt;

			public Reader(string text)
			{
				s = text ?? "";
				if (s.Length > 0 && s[0] == '﻿') P = lineAt = 1;
			}

			public void Fail(string why)
			{
				throw new FormatException(string.Format("line {0}, column {1}: {2}", line, P - lineAt + 1, why));
			}

			public void Skip()
			{
				while (P < s.Length) {
					char c = s[P];
					if (c == '\n') { P++; line++; lineAt = P; }
					else if (c == ' ' || c == '\t' || c == '\r') P++;
					else if (c == '/' && P + 1 < s.Length && s[P + 1] == '/') { while (P < s.Length && s[P] != '\n') P++; }
					else if (c == '/' && P + 1 < s.Length && s[P + 1] == '*') {
						P += 2;
						while (P < s.Length && !(s[P] == '*' && P + 1 < s.Length && s[P + 1] == '/')) {
							if (s[P] == '\n') { line++; lineAt = P + 1; }
							P++;
						}
						P = Math.Min(s.Length, P + 2);
					} else break;
				}
			}

			public object Value(int depth)
			{
				if (depth > 64) Fail("nested too deep");
				Skip();
				if (P >= s.Length) Fail("expected a value");
				char c = s[P];
				if (c == '{') return Object(depth);
				if (c == '[') return Array(depth);
				if (c == '"') return String();
				if (c == '-' || c == '+' || c == '.' || (c >= '0' && c <= '9')) return Number();
				if (Lit("true")) return true;
				if (Lit("false")) return false;
				if (Lit("null")) return null;
				Fail("expected a value (a number, \"text\", true, false, null, [ or {)");
				return null;
			}

			bool Lit(string w)
			{
				if (string.CompareOrdinal(s, P, w, 0, w.Length) != 0) return false;
				P += w.Length;
				return true;
			}

			JObj Object(int depth)
			{
				JObj o = new JObj();
				P++;
				for (;;) {
					Skip();
					if (P >= s.Length) Fail("an object runs to the end of the file");
					if (s[P] == '}') { P++; return o; }
					if (s[P] != '"') Fail("expected a \"key\"");
					string k = String();
					Skip();
					if (P >= s.Length || s[P] != ':') Fail("expected : after a key");
					P++;
					object v = Value(depth + 1);
					if (!o.Has(k)) o[k] = v;                              // a key given twice: the first stands (as json.c)
					Skip();
					if (P < s.Length && s[P] == ',') { P++; continue; }
					if (P < s.Length && s[P] == '}') { P++; return o; }
					Fail("expected , or } in an object");
				}
			}

			List<object> Array(int depth)
			{
				List<object> a = new List<object>();
				P++;
				for (;;) {
					Skip();
					if (P >= s.Length) Fail("an array runs to the end of the file");
					if (s[P] == ']') { P++; return a; }
					a.Add(Value(depth + 1));
					Skip();
					if (P < s.Length && s[P] == ',') { P++; continue; }
					if (P < s.Length && s[P] == ']') { P++; return a; }
					Fail("expected , or ] in an array");
				}
			}

			string String()
			{
				StringBuilder b = new StringBuilder();
				P++;
				for (;;) {
					if (P >= s.Length) Fail("a string runs to the end of the file");
					char c = s[P++];
					if (c == '"') return b.ToString();
					if (c == '\n') Fail("a string runs past the end of its line");
					if (c != '\\') { b.Append(c); continue; }
					if (P >= s.Length) Fail("a string runs to the end of the file");
					c = s[P++];
					switch (c) {
					case '"': case '\\': case '/': b.Append(c); break;
					case 'b': b.Append('\b'); break;
					case 'f': b.Append('\f'); break;
					case 'n': b.Append('\n'); break;
					case 'r': b.Append('\r'); break;
					case 't': b.Append('\t'); break;
					case 'u':
						if (P + 4 > s.Length) Fail("a \\u escape needs four hex digits");
						int cp;
						if (!int.TryParse(s.Substring(P, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out cp)) Fail("a \\u escape needs four hex digits");
						b.Append((char)cp);
						P += 4;
						break;
					default: Fail("an unknown escape in a string"); break;
					}
				}
			}

			double Number()
			{
				int a = P;
				if (s[P] == '-' || s[P] == '+') P++;
				while (P < s.Length && (char.IsDigit(s[P]) || s[P] == '.' || s[P] == 'e' || s[P] == 'E' ||
				                        ((s[P] == '-' || s[P] == '+') && (s[P - 1] == 'e' || s[P - 1] == 'E')))) P++;
				double v;
				if (!double.TryParse(s.Substring(a, P - a), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) Fail("not a number");
				if (v == 0 && s[a] == '-') v = NegZero;                     // "-0" (some runtimes read +0): the games' data has it
				return v;
			}
		}

		// ---- writing -------------------------------------------------------------------------

		/// <summary>A number as the files write it: the shortest form that reads back the same, never "1E-05".</summary>
		public static string Num(double v)
		{
			if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
			if (v == 0 && BitConverter.DoubleToInt64Bits(v) < 0) return "-0";            // kept: the games' data has -0 where the sign matters (an angle's side)
			if (v == Math.Floor(v) && Math.Abs(v) < 1e15) return ((long)v).ToString(CultureInfo.InvariantCulture);
			string r = v.ToString("R", CultureInfo.InvariantCulture);
			if (r.IndexOf('E') < 0) return r;
			// a plain decimal when that reads back the same, else the exponent (a game's tiny float: 1.4e-45)
			string d = v.ToString("0.##########", CultureInfo.InvariantCulture);
			double back;
			if (double.TryParse(d, NumberStyles.Float, CultureInfo.InvariantCulture, out back) && back == v) return d;
			return r.Replace('E', 'e');
		}

		/// <summary>`v` rounded to `places` when that is all but the same number (an editor's sums: 0.30000000000000004 to
		/// 0.3), else as it is (a value read from a file stays exactly that value, however small).</summary>
		public static double Tidy(double v, int places = 6)
		{
			double r = Math.Round(v, places);
			return r != 0 && Math.Abs(r - v) <= 1e-12 * Math.Abs(v) ? r : v;
		}

		/// <summary>The members of `src` not in `known`, each as , "key": value (the keys a writer does not
		/// edit, kept as they were read).</summary>
		public static void Rest(StringBuilder b, JObj src, params string[] known)
		{
			if (src == null) return;
			foreach (string k in src.Keys) {
				if (Array.IndexOf(known, k) >= 0) continue;
				b.Append(", ").Append(Quote(k)).Append(": ");
				Write(b, src[k]);
			}
		}

		/// <summary>The members of `src` not in `known` copied into `dst` (what a writer does not edit, kept).</summary>
		public static void CopyRest(JObj dst, JObj src, params string[] known)
		{
			if (src == null) return;
			foreach (string k in src.Keys) if (Array.IndexOf(known, k) < 0 && !dst.Has(k)) dst[k] = src[k];
		}

		/// <summary>A list with each element on its own line, indented by `indent` (the closing bracket one tab less).</summary>
		public static string Lines(List<object> a, string indent)
		{
			if (a == null || a.Count == 0) return "[]";
			StringBuilder b = new StringBuilder("[\n");
			for (int i = 0; i < a.Count; i++) {
				b.Append(indent);
				Write(b, a[i]);
				b.Append(i + 1 < a.Count ? ",\n" : "\n");
			}
			return b.Append(indent.Substring(0, Math.Max(0, indent.Length - 1))).Append(']').ToString();
		}

		public static string Quote(string s)
		{
			StringBuilder b = new StringBuilder(s.Length + 2);
			b.Append('"');
			foreach (char c in s) {
				switch (c) {
				case '"': b.Append("\\\""); break;
				case '\\': b.Append("\\\\"); break;
				case '\n': b.Append("\\n"); break;
				case '\r': b.Append("\\r"); break;
				case '\t': b.Append("\\t"); break;
				default:
					if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
					else b.Append(c);
					break;
				}
			}
			b.Append('"');
			return b.ToString();
		}

		/// <summary>A value on one line: { "a": 1, "b": [1, 2] }.</summary>
		public static string Inline(object v)
		{
			StringBuilder b = new StringBuilder();
			Write(b, v);
			return b.ToString();
		}

		static void Write(StringBuilder b, object v)
		{
			if (v == null) b.Append("null");
			else if (v is bool) b.Append((bool)v ? "true" : "false");
			else if (v is double) b.Append(Num((double)v));
			else if (v is int) b.Append(((int)v).ToString(CultureInfo.InvariantCulture));
			else if (v is float) b.Append(Num((float)v));
			else if (v is string) b.Append(Quote((string)v));
			else if (v is JObj) {
				JObj o = (JObj)v;
				b.Append("{ ");
				for (int i = 0; i < o.Keys.Count; i++) {
					if (i > 0) b.Append(", ");
					b.Append(Quote(o.Keys[i])).Append(": ");
					Write(b, o[o.Keys[i]]);
				}
				b.Append(o.Keys.Count > 0 ? " }" : "}");
			} else if (v is System.Collections.IList) {
				System.Collections.IList a = (System.Collections.IList)v;
				b.Append('[');
				for (int i = 0; i < a.Count; i++) {
					if (i > 0) b.Append(", ");
					Write(b, a[i]);
				}
				b.Append(']');
			} else b.Append(Quote(v.ToString()));
		}

		/// <summary>An object with each member on its own line (members inline), tab-indented.</summary>
		public static string Pretty(JObj o)
		{
			StringBuilder b = new StringBuilder("{\n");
			for (int i = 0; i < o.Keys.Count; i++) {
				b.Append('\t').Append(Quote(o.Keys[i])).Append(": ");
				Write(b, o[o.Keys[i]]);
				b.Append(i + 1 < o.Keys.Count ? ",\n" : "\n");
			}
			return b.Append("}\n").ToString();
		}
	}
}
