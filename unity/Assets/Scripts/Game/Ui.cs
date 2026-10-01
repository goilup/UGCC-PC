// Ui.cs -- the drawing kit of the menus (select music, select mode, how to
// play, result), in the arcade's look: cream pages, pink-red header bands,
// slanted bars with gradients, dark score panels, LED digits.  Text is IMGUI
// with an OS font (Segoe UI, falling back to Yu Gothic UI and others for
// Japanese titles); shapes are GL quads drawn in OnGUI's repaint, in GUI
// coordinates (top-left origin), so they interleave with the text in order.
using System;
using System.Collections.Generic;
using UnityEngine;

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

		/// <summary>Text in `r`; `outline` > 0 draws a rim of `rim` that many pixels wide first.</summary>
		public static void Text(Rect r, string s, float size, Color c, TextAnchor anchor, bool bold = false,
		                        float outline = 0f, Color rim = default(Color), bool condensed = false)
		{
			if (string.IsNullOrEmpty(s) || !Repaint) return;
			GUIStyle g = Style(size, bold, condensed, anchor);
			content.text = s;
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

		/// <summary>Text shrunk to fit `r`'s width.</summary>
		public static void Fit(Rect r, string s, float size, Color c, TextAnchor anchor, bool bold = false, float outline = 0f, Color rim = default(Color))
		{
			float w = TextWidth(s, size, bold);
			if (w > r.width && w > 0f) size = Mathf.Max(8f, size * r.width / w);
			Text(r, s, size, c, anchor, bold, outline, rim);
		}

		// ---- shapes -----------------------------------------------------------------------------

		const int ColorMat = 0, SpriteMat = 1, SpriteAdd = 2;

		static void Begin(int which, int mode)
		{
			Init();                                  // before the material is chosen: the first draw creates them
			Material m = which == SpriteMat ? spriteMat : which == SpriteAdd ? spriteAdd : colorMat;
			m.SetPass(0);
			GL.PushMatrix();
			GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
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
			if (!Repaint) return;
			Begin(ColorMat, GL.QUADS);
			GL.Color(ca); GL.Vertex3(a.x, a.y, 0);
			GL.Color(cb); GL.Vertex3(b.x, b.y, 0);
			GL.Color(cc); GL.Vertex3(c.x, c.y, 0);
			GL.Color(cd); GL.Vertex3(d.x, d.y, 0);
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
			if (!Repaint) return;
			float my = r.center.y;
			Color mid = Color.Lerp(top, bottom, 0.5f);
			Begin(ColorMat, GL.TRIANGLES);
			Vector2 l = new Vector2(r.xMin, my), a = new Vector2(r.xMin + tip, r.yMin), b = new Vector2(r.xMax - tip, r.yMin);
			Vector2 rr = new Vector2(r.xMax, my), c = new Vector2(r.xMax - tip, r.yMax), d = new Vector2(r.xMin + tip, r.yMax);
			Tri(l, a, d, mid, top, bottom); Tri(a, b, c, top, top, bottom); Tri(a, c, d, top, bottom, bottom); Tri(b, rr, c, top, mid, bottom);
			End();
		}

		static void Tri(Vector2 a, Vector2 b, Vector2 c, Color ca, Color cb, Color cc)
		{
			GL.Color(ca); GL.Vertex3(a.x, a.y, 0);
			GL.Color(cb); GL.Vertex3(b.x, b.y, 0);
			GL.Color(cc); GL.Vertex3(c.x, c.y, 0);
		}

		public static void Triangle(Vector2 a, Vector2 b, Vector2 c, Color col)
		{
			if (!Repaint) return;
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
			if (!Repaint) return;
			Begin(ColorMat, GL.TRIANGLES);
			for (int i = 0; i < seg; i++) {
				float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
				Tri(c, c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, col, col, col);
			}
			End();
		}

		public static void Ring(Vector2 c, float r, float t, Color col, int seg = 48)
		{
			if (!Repaint) return;
			Begin(ColorMat, GL.QUADS);
			for (int i = 0; i < seg; i++) {
				float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
				Vector2 d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)), d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
				GL.Color(col);
				GL.Vertex3(c.x + d0.x * (r - t * 0.5f), c.y + d0.y * (r - t * 0.5f), 0);
				GL.Vertex3(c.x + d0.x * (r + t * 0.5f), c.y + d0.y * (r + t * 0.5f), 0);
				GL.Vertex3(c.x + d1.x * (r + t * 0.5f), c.y + d1.y * (r + t * 0.5f), 0);
				GL.Vertex3(c.x + d1.x * (r - t * 0.5f), c.y + d1.y * (r - t * 0.5f), 0);
			}
			End();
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
			if (!Repaint) return;
			Init();
			Rect t = NoteArt.Uv(art);
			Begin(additive ? SpriteAdd : SpriteMat, GL.QUADS);
			GL.Color(col);
			// the atlas's v runs up, GUI y runs down: the sprite's top (+v) goes to -y
			GL.TexCoord2(t.xMin, t.yMax); GL.Vertex3(c.x - ax.x - ay.x, c.y - ax.y - ay.y, 0);
			GL.TexCoord2(t.xMax, t.yMax); GL.Vertex3(c.x + ax.x - ay.x, c.y + ax.y - ay.y, 0);
			GL.TexCoord2(t.xMax, t.yMin); GL.Vertex3(c.x + ax.x + ay.x, c.y + ax.y + ay.y, 0);
			GL.TexCoord2(t.xMin, t.yMin); GL.Vertex3(c.x - ax.x + ay.x, c.y - ax.y + ay.y, 0);
			End();
		}

		// ---- the arcade's pieces ----------------------------------------------------------------------

		/// <summary>The menus' page: cream, pink bands at the top and bottom, faint slanted panes.</summary>
		public static void Page(float t)
		{
			float W = Screen.width, H = Screen.height, u = Unit;
			// a skin's picture in place of the page (cover: filled, the picture's shape kept)
			Texture2D bg = Skin.Current.Image("menu/background.png");
			if (bg != null) {
				if (Repaint) {
					float s = Mathf.Max(W / bg.width, H / bg.height);
					float w = bg.width * s, h = bg.height * s;
					GUI.DrawTexture(new Rect((W - w) * 0.5f, (H - h) * 0.5f, w, h), bg, ScaleMode.StretchToFill, true);
				}
				return;
			}
			VGrad(new Rect(0, 0, W, H), Theme.PageTop, Theme.PageBottom);
			// the faint panes drifting across
			for (int k = 0; k < 6; k++) {
				float x = Mathf.Repeat(k * 0.23f + t * 0.012f, 1.3f) * W - 0.15f * W;
				float y = H * (0.18f + 0.12f * k);
				Rect r = new Rect(x, y, W * 0.18f, H * 0.3f);
				Slant(r, -60 * u, Theme.PagePanes, Theme.A(Theme.PagePanes, 0.3f));
				SlantFrame(r, -60 * u, Theme.PagePaneEdges, 1.5f * u);
			}
			// the stripes
			for (int k = 0; k < 3; k++) {
				Color c = Theme.A(Theme.PageStripes, 0.6f + 0.33f * k);
				Fill(new Rect(0, (4 + k * 9) * u, W, 4 * u), c);
				Fill(new Rect(0, H - (8 + k * 9) * u, W, 4 * u), c);
			}
		}

		/// <summary>The unit of the menus: one pixel of a 1080-px-short-side screen.</summary>
		public static float Unit { get { return Mathf.Max(0.4f, Mathf.Min(Screen.width, Screen.height) / 1080f); } }

		/// <summary>The screen's title band ("SELECT MUSIC"), with a pill on the right; returns its bottom.</summary>
		public static float Header(string title, string pill, float u)
		{
			float W = Screen.width, y = 44 * u, h = 72 * u;
			HGrad(new Rect(0, y, W * 0.62f, h), Theme.HeaderLeft, Theme.HeaderMiddle);
			HGrad(new Rect(W * 0.62f, y, W * 0.38f, h), Theme.HeaderMiddle, Theme.HeaderRight);
			Fill(new Rect(0, y - 3 * u, W, 2 * u), Theme.HeaderLines);
			Fill(new Rect(0, y + h + 2 * u, W, 2 * u), Theme.A(Theme.HeaderLines, 0.75f));
			Shadowed(new Rect(28 * u, y, W, h), title, 50 * u, Theme.HeaderText, TextAnchor.MiddleLeft, false, false, 2f * u);
			if (!string.IsNullOrEmpty(pill)) {
				float pw = Mathf.Max(200 * u, TextWidth(pill, 26 * u, true) + 60 * u);
				Rect p = new Rect(W - pw - 30 * u, y + 12 * u, pw, h - 24 * u);
				Hex(p, 18 * u, Theme.PillTop, Theme.PillBottom);
				Text(p, pill, 26 * u, Theme.PillText, TextAnchor.MiddleCenter, true);
			}
			return y + h + 6 * u;
		}

		/// <summary>Where the help box's top is (its second line wraps, the box growing upward).</summary>
		public static float HelpBarTop(string line2, float u)
		{
			float bw = Mathf.Min(Screen.width - 60 * u, 1500 * u);
			int rows = Mathf.Max(1, Prompts.Wrap(line2, 21 * u, bw - 48 * u).Count);
			return Screen.height - 118 * u - (rows - 1) * 32 * u;
		}

		/// <summary>The help box at the bottom: rounded pink-white with the controls.</summary>
		public static void HelpBar(string line1, string line2, float u)
		{
			float W = Screen.width, H = Screen.height;
			float bw = Mathf.Min(W - 60 * u, 1500 * u);
			// the lines' button prompts are icons of the device in use (Prompts); a long second line wraps,
			// the box growing upward
			List<string> rows = Prompts.Wrap(line2, 21 * u, bw - 48 * u);
			if (rows.Count == 0) rows.Add("");
			float extra = (rows.Count - 1) * 32 * u;
			Rect r = new Rect((W - bw) * 0.5f, H - 118 * u - extra, bw, 86 * u + extra);
			VGrad(r, Theme.HelpTop, Theme.HelpBottom);
			Frame(r, Theme.HelpFrame, 2f * u);
			Prompts.Draw(new Rect(r.x + 24 * u, r.y + 8 * u, r.width - 48 * u, 34 * u), line1, 24 * u, Ink);
			for (int k = 0; k < rows.Count; k++)
				Prompts.Draw(new Rect(r.x + 24 * u, r.y + 44 * u + k * 32 * u, r.width - 48 * u, 32 * u), rows[k], 21 * u, Theme.TextDim);
		}

		/// <summary>The rank badge: a dark square with the letter in yellow (S++ as S with ++ raised).</summary>
		public static void RankBadge(Rect r, string rank, float u)
		{
			VGrad(r, Theme.BadgeTop, Theme.BadgeBottom);
			Frame(r, Theme.BadgeFrame, Mathf.Max(1f, u));
			if (string.IsNullOrEmpty(rank)) return;
			Color y = Theme.Rank;
			string main = rank.Substring(0, 1), plus = rank.Length > 1 ? rank.Substring(1) : "";
			float h = r.height;
			Text(new Rect(r.x, r.y, r.width * (plus.Length > 0 ? 0.72f : 1f), h), main, h * 0.78f, y, TextAnchor.MiddleCenter, true, 1.5f * u, Theme.RankRim);
			if (plus.Length > 0)
				Text(new Rect(r.x + r.width * 0.52f, r.y - h * 0.08f, r.width * 0.48f, h * 0.5f), plus, h * 0.36f, y, TextAnchor.MiddleCenter, true, 1f * u, Theme.RankRim);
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
