// Ui.cs -- the drawing kit of the menus (select music, select mode, how to
// play, result), in the look of the skin in use: GC4 (purple pages with a
// turning wireframe globe, a dark title band, the controls as big icons at
// the bottom) or GC3 (cream pages, pink-red header bands); slanted bars with
// gradients, dark score panels, LED digits.  Text is IMGUI with an OS font
// (Segoe UI, falling back to Yu Gothic UI and others for Japanese titles);
// shapes are GL quads drawn in OnGUI's repaint, in GUI coordinates (top-left
// origin), so they interleave with the text in order.  A layer (Layer) fades
// and moves everything drawn inside it -- shapes, text, pictures and the
// buttons' hit areas alike -- which is how the menus animate.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class Ui
	{
		static Font sans, cond;
		static GUIStyle style;
		static Material colorMat, spriteMat, spriteAdd;
		static readonly GUIContent content = new GUIContent();

		// the look's text and accent (Theme: the skin's)
		public static Color Ink { get { return Theme.Text; } }
		public static Color Orange { get { return Theme.Accent; } }

		/// <summary>The GC4 layout (else GC3's): Theme.Look.</summary>
		public static bool Gc4 { get { return !string.Equals((Theme.Look ?? "").Trim(), "GC3", StringComparison.OrdinalIgnoreCase); } }

		/// <summary>The tune the session is on (the title band's TUNE n): one more after each result.</summary>
		public static int Tune = 1;

		const float CondSqueeze = 0.8f;       // the narrow face: the font drawn 80 % wide

		static void Init()
		{
			if (style != null) return;
			sans = OsFont(Theme.FontText.Split(','));
			cond = OsFont(Theme.FontNarrow.Split(','));
			style = new GUIStyle(GUI.skin.label) { richText = false, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
			style.normal.textColor = Color.white;
			if (colorMat != null) return;                  // a skin change: only the fonts again
			colorMat = new Material(Resources.Load<Shader>("UgccUiColor")) { hideFlags = HideFlags.HideAndDontSave };
			Shader sh = Resources.Load<Shader>("UgccSprite");
			spriteMat = new Material(sh) { mainTexture = NoteArt.Atlas, hideFlags = HideFlags.HideAndDontSave };
			spriteMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			spriteMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
			spriteAdd = new Material(sh) { mainTexture = NoteArt.Atlas, hideFlags = HideFlags.HideAndDontSave };
			spriteAdd.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
			spriteAdd.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
		}

		/// <summary>An OS font from the names that are installed (asking for a missing one makes Unity
		/// warn on every glyph), the later ones its fallbacks; null: the skin's font.</summary>
		static Font OsFont(string[] names)
		{
			try {
				HashSet<string> have = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
				List<string> use = new List<string>();
				foreach (string raw in names) { string n = raw.Trim(); if (n.Length > 0 && have.Contains(n)) use.Add(n); }
				return use.Count > 0 ? Font.CreateDynamicFontFromOSFont(use.ToArray(), 32) : null;
			} catch (Exception) {
				return null;
			}
		}

		/// <summary>The skin's text font (null: Unity's), for the IMGUI styles made elsewhere.</summary>
		public static Font SansFont { get { Init(); return sans; } }

		/// <summary>After a skin change: the fonts are made again on the next draw.</summary>
		public static void Reset()
		{
			style = null;
			sans = cond = null;
		}

		static bool Repaint { get { return UnityEngine.Event.current != null && UnityEngine.Event.current.type == EventType.Repaint; } }

		// ---- layers: a fade and a move for everything drawn inside -------------------------------

		static float alpha = 1f;
		static Matrix4x4 xf = Matrix4x4.identity;
		static bool moved;

		/// <summary>The opacity of the layer being drawn (1 outside any).</summary>
		public static float Alpha { get { return alpha; } }

		/// <summary>Ends a layer (using: the state before it comes back).</summary>
		public struct Scope : IDisposable
		{
			readonly float a;
			readonly Matrix4x4 m, gm;
			readonly bool mv;
			readonly Color gc;

			internal Scope(float a, Matrix4x4 m, bool mv, Color gc, Matrix4x4 gm) { this.a = a; this.m = m; this.mv = mv; this.gc = gc; this.gm = gm; }

			public void Dispose()
			{
				alpha = a;
				xf = m;
				moved = mv;
				GUI.color = gc;
				GUI.matrix = gm;
			}
		}

		/// <summary>A layer `a` as opaque (within the one around it).</summary>
		public static Scope Fade(float a) { return Layer(a, Vector2.zero, Vector2.one, Vector2.zero); }

		/// <summary>A layer faded by `a` and moved by `shift` pixels.</summary>
		public static Scope Layer(float a, Vector2 shift) { return Layer(a, shift, Vector2.one, Vector2.zero); }

		/// <summary>A layer faded by `a`, scaled by `scale` about `pivot`, then moved by `shift`.</summary>
		public static Scope Layer(float a, Vector2 shift, Vector2 scale, Vector2 pivot)
		{
			Scope s = new Scope(alpha, xf, moved, GUI.color, GUI.matrix);
			alpha *= Mathf.Clamp01(a);
			if (shift != Vector2.zero || scale != Vector2.one) {
				xf = xf * Matrix4x4.Translate(new Vector3(pivot.x + shift.x, pivot.y + shift.y, 0f)) *
				     Matrix4x4.Scale(new Vector3(scale.x, scale.y, 1f)) * Matrix4x4.Translate(new Vector3(-pivot.x, -pivot.y, 0f));
				moved = true;
				GUI.matrix = xf;
			}
			GUI.color = new Color(1f, 1f, 1f, alpha);
			return s;
		}

		/// <summary>A layer scaled by `s` about `pivot` (a pop) and faded by `a`.</summary>
		public static Scope Pop(float a, float s, Vector2 pivot) { return Layer(a, Vector2.zero, new Vector2(s, s), pivot); }

		static Color F(Color c) { c.a *= alpha; return c; }

		// ---- text -------------------------------------------------------------------------------

		static GUIStyle Style(float size, bool bold, bool condensed, TextAnchor anchor)
		{
			Init();
			style.font = condensed && cond != null ? cond : sans;
			style.fontSize = Mathf.Clamp(Mathf.RoundToInt(size), 6, 400);
			style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
			style.alignment = anchor;
			return style;
		}

		public static float TextWidth(string s, float size, bool bold = false, bool condensed = false)
		{
			GUIStyle g = Style(size, bold, condensed, TextAnchor.MiddleLeft);
			content.text = s;
			return g.CalcSize(content).x;
		}

		// ---- the text check (the autotests'): what does not fit where it is drawn ---------------------

		/// <summary>On (the autotests): text drawn wider than its box or past the screen's edge, shrunk below
		/// three quarters of its size to fit, or wrapped taller than its box is noted once in OverflowSeen.</summary>
		public static bool CheckOverflow;
		public static readonly List<string> OverflowSeen = new List<string>();
		static readonly HashSet<string> overflowKeys = new HashSet<string>();

		static void Overflow(string what, string s)
		{
			if (!CheckOverflow || !overflowKeys.Add(what + "|" + s)) return;
			OverflowSeen.Add(what + " (" + Screen.width + "x" + Screen.height + "): \"" + s.Replace("\n", " / ") + "\"");
		}

		/// <summary>Whether text `tw` wide drawn in `r` with `anchor` runs past its box or the screen.</summary>
		static void CheckFits(Rect r, string s, float tw, TextAnchor anchor)
		{
			if (!CheckOverflow || alpha < 0.99f) return;                         // (fading in or out: a slide on its way, not where it stays)
			int ax = (int)anchor % 3;
			float x0 = ax == 0 ? r.xMin : ax == 1 ? r.center.x - tw * 0.5f : r.xMax - tw;
			// in screen terms: the GUI's matrix and any clip it is drawn in (a reveal's moving clip) taken in
			Vector2 a = GUIUtility.GUIToScreenPoint(new Vector2(x0, r.y)), b = GUIUtility.GUIToScreenPoint(new Vector2(x0 + tw, r.y));
			if (a.x < -2f || b.x > Screen.width + 2f) Overflow("off the screen", s);
			else if (tw > r.width + 2f && r.width > 1f) Overflow("wider than its box", s);
		}

		/// <summary>Text in `r`; `outline` > 0 draws a rim of `rim` that many pixels wide first.</summary>
		public static void Text(Rect r, string s, float size, Color c, TextAnchor anchor, bool bold = false,
		                        float outline = 0f, Color rim = default(Color), bool condensed = false)
		{
			if (string.IsNullOrEmpty(s) || !Repaint) return;
			c.a *= alpha;
			if (c.a <= 0.002f) return;
			GUIStyle g = Style(size, bold, condensed, anchor);
			content.text = s;
			if (CheckOverflow) CheckFits(r, s, g.CalcSize(content).x * (condensed ? CondSqueeze : 1f), anchor);
			Color o = GUI.color;
			Matrix4x4 m = GUI.matrix;
			if (condensed) {
				// narrower about the anchor's x, the rect widened to match so the anchoring holds
				int ax = (int)anchor % 3;
				float px = ax == 0 ? r.xMin : ax == 1 ? r.center.x : r.xMax;
				GUIUtility.ScaleAroundPivot(new Vector2(CondSqueeze, 1f), new Vector2(px, r.center.y));
				float w = r.width / CondSqueeze;
				r = new Rect(px - (px - r.x) / CondSqueeze, r.y, w, r.height);
			}
			if (outline > 0f) {
				GUI.color = new Color(rim.r, rim.g, rim.b, rim.a * c.a);
				for (int k = 0; k < 8; k++) {
					float a = k * Mathf.PI * 0.25f;
					g.Draw(new Rect(r.x + Mathf.Cos(a) * outline, r.y + Mathf.Sin(a) * outline, r.width, r.height), content, false, false, false, false);
				}
			}
			GUI.color = c;
			g.Draw(r, content, false, false, false, false);
			GUI.color = o;
			GUI.matrix = m;
		}

		/// <summary>Text with a soft drop shadow (the arcade's white-on-colour labels).</summary>
		public static void Shadowed(Rect r, string s, float size, Color c, TextAnchor anchor, bool bold = false, bool condensed = false, float d = 2f)
		{
			Text(new Rect(r.x + d, r.y + d, r.width, r.height), s, size, Theme.A(Theme.TextShadow, c.a), anchor, bold, 0f, default(Color), condensed);
			Text(r, s, size, c, anchor, bold, 0f, default(Color), condensed);
		}

		/// <summary>Text shrunk to fit `r`'s width (a line meant to be short: a longer one is Para's).</summary>
		public static void Fit(Rect r, string s, float size, Color c, TextAnchor anchor, bool bold = false, float outline = 0f, Color rim = default(Color))
		{
			if (string.IsNullOrEmpty(s)) return;
			float w = TextWidth(s, size, bold);
			if (w > r.width && w > 0f) {
				float k = r.width / w;
				if (k < 0.75f && Repaint) Overflow("shrunk to " + Mathf.RoundToInt(k * 100f) + " % to fit", s);
				size = Mathf.Max(8f, Mathf.Floor(size * k));                          // (whole sizes: the style rounds, and up would not fit)
			}
			Text(r, s, size, c, anchor, bold, outline, rim);
		}

		/// <summary>The height `s` takes wrapped to `width` at `size` (what Para draws, for a list of such texts).</summary>
		public static float ParaHeight(string s, float size, float width, bool bold = false)
		{
			if (string.IsNullOrEmpty(s)) return 0f;
			GUIStyle g = Style(size, bold, false, TextAnchor.UpperLeft);
			content.text = s;
			g.wordWrap = true;
			float h = g.CalcHeight(content, width);
			g.wordWrap = false;
			return h;
		}

		/// <summary>Text wrapped at the spaces to `r`'s width (and at its own line breaks), shrunk only when
		/// its lines would not fit `r`'s height (to three quarters of `size` at the most).  Returns the height
		/// it takes, for what goes under it.</summary>
		public static float Para(Rect r, string s, float size, Color c, TextAnchor anchor = TextAnchor.UpperLeft, bool bold = false)
		{
			if (string.IsNullOrEmpty(s)) return 0f;
			float sz = size, h;
			GUIStyle g = Style(sz, bold, false, anchor);
			content.text = s;
			g.wordWrap = true;
			h = g.CalcHeight(content, r.width);
			while (h > r.height && sz > size * 0.75f) {
				sz -= 1f;
				g = Style(sz, bold, false, anchor);
				g.wordWrap = true;
				h = g.CalcHeight(content, r.width);
			}
			if (Repaint) {
				Color cc = c;
				cc.a *= alpha;
				if (h > r.height + 2f) Overflow("taller than its box", s);
				if (cc.a > 0.002f) {
					Color o = GUI.color;
					GUI.color = cc;
					g.Draw(r, content, false, false, false, false);
					GUI.color = o;
				}
			}
			g.wordWrap = false;
			return h;
		}

		/// <summary>A picture in r, faded with the layer.</summary>
		public static void Picture(Rect r, Texture t, ScaleMode mode = ScaleMode.StretchToFill)
		{
			if (t == null || !Repaint || alpha <= 0.002f) return;
			GUI.DrawTexture(r, t, mode, true);
		}

		// ---- shapes -----------------------------------------------------------------------------

		const int ColorMat = 0, SpriteMat = 1, SpriteAdd = 2;

		static void Begin(int which, int mode)
		{
			Init();                                  // before the material is chosen: the first draw creates them
			if (CheckOverflow) {
				// (the autotests) a shape is drawn in screen terms: inside a GUI scroll view or clip it would not move with
				// the GUI's text, and lands at the screen's corner -- such a list draws its shapes as GUI textures
				Vector2 o = GUIUtility.GUIToScreenPoint(Vector2.zero), l = moved ? (Vector2)xf.MultiplyPoint(Vector3.zero) : Vector2.zero;
				if ((o - l).sqrMagnitude > 0.25f) Overflow("a shape drawn in a scroll view (it would not move with it)", "");
			}
			Material m = which == SpriteMat ? spriteMat : which == SpriteAdd ? spriteAdd : colorMat;
			m.SetPass(0);
			GL.PushMatrix();
			GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
			if (moved) GL.MultMatrix(xf);
			GL.Begin(mode);
		}

		static void End()
		{
			GL.End();
			GL.PopMatrix();
		}

		/// <summary>A quad a-b-c-d (clockwise from top-left) with a colour per corner.</summary>
		public static void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Begin(ColorMat, GL.QUADS);
			GL.Color(F(ca)); GL.Vertex3(a.x, a.y, 0);
			GL.Color(F(cb)); GL.Vertex3(b.x, b.y, 0);
			GL.Color(F(cc)); GL.Vertex3(c.x, c.y, 0);
			GL.Color(F(cd)); GL.Vertex3(d.x, d.y, 0);
			End();
		}

		public static void Fill(Rect r, Color c) { Quad(new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), c, c, c, c); }

		public static void HGrad(Rect r, Color left, Color right)
		{
			Quad(new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), left, right, right, left);
		}

		public static void VGrad(Rect r, Color top, Color bottom)
		{
			Quad(new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), top, top, bottom, bottom);
		}

		/// <summary>A bar slanted by `slant` pixels (its top edge shifted right), a horizontal gradient.</summary>
		public static void Slant(Rect r, float slant, Color left, Color right)
		{
			Quad(new Vector2(r.xMin + slant, r.yMin), new Vector2(r.xMax + slant, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), left, right, right, left);
		}

		/// <summary>A hexagonal tab: a bar with pointed left and right ends `tip` deep.</summary>
		public static void Hex(Rect r, float tip, Color top, Color bottom)
		{
			if (!Repaint || alpha <= 0.002f) return;
			float my = r.center.y;
			Color mid = Color.Lerp(top, bottom, 0.5f);
			Begin(ColorMat, GL.TRIANGLES);
			Vector2 l = new Vector2(r.xMin, my), a = new Vector2(r.xMin + tip, r.yMin), b = new Vector2(r.xMax - tip, r.yMin);
			Vector2 rr = new Vector2(r.xMax, my), c = new Vector2(r.xMax - tip, r.yMax), d = new Vector2(r.xMin + tip, r.yMax);
			Tri(l, a, d, mid, top, bottom); Tri(a, b, c, top, top, bottom); Tri(a, c, d, top, bottom, bottom); Tri(b, rr, c, top, mid, bottom);
			End();
		}

		/// <summary>The outline of Hex.</summary>
		public static void HexFrame(Rect r, float tip, Color c, float t)
		{
			float my = r.center.y;
			Vector2 l = new Vector2(r.xMin, my), a = new Vector2(r.xMin + tip, r.yMin), b = new Vector2(r.xMax - tip, r.yMin);
			Vector2 rr = new Vector2(r.xMax, my), cc = new Vector2(r.xMax - tip, r.yMax), d = new Vector2(r.xMin + tip, r.yMax);
			Line(l, a, c, t); Line(a, b, c, t); Line(b, rr, c, t); Line(rr, cc, c, t); Line(cc, d, c, t); Line(d, l, c, t);
		}

		static void Tri(Vector2 a, Vector2 b, Vector2 c, Color ca, Color cb, Color cc)
		{
			GL.Color(F(ca)); GL.Vertex3(a.x, a.y, 0);
			GL.Color(F(cb)); GL.Vertex3(b.x, b.y, 0);
			GL.Color(F(cc)); GL.Vertex3(c.x, c.y, 0);
		}

		public static void Triangle(Vector2 a, Vector2 b, Vector2 c, Color col)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Begin(ColorMat, GL.TRIANGLES);
			Tri(a, b, c, col, col, col);
			End();
		}

		/// <summary>An outline `t` pixels wide inside `r`.</summary>
		public static void Frame(Rect r, Color c, float t)
		{
			Fill(new Rect(r.x, r.y, r.width, t), c);
			Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
			Fill(new Rect(r.x, r.y + t, t, r.height - 2 * t), c);
			Fill(new Rect(r.xMax - t, r.y + t, t, r.height - 2 * t), c);
		}

		/// <summary>A slanted outline (the parallelogram of Slant).</summary>
		public static void SlantFrame(Rect r, float slant, Color c, float t)
		{
			Vector2 a = new Vector2(r.xMin + slant, r.yMin), b = new Vector2(r.xMax + slant, r.yMin), cc = new Vector2(r.xMax, r.yMax), d = new Vector2(r.xMin, r.yMax);
			Line(a, b, c, t); Line(b, cc, c, t); Line(cc, d, c, t); Line(d, a, c, t);
		}

		public static void Line(Vector2 a, Vector2 b, Color c, float t)
		{
			Vector2 n = b - a;
			float len = n.magnitude;
			if (len < 1e-4f) return;
			n = new Vector2(-n.y, n.x) / len * (t * 0.5f);
			Quad(a + n, b + n, b - n, a - n, c, c, c, c);
		}

		public static void Disc(Vector2 c, float r, Color col, int seg = 32)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Begin(ColorMat, GL.TRIANGLES);
			for (int i = 0; i < seg; i++) {
				float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
				Tri(c, c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, col, col, col);
			}
			End();
		}

		/// <summary>A disc whose colour runs from `inner` at the centre to `outer` at the edge (a soft glow).</summary>
		public static void Glow(Vector2 c, float r, Color inner, Color outer, int seg = 40)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Begin(ColorMat, GL.TRIANGLES);
			for (int i = 0; i < seg; i++) {
				float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
				Tri(c, c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, inner, outer, outer);
			}
			End();
		}

		public static void Ring(Vector2 c, float r, float t, Color col, int seg = 48)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Begin(ColorMat, GL.QUADS);
			GL.Color(F(col));
			for (int i = 0; i < seg; i++) {
				float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
				Vector2 d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)), d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
				GL.Vertex3(c.x + d0.x * (r - t * 0.5f), c.y + d0.y * (r - t * 0.5f), 0);
				GL.Vertex3(c.x + d0.x * (r + t * 0.5f), c.y + d0.y * (r + t * 0.5f), 0);
				GL.Vertex3(c.x + d1.x * (r + t * 0.5f), c.y + d1.y * (r + t * 0.5f), 0);
				GL.Vertex3(c.x + d1.x * (r - t * 0.5f), c.y + d1.y * (r - t * 0.5f), 0);
			}
			End();
		}

		/// <summary>A rectangle with corners rounded `rad` (a pill when rad is half its height), a vertical gradient.</summary>
		public static void RoundRect(Rect r, float rad, Color top, Color bottom)
		{
			if (!Repaint || alpha <= 0.002f) return;
			List<Vector2> o = RoundOutline(r, rad);
			Vector2 c = r.center;
			Color cc = Color.Lerp(top, bottom, 0.5f);
			Begin(ColorMat, GL.TRIANGLES);
			for (int i = 0; i < o.Count; i++) {
				Vector2 a = o[i], b = o[(i + 1) % o.Count];
				Tri(c, a, b, cc, Color.Lerp(top, bottom, (a.y - r.y) / r.height), Color.Lerp(top, bottom, (b.y - r.y) / r.height));
			}
			End();
		}

		/// <summary>The outline of RoundRect, `t` wide.</summary>
		public static void RoundFrame(Rect r, float rad, Color col, float t)
		{
			if (!Repaint || alpha <= 0.002f) return;
			List<Vector2> o = RoundOutline(r, rad);
			Begin(ColorMat, GL.QUADS);
			GL.Color(F(col));
			for (int i = 0; i < o.Count; i++) {
				Vector2 a = o[i], b = o[(i + 1) % o.Count], d = b - a;
				float len = d.magnitude;
				if (len < 1e-4f) continue;
				Vector2 n = new Vector2(-d.y, d.x) / len * (t * 0.5f);
				// a little past each end, so the joins close
				Vector2 e = d / len * (t * 0.25f);
				GL.Vertex3(a.x + n.x - e.x, a.y + n.y - e.y, 0); GL.Vertex3(b.x + n.x + e.x, b.y + n.y + e.y, 0);
				GL.Vertex3(b.x - n.x + e.x, b.y - n.y + e.y, 0); GL.Vertex3(a.x - n.x - e.x, a.y - n.y - e.y, 0);
			}
			End();
		}

		static readonly List<Vector2> outline = new List<Vector2>();

		static List<Vector2> RoundOutline(Rect r, float rad)
		{
			outline.Clear();
			rad = Mathf.Max(0f, Mathf.Min(rad, r.width * 0.5f, r.height * 0.5f));
			const int seg = 6;
			Vector2[] cs = { new Vector2(r.xMax - rad, r.yMin + rad), new Vector2(r.xMax - rad, r.yMax - rad), new Vector2(r.xMin + rad, r.yMax - rad), new Vector2(r.xMin + rad, r.yMin + rad) };
			for (int k = 0; k < 4; k++) {
				float a0 = -Mathf.PI * 0.5f + k * Mathf.PI * 0.5f;
				for (int i = 0; i <= seg; i++) {
					float a = a0 + i * (Mathf.PI * 0.5f) / seg;
					outline.Add(cs[k] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad);
				}
			}
			return outline;
		}

		/// <summary>A chevron (^ or v) `w` wide and `h` tall centred on c, `t` thick.</summary>
		public static void Chevron(Vector2 c, float w, float h, bool up, Color col, float t)
		{
			float s = up ? 1f : -1f;
			Vector2 a = new Vector2(c.x - w * 0.5f, c.y + h * 0.5f * s), tip = new Vector2(c.x, c.y - h * 0.5f * s), b = new Vector2(c.x + w * 0.5f, c.y + h * 0.5f * s);
			Line(a, tip, col, t);
			Line(tip, b, col, t);
			Disc(tip, t * 0.5f, col, 10);
		}

		/// <summary>An angle bracket (&lt; or &gt;) `h` tall, its point at p.</summary>
		public static void Bracket(Vector2 p, float h, bool left, Color col, float t)
		{
			float s = left ? 1f : -1f;
			Line(new Vector2(p.x + h * 0.4f * s, p.y - h * 0.5f), p, col, t);
			Line(p, new Vector2(p.x + h * 0.4f * s, p.y + h * 0.5f), col, t);
			Disc(p, t * 0.5f, col, 10);
		}

		/// <summary>One of NoteArt's sprites: centre, half-size, turned `deg` clockwise.</summary>
		public static void Sprite(Vector2 c, float half, float deg, Art art, Color col, bool additive = false)
		{
			float a = deg * Mathf.Deg2Rad;
			Vector2 ax = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * half, ay = new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * half;
			SpriteAxes(c, ax, ay, art, col, additive);
		}

		/// <summary>A sprite with its x axis along `ax` and its y axis along `ay` (half-extents, GUI space).</summary>
		public static void SpriteAxes(Vector2 c, Vector2 ax, Vector2 ay, Art art, Color col, bool additive = false)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Init();
			Rect t = NoteArt.Uv(art);
			Begin(additive ? SpriteAdd : SpriteMat, GL.QUADS);
			GL.Color(F(col));
			// the atlas's v runs up, GUI y runs down: the sprite's top (+v) goes to -y
			GL.TexCoord2(t.xMin, t.yMax); GL.Vertex3(c.x - ax.x - ay.x, c.y - ax.y - ay.y, 0);
			GL.TexCoord2(t.xMax, t.yMax); GL.Vertex3(c.x + ax.x - ay.x, c.y + ax.y - ay.y, 0);
			GL.TexCoord2(t.xMax, t.yMin); GL.Vertex3(c.x + ax.x + ay.x, c.y + ax.y + ay.y, 0);
			GL.TexCoord2(t.xMin, t.yMin); GL.Vertex3(c.x - ax.x + ay.x, c.y - ax.y + ay.y, 0);
			End();
		}

		// ---- the arcade's pieces ----------------------------------------------------------------------

		/// <summary>The unit of the menus: one pixel of a 1080-px-short-side screen.</summary>
		public static float Unit { get { return Mathf.Max(0.4f, Mathf.Min(Screen.width, Screen.height) / 1080f); } }

		/// <summary>A screen taller than it is wide (the arcade's 9:16): the layouts stack.</summary>
		public static bool Tall { get { return Screen.height > Screen.width * 1.1f; } }

		/// <summary>The menus' page: the gradient, the globe (GC4) or the drifting panes (GC3), the stripes.</summary>
		public static void Page(float t)
		{
			float W = Screen.width, H = Screen.height, u = Unit;
			// a skin's picture in place of the page (cover: filled, the picture's shape kept)
			Texture2D bg = Skin.Current.Image("menu/background.png");
			if (bg != null) {
				float s = Mathf.Max(W / bg.width, H / bg.height);
				float w = bg.width * s, h = bg.height * s;
				Picture(new Rect((W - w) * 0.5f, (H - h) * 0.5f, w, h), bg);
				return;
			}
			float mid = H * 0.5f;
			VGrad(new Rect(0, 0, W, mid), Theme.PageTop, Theme.PageMiddle);
			VGrad(new Rect(0, mid, W, H - mid), Theme.PageMiddle, Theme.PageBottom);
			// the faint panes drifting across
			if (Theme.PagePanes.a > 0.003f || Theme.PagePaneEdges.a > 0.003f) {
				for (int k = 0; k < 6; k++) {
					float x = Mathf.Repeat(k * 0.23f + t * 0.012f, 1.3f) * W - 0.15f * W;
					float y = H * (0.18f + 0.12f * k);
					Rect r = new Rect(x, y, W * 0.18f, H * 0.3f);
					Slant(r, -60 * u, Theme.PagePanes, Theme.A(Theme.PagePanes, 0.3f));
					SlantFrame(r, -60 * u, Theme.PagePaneEdges, 1.5f * u);
				}
			}
			// the globe, turning
			if (Theme.Globe.a > 0.003f)
				Globe(Tall ? new Vector2(W * 0.5f, H * 0.47f) : new Vector2(W * 0.64f, H * 0.52f), Mathf.Min(W, H) * (Tall ? 0.27f : 0.3f), t, Theme.Globe, u);
			// the stripes
			if (Gc4) {
				Stripes(new Rect(0, H - 64 * u, W, 64 * u), Theme.PageStripes, t, false);
			} else {
				for (int k = 0; k < 3; k++) {
					Color c = Theme.A(Theme.PageStripes, 0.6f + 0.33f * k);
					Fill(new Rect(0, (4 + k * 9) * u, W, 4 * u), c);
					Fill(new Rect(0, H - (8 + k * 9) * u, W, 4 * u), c);
				}
			}
		}

		/// <summary>The page coming up out of the wash colour (the first moments of a screen).</summary>
		public static void Wash(float k)
		{
			float a = Motion.Wash(k);
			if (a > 0.003f) Fill(new Rect(0, 0, Screen.width, Screen.height), Theme.A(Theme.Wash, a));
		}

		/// <summary>The whole screen going over to the wash colour (a screen leaving), `p` 0 .. 1.</summary>
		public static void WashOut(float p)
		{
			if (p > 0.003f) Fill(new Rect(0, 0, Screen.width, Screen.height), Theme.A(Theme.Wash, Mathf.Clamp01(p)));
		}

		/// <summary>The wireframe globe: meridians and parallels of a sphere turning about its axis, the
		/// far side fainter, tilted toward the viewer; `r` its radius.</summary>
		public static void Globe(Vector2 c, float r, float t, Color col, float u, float spinSpeed = 0.22f)
		{
			if (!Repaint || alpha <= 0.002f) return;
			Glow(c, r * 1.02f, Theme.A(col, 0.1f), Theme.A(col, 0.03f));
			float spin = t * spinSpeed, tilt = 0.38f, ct = Mathf.Cos(tilt), st = Mathf.Sin(tilt);
			float w = Mathf.Max(1f, 1.4f * u);
			Begin(ColorMat, GL.QUADS);
			// meridians
			for (int m = 0; m < 12; m++) {
				float lon = m * Mathf.PI / 6f + spin;
				Vector3 prev = Vector3.zero;
				for (int i = 0; i <= 24; i++) {
					float lat = -Mathf.PI * 0.5f + i * Mathf.PI / 24f;
					Vector3 p = GlobePoint(c, r, lat, lon, ct, st);
					if (i > 0) Seg(prev, p, col, w);
					prev = p;
				}
			}
			// parallels
			for (int l = 1; l < 8; l++) {
				float lat = -Mathf.PI * 0.5f + l * Mathf.PI / 8f;
				Vector3 prev = Vector3.zero;
				for (int i = 0; i <= 40; i++) {
					float lon = i * Mathf.PI * 2f / 40f + spin;
					Vector3 p = GlobePoint(c, r, lat, lon, ct, st);
					if (i > 0) Seg(prev, p, col, w);
					prev = p;
				}
			}
			End();
		}

		/// <summary>A point of the globe on screen (x, y) with its depth (z, + toward the viewer).</summary>
		static Vector3 GlobePoint(Vector2 c, float r, float lat, float lon, float ct, float st)
		{
			float cl = Mathf.Cos(lat);
			float x = cl * Mathf.Sin(lon), y = Mathf.Sin(lat), z = cl * Mathf.Cos(lon);
			float y2 = y * ct - z * st, z2 = y * st + z * ct;
			return new Vector3(c.x + r * x, c.y - r * y2, z2);
		}

		/// <summary>One segment of a line batch (inside Begin / End of QUADS): the far side at a third.</summary>
		static void Seg(Vector3 a, Vector3 b, Color col, float w)
		{
			Vector2 d = new Vector2(b.x - a.x, b.y - a.y);
			float len = d.magnitude;
			if (len < 1e-4f) return;
			Vector2 n = new Vector2(-d.y, d.x) / len * (w * 0.5f);
			float depth = (a.z + b.z) * 0.5f;
			GL.Color(F(Theme.A(col, depth >= 0f ? 1f : 0.32f)));
			GL.Vertex3(a.x + n.x, a.y + n.y, 0); GL.Vertex3(b.x + n.x, b.y + n.y, 0);
			GL.Vertex3(b.x - n.x, b.y - n.y, 0); GL.Vertex3(a.x - n.x, a.y - n.y, 0);
		}

		/// <summary>Horizontal stripes across r, thicker toward its top (fromTop) or its bottom, shimmering.</summary>
		public static void Stripes(Rect r, Color c, float t, bool fromTop)
		{
			const int n = 7;
			for (int i = 0; i < n; i++) {
				float f = i / (float)(n - 1);                       // 0 .. 1 toward the thick edge
				float y = fromTop ? r.y + r.height * (1f - Mathf.Pow(f, 0.8f)) : r.y + r.height * Mathf.Pow(f, 0.8f);
				float h = r.height * (0.03f + 0.09f * f);
				float a = 0.3f + 0.7f * f;
				a *= 0.82f + 0.18f * Mathf.Sin(t * 1.6f + i * 1.7f);
				Fill(new Rect(r.x, y - h * 0.5f, r.width, h), Theme.A(c, a));
			}
		}

		/// <summary>The screen's title: GC4's top bar and dark band (the title at the right, TUNE n at the
		/// left), or GC3's pink band with the pill.  `k`: the seconds since the screen opened (the band
		/// wipes in); `tune` > 0 shows TUNE.  Returns the bottom.</summary>
		public static float Header(string title, string pill, float u, float k = 9f, int tune = 0)
		{
			return Gc4 ? HeaderGc4(title, pill, u, k, tune) : HeaderGc3(title, pill, u, k, tune);
		}

		static float HeaderGc4(string title, string pill, float u, float k, int tune)
		{
			float W = Screen.width;
			float topH = (Tall ? 92f : 48f) * u;
			// the top bar: violet, its lower part lined
			VGrad(new Rect(0, 0, W, topH), Theme.TopBarTop, Theme.TopBarBottom);
			for (int i = 0; i < 4; i++)
				Fill(new Rect(0, topH * (0.58f + 0.11f * i), W, (1f + 0.8f * i) * u), Theme.A(Theme.TopBarLines, 0.45f + 0.18f * i));
			if (!string.IsNullOrEmpty(pill))
				Text(new Rect(24 * u, 0, W - 48 * u, topH * 0.58f), pill, (Tall ? 22f : 17f) * u, Theme.TopBarText, TextAnchor.MiddleLeft, true);
			Text(new Rect(24 * u, 0, W - 48 * u, topH * 0.58f), BuildInfo.Short, (Tall ? 18f : 14f) * u, Theme.A(Theme.TopBarText, 0.7f), TextAnchor.MiddleRight);   // which build (bug reports)
			// the dark band, wiping in from the right
			float by = topH + 2 * u, bh = (Tall ? 70f : 60f) * u, band = Motion.Band(k);
			if (band > 0.002f) {
				float bw = W * band, bx = W - bw;
				HGrad(new Rect(bx, by, bw * 0.45f, bh), Theme.HeaderLeft, Theme.HeaderMiddle);
				HGrad(new Rect(bx + bw * 0.45f, by, bw * 0.55f, bh), Theme.HeaderMiddle, Theme.HeaderRight);
				Fill(new Rect(bx, by, bw, 1.5f * u), Theme.HeaderLines);
				Fill(new Rect(bx, by + bh - 1.5f * u, bw, 1.5f * u), Theme.A(Theme.HeaderLines, 0.55f));
			}
			float tk = Motion.Title(k);
			using (Layer(tk, new Vector2((1f - tk) * 40f * u, 0f))) {
				if (tune > 0) {
					float tw = TextWidth("TUNE", 30 * u);
					Text(new Rect(26 * u, by + 4 * u, tw + 4 * u, bh), "TUNE", 30 * u, Theme.HeaderText, TextAnchor.MiddleLeft);
					Text(new Rect(26 * u + tw + 10 * u, by, 200 * u, bh), tune.ToString(), 44 * u, Theme.HeaderText, TextAnchor.MiddleLeft);
				}
				Text(new Rect(0, by, W - 30 * u, bh), title, 44 * u, Theme.HeaderText, TextAnchor.MiddleRight);
			}
			return by + bh + 6 * u;
		}

		static float HeaderGc3(string title, string pill, float u, float k, int tune)
		{
			float W = Screen.width, y = 44 * u, h = 72 * u, band = Motion.Band(k);
			Text(new Rect(0, 8 * u, W - 30 * u, 28 * u), BuildInfo.Short, 16 * u, Theme.A(Theme.HeaderText, 0.6f), TextAnchor.MiddleRight);   // which build (bug reports)
			// the band wipes in from the left
			using (Layer(1f, new Vector2(-(1f - band) * W, 0f))) {
				HGrad(new Rect(0, y, W * 0.62f, h), Theme.HeaderLeft, Theme.HeaderMiddle);
				HGrad(new Rect(W * 0.62f, y, W * 0.38f, h), Theme.HeaderMiddle, Theme.HeaderRight);
				Fill(new Rect(0, y - 3 * u, W, 2 * u), Theme.HeaderLines);
				Fill(new Rect(0, y + h + 2 * u, W, 2 * u), Theme.A(Theme.HeaderLines, 0.75f));
			}
			float tk = Motion.Title(k);
			using (Layer(tk, new Vector2(-(1f - tk) * 40f * u, 0f))) {
				Shadowed(new Rect(28 * u, y, W, h), title, 50 * u, Theme.HeaderText, TextAnchor.MiddleLeft, false, false, 2f * u);
				float right = W - 30 * u;
				if (!string.IsNullOrEmpty(pill)) {
					float pw = Mathf.Max(200 * u, TextWidth(pill, 26 * u, true) + 60 * u);
					Rect p = new Rect(right - pw, y + 12 * u, pw, h - 24 * u);
					Hex(p, 18 * u, Theme.PillTop, Theme.PillBottom);
					Text(p, pill, 26 * u, Theme.PillText, TextAnchor.MiddleCenter, true);
					right = p.x - 16 * u;
				}
				if (tune > 0 && right > W * 0.45f)
					Shadowed(new Rect(W * 0.4f, y, right - W * 0.4f, h), "TUNE " + tune, 30 * u, Theme.HeaderText, TextAnchor.MiddleRight, true, false, 2f * u);
			}
			return y + h + 6 * u;
		}

		/// <summary>The thin bright lines under GC4's tabs (nothing in GC3), from y; returns the bottom.</summary>
		public static float BandStripes(float y, float t, float u)
		{
			if (!Gc4) return y;
			Stripes(new Rect(0, y, Screen.width, 30 * u), Theme.TopBarLines, t, true);
			return y + 30 * u;
		}

		// ---- the help and the controls at the bottom ------------------------------------------------

		static float LegendHeight(float u) { return (Tall ? 150f : 106f) * u; }

		static string Joined(string legend, string more)
		{
			if (string.IsNullOrEmpty(more)) return legend ?? "";
			if (string.IsNullOrEmpty(legend)) return more;
			return legend + "   " + more;
		}

		/// <summary>Where the help's top is: GC4's line band over the controls' strip, or GC3's box (its
		/// second line wrapping, the box growing upward).</summary>
		public static float HelpBarTop(string legend, string more, float u)
		{
			float W = Screen.width, H = Screen.height;
			if (Gc4) {
				int rows = string.IsNullOrEmpty(more) ? 0 : Mathf.Max(1, Prompts.Wrap(more, 19 * u, W - 60 * u).Count);
				return H - LegendHeight(u) - 52 * u - rows * 28 * u - 4 * u;
			}
			float bw = Mathf.Min(W - 60 * u, 1500 * u);
			int n = Mathf.Max(1, Prompts.Wrap(Joined(legend, more), 21 * u, bw - 48 * u).Count);
			return H - 118 * u - (n - 1) * 32 * u;
		}

		/// <summary>The help at the bottom: what to do (`say`), the main controls (`legend`: GC4 draws them
		/// as big icons with their words) and the others (`more`), sliding up as the screen opens.</summary>
		public static void HelpBar(string say, string legend, string more, float u, float k = 9f)
		{
			float W = Screen.width, H = Screen.height, e = Motion.Help(k);
			using (Layer(e, new Vector2(0f, (1f - e) * 60f * u))) {
				if (Gc4) {
					float top = HelpBarTop(legend, more, u), lh = LegendHeight(u);
					Rect strip = new Rect(0, H - lh, W, lh);
					VGrad(strip, Theme.HelpTop, Theme.HelpBottom);
					Fill(new Rect(0, strip.y, W, 2 * u), Theme.HelpFrame);
					// the line band: dark, fading out to the right
					Rect band = new Rect(0, top, W, strip.y - top - 4 * u);
					HGrad(new Rect(0, band.y, W * 0.7f, band.height), Theme.SayBand, Theme.SayBand);
					HGrad(new Rect(W * 0.7f, band.y, W * 0.3f, band.height), Theme.SayBand, Theme.A(Theme.SayBand, 0.2f));
					Fill(new Rect(0, band.y, W * 0.85f, 1.5f * u), Theme.A(Theme.HelpFrame, 0.7f));
					Prompts.Draw(new Rect(24 * u, band.y + 8 * u, W - 48 * u, 36 * u), say, 26 * u, Theme.HelpText);
					if (!string.IsNullOrEmpty(more)) {
						List<string> rows = Prompts.Wrap(more, 19 * u, W - 60 * u);
						for (int i = 0; i < rows.Count; i++)
							Prompts.Draw(new Rect(26 * u, band.y + 46 * u + i * 28 * u, W - 52 * u, 28 * u), rows[i], 19 * u, Theme.HelpTextDim);
					}
					Legend(strip, legend, u, k);
					return;
				}
				// GC3: the pink-white box
				float bw = Mathf.Min(W - 60 * u, 1500 * u);
				List<string> lines = Prompts.Wrap(Joined(legend, more), 21 * u, bw - 48 * u);
				if (lines.Count == 0) lines.Add("");
				float extra = (lines.Count - 1) * 32 * u;
				Rect r = new Rect((W - bw) * 0.5f, H - 118 * u - extra, bw, 86 * u + extra);
				VGrad(r, Theme.HelpTop, Theme.HelpBottom);
				Frame(r, Theme.HelpFrame, 2f * u);
				Prompts.Draw(new Rect(r.x + 24 * u, r.y + 8 * u, r.width - 48 * u, 34 * u), say, 24 * u, Theme.HelpText);
				for (int i = 0; i < lines.Count; i++)
					Prompts.Draw(new Rect(r.x + 24 * u, r.y + 44 * u + i * 32 * u, r.width - 48 * u, 32 * u), lines[i], 21 * u, Theme.HelpTextDim);
			}
		}

		/// <summary>GC4's controls: each "[keys|pad] words" of `legend` as a big icon over its words, the
		/// ones the device in use has no control for left out.</summary>
		static void Legend(Rect strip, string legend, float u, float k)
		{
			List<KeyValuePair<string, string>> items = Prompts.Items(legend);
			items.RemoveAll(it => !Prompts.Shows(it.Key));
			if (items.Count == 0) return;
			float slot = Mathf.Min(250 * u, (strip.width - 40 * u) / items.Count);
			float iconH = strip.height * 0.4f, size = iconH / 1.25f;
			for (int i = 0; i < items.Count; i++) {
				float a = Motion.Out(k, 0.22f + 0.05f * i, 0.22f);
				Rect cell = new Rect(24 * u + i * slot, strip.y, slot, strip.height);
				using (Layer(a, new Vector2(0f, (1f - a) * 16f * u))) {
					Prompts.Draw(new Rect(cell.x, cell.y + strip.height * 0.1f, cell.width, iconH * 1.1f), items[i].Key, size, Theme.HelpText, TextAnchor.MiddleCenter);
					Fit(new Rect(cell.x + 6 * u, cell.y + strip.height * 0.56f, cell.width - 12 * u, strip.height * 0.3f), items[i].Value.Trim(), (Tall ? 24f : 21f) * u,
					    Theme.HelpText, TextAnchor.MiddleCenter);
				}
			}
		}

		// ---- tabs, badges, effects --------------------------------------------------------------------

		/// <summary>A tab: GC4 a box (chosen: a cream hexagon between chevrons), GC3 a hexagon (chosen:
		/// orange, « »); `value` (optional) a second line under the name.</summary>
		public static void Tab(Rect r, string label, bool on, float u, string value = null, Color valueOn = default(Color))
		{
			bool two = !string.IsNullOrEmpty(value);
			if (Gc4) {
				if (on) {
					Rect h = new Rect(r.x - 4 * u, r.y - 5 * u, r.width + 8 * u, r.height + 10 * u);
					Hex(h, h.height * 0.3f, Theme.TabOnTop, Theme.TabOnBottom);
					float bh = h.height * 0.9f;
					for (int i = 0; i < 2; i++) {
						Bracket(new Vector2(h.x - (6 + 7 * i) * u, h.center.y), bh, true, Theme.Chevron, 3f * u);
						Bracket(new Vector2(h.xMax + (6 + 7 * i) * u, h.center.y), bh, false, Theme.Chevron, 3f * u);
					}
				} else {
					VGrad(r, Theme.TabOffTop, Theme.TabOffBottom);
					if (Theme.TabFrame.a > 0.003f) Frame(r, Theme.TabFrame, Mathf.Max(1f, 1.5f * u));
				}
				Color ink = on ? Theme.TabOnText : Theme.TabOffText;
				if (!two) { Fit(new Rect(r.x + 6 * u, r.y, r.width - 12 * u, r.height), label, r.height * 0.44f, ink, TextAnchor.MiddleCenter); return; }
				Fit(new Rect(r.x + 6 * u, r.y + r.height * 0.04f, r.width - 12 * u, r.height * 0.46f), label, r.height * 0.3f, ink, TextAnchor.MiddleCenter);
				Fit(new Rect(r.x + 10 * u, r.y + r.height * 0.5f, r.width - 20 * u, r.height * 0.42f), value, r.height * 0.24f,
				    on && valueOn.a > 0f ? valueOn : ink, TextAnchor.MiddleCenter, true);
				return;
			}
			if (on) Hex(r, Mathf.Min(22 * u, r.height * 0.36f), Theme.TabOnTop, Theme.TabOnBottom);
			else Hex(r, Mathf.Min(22 * u, r.height * 0.36f), Theme.TabOffTop, Theme.TabOffBottom);
			if (Theme.TabFrame.a > 0.003f) HexFrame(r, Mathf.Min(22 * u, r.height * 0.36f), Theme.TabFrame, Mathf.Max(1f, 1.5f * u));
			Color c3 = on ? Theme.TabOnText : Theme.TabOffText;
			float tip = Mathf.Min(16 * u, r.height * 0.36f);
			if (!two) {
				Fit(new Rect(r.x + tip, r.y, r.width - 2 * tip, r.height), (on ? "« " : "") + label + (on ? " »" : ""), Mathf.Min(20 * u, r.height * 0.45f), c3, TextAnchor.MiddleCenter, true);
				return;
			}
			Text(new Rect(r.x, r.y + 4 * u, r.width, r.height * 0.5f), label, 22 * u, c3, TextAnchor.MiddleCenter, true);
			Fit(new Rect(r.x + 18 * u, r.y + r.height * 0.48f, r.width - 36 * u, r.height * 0.45f), value, 18 * u, on ? (valueOn.a > 0f ? valueOn : Theme.HeaderLeft) : c3, TextAnchor.MiddleCenter, true);
		}

		/// <summary>A light sweeping across r (a choice made), `p` 0 .. 1.</summary>
		public static void Flash(Rect r, float p)
		{
			if (p <= 0f || p >= 1f) return;
			float bw = Mathf.Max(r.height * 0.9f, r.width * 0.18f), slant = r.height * 0.45f;
			float x = Mathf.Lerp(r.x - bw - slant, r.xMax + bw, p);
			Color c = Theme.A(Theme.Flash, Mathf.Sin(p * Mathf.PI));
			// the band's corners held inside r; a corner pushed in by the edge is clear, so the band fades there
			float[] tx = { x + slant, x + bw * 0.5f + slant, x + bw + slant }, bx = { x, x + bw * 0.5f, x + bw };
			Vector2[] tp = new Vector2[3], bp = new Vector2[3];
			Color[] tc = new Color[3], bc = new Color[3];
			for (int i = 0; i < 3; i++) {
				float a = i == 1 ? 1f : 0f;
				tp[i] = new Vector2(Mathf.Clamp(tx[i], r.x, r.xMax), r.y);
				bp[i] = new Vector2(Mathf.Clamp(bx[i], r.x, r.xMax), r.yMax);
				tc[i] = Theme.A(c, tp[i].x != tx[i] ? 0f : a);
				bc[i] = Theme.A(c, bp[i].x != bx[i] ? 0f : a);
			}
			Quad(tp[0], tp[1], bp[1], bp[0], tc[0], tc[1], bc[1], bc[0]);
			Quad(tp[1], tp[2], bp[2], bp[1], tc[1], tc[2], bc[2], bc[1]);
		}

		/// <summary>A ring bursting out from c (a choice made), `p` 0 .. 1.</summary>
		public static void Burst(Vector2 c, float p, float r0, float r1, Color col, float u)
		{
			if (p <= 0f || p >= 1f) return;
			float e = 1f - Mathf.Pow(1f - p, 3f);
			Ring(c, Mathf.Lerp(r0, r1, e), Mathf.Lerp(12f, 2f, p) * u, Theme.A(col, Mathf.Pow(1f - p, 1.4f)));
			float p2 = Mathf.Clamp01(p * 1.4f - 0.2f);
			if (p2 > 0f && p2 < 1f) Ring(c, Mathf.Lerp(r0, r1 * 0.8f, 1f - Mathf.Pow(1f - p2, 3f)), Mathf.Lerp(5f, 1f, p2) * u, Theme.A(col, 0.6f * (1f - p2)));
		}

		/// <summary>A folder: a pale sheet behind, a cream one in front with its tab.</summary>
		public static void FolderIcon(Rect r, float u)
		{
			Rect back = new Rect(r.x, r.y + r.height * 0.12f, r.width * 0.78f, r.height * 0.7f);
			RoundRect(back, 6 * u, new Color(0.62f, 0.8f, 0.9f), new Color(0.45f, 0.65f, 0.8f));
			Rect tab = new Rect(r.x + r.width * 0.3f, r.y + r.height * 0.18f, r.width * 0.3f, r.height * 0.14f);
			RoundRect(tab, 4 * u, new Color(1f, 0.98f, 0.8f), new Color(1f, 0.95f, 0.7f));
			Rect front = new Rect(r.x + r.width * 0.22f, r.y + r.height * 0.28f, r.width * 0.78f, r.height * 0.62f);
			RoundRect(front, 6 * u, new Color(1f, 0.99f, 0.82f), new Color(0.98f, 0.93f, 0.62f));
		}

		/// <summary>A small hexagonal badge (a rank or "--") in a difficulty's colour.</summary>
		public static void HexBadge(Rect r, Color fill, string text, Color ink, float u)
		{
			Hex(r, r.height * 0.28f, Color.Lerp(fill, Color.white, 0.45f), fill);
			Fit(new Rect(r.x + r.height * 0.2f, r.y, r.width - r.height * 0.4f, r.height), text, r.height * 0.66f, ink, TextAnchor.MiddleCenter, true, 1.2f * u, Theme.A(Color.white, 0.8f));
		}

		/// <summary>The skin's navigator (menu/navigator.png) standing at the bottom right, if it has one.</summary>
		public static void Navigator(float u, float k)
		{
			Texture2D n = Skin.Current.Image("menu/navigator.png");
			if (n == null) return;
			float W = Screen.width, H = Screen.height;
			float h = H * (Tall ? 0.42f : 0.62f), w = n.width * h / n.height;
			float a = Motion.Out(k, 0.1f, 0.4f);
			using (Layer(a, new Vector2((1f - a) * 50f * u, 0f)))
				Picture(new Rect(W - w + w * 0.04f, H - h, w, h), n);
		}

		/// <summary>The song's band: GC4 a cream line with the title over a purple one with the artist, the
		/// jacket over both; GC3 a pink gradient.  Returns its bottom.</summary>
		public static float SongBand(Song song, float by, float u)
		{
			float W = Screen.width, bh = 150 * u;
			Rect jr = new Rect(Mathf.Max(30 * u, W * 0.12f), by, bh - 10 * u, bh - 10 * u);
			float tx = jr.xMax + 20 * u;
			if (Gc4) {
				HGrad(new Rect(0, by + 18 * u, W, 58 * u), Theme.CardTop, Theme.A(Theme.CardBottom, 0.85f));
				HGrad(new Rect(0, by + 76 * u, W, 56 * u), Theme.A(Theme.SayBand, 1f), Theme.A(Theme.SayBand, 0.3f));
				Fill(new Rect(0, by + 76 * u, W, 2 * u), Theme.A(Theme.CardFrame, 0.6f));
				Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, jr.width + 8 * u, jr.height + 8 * u), Theme.JacketFrame);
				Jackets.Draw(jr, song, true);
				Fit(new Rect(tx, by + 18 * u, W - tx - 40 * u, 58 * u), OneLine(song.Title), 38 * u, Theme.CardTitle, TextAnchor.MiddleLeft, false, 1.4f * u, Theme.CardTitleRim);
				Fit(new Rect(tx, by + 78 * u, W - tx - 40 * u, 34 * u), OneLine(song.Artist), 26 * u, Theme.Text, TextAnchor.MiddleLeft);
				Text(new Rect(tx, by + 108 * u, W - tx - 40 * u, 24 * u), "BPM " + song.Bpm + (string.IsNullOrEmpty(song.Duration) ? "" : "      " + song.Duration), 18 * u,
				        Theme.TextDim, TextAnchor.MiddleLeft, true);
				return by + bh;
			}
			HGrad(new Rect(0, by + 20 * u, W * 0.7f, 64 * u), Theme.HeaderLeft, Theme.A(Theme.HeaderRight, 0.2f));
			Fill(new Rect(0, by + bh - 6 * u, W, 2 * u), Theme.A(Theme.HeaderLines, 0.75f));
			Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, jr.width + 8 * u, jr.height + 8 * u), Theme.JacketFrame);
			Jackets.Draw(jr, song, true);
			Fit(new Rect(tx, by + 20 * u, W - tx - 40 * u, 64 * u), OneLine(song.Title), 40 * u, Theme.CardTitle, TextAnchor.MiddleLeft, true, 2f * u, Theme.TitleRim);
			Fit(new Rect(tx, by + 88 * u, W - tx - 40 * u, 40 * u), OneLine(song.Artist), 28 * u, Ink, TextAnchor.MiddleLeft);
			return by + bh;
		}

		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		/// <summary>The rank badge: a dark square with the letter in yellow (S++ as S with ++ raised).</summary>
		public static void RankBadge(Rect r, string rank, float u)
		{
			VGrad(r, Theme.BadgeTop, Theme.BadgeBottom);
			Frame(r, Theme.BadgeFrame, Mathf.Max(1f, u));
			if (string.IsNullOrEmpty(rank)) return;
			Color y = Theme.Rank;
			string main = rank.Substring(0, 1), plus = rank.Length > 1 ? rank.Substring(1) : "";
			float h = r.height;
			Text(new Rect(r.x, r.y, r.width * (plus.Length > 0 ? 0.7f : 1f), h), main, h * 0.78f, y, TextAnchor.MiddleCenter, true, 1.5f * u, Theme.RankRim);
			if (plus.Length > 0)                                         // inside the frame: "++" at its size is ~0.4 of the badge
				Text(new Rect(r.x + r.width * 0.5f, r.y - h * 0.06f, r.width * 0.46f, h * 0.5f), plus, h * 0.3f, y, TextAnchor.MiddleCenter, true, 1f * u, Theme.RankRim);
		}

		/// <summary>The clear badge: a pill with the kind (PERFECT, FULL CHAIN ...).</summary>
		public static void ClearBadge(Rect r, Clear c, float u)
		{
			if (c == Clear.None) return;
			Color a, b, ink = Theme.BadgeText;
			switch (c) {
			case Clear.Perfect: a = Theme.PerfectTop; b = Theme.PerfectBottom; break;
			case Clear.FullChain: a = Theme.FullChainTop; b = Theme.FullChainBottom; break;
			case Clear.NoMiss: a = Theme.NoMissTop; b = Theme.NoMissBottom; break;
			case Clear.Cleared: a = Theme.ClearTop; b = Theme.ClearBottom; break;
			default: a = Theme.FailedTop; b = Theme.FailedBottom; break;
			}
			Hex(r, r.height * 0.35f, a, b);
			Fit(new Rect(r.x + r.height * 0.3f, r.y, r.width - r.height * 0.6f, r.height), Records.ClearName(c), r.height * 0.58f, ink, TextAnchor.MiddleCenter, true);
		}

		/// <summary>1,000,000-style digits.</summary>
		public static string Grouped(int v)
		{
			return v.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);
		}

		/// <summary>The difficulty colours of the arcade's cards: Simple teal, Normal yellow, Hard pink-red, Extra silver.</summary>
		public static Color DiffColor(int d)
		{
			switch (d & 3) {
			case 0: return Theme.Difficulty1;
			case 1: return Theme.Difficulty2;
			case 2: return Theme.Difficulty3;
			default: return Theme.Difficulty4;
			}
		}
	}
}
