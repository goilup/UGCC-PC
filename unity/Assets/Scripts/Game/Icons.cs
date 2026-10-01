// Icons.cs -- the icons of SELECT MODE's lists (the items, the effect skins,
// the sound sets) and of the play's item panel.  The games ship them in
// 2d_boost: item/ and item_small/ (the items, by key), skin/ (the effect skins,
// by skin.dat key: basic, flower ...), se/ (the sound sets, by se.dat key:
// se0000 ...) -- a 256 x 128 sheet with the icon in its left 128 x 128 square
// and a small copy beside it.  Where a game has none (UGCC's own choices,
// GC1EX's sound set, an item a version leaves out) UGCC draws one: a round
// badge with a glyph.  A sound pack brings its own (icon.png).
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class Icons
	{
		static Game cachedFor;
		static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

		/// <summary>The first of `rels` the game has (.dds, .bntx or as named), or null.</summary>
		public static Texture2D FromGame(Game g, params string[] rels)
		{
			if (g == null) return null;
			if (g != cachedFor) { Clear(); cachedFor = g; }
			string key = string.Join("|", rels);
			Texture2D t;
			if (cache.TryGetValue(key, out t)) return t;
			t = null;
			foreach (string rel in rels) {
				foreach (string ext in new[] { ".dds", ".bntx", "" }) {
					string p = g.Find(rel + ext);
					if (string.IsNullOrEmpty(p)) continue;
					t = Jackets.LoadImage(p);
					if (t != null) break;
				}
				if (t != null) break;
			}
			cache[key] = t;
			return t;
		}

		/// <summary>An item's icon (by its key: safe, mirror ...).</summary>
		public static Texture2D Item(Game g, string key)
		{
			return string.IsNullOrEmpty(key) ? null : FromGame(g, "2d_boost/item_small/" + key, "2d_boost/item/" + key);
		}

		/// <summary>An effect skin's icon (skin.dat id; its key names it).</summary>
		public static Texture2D FxSkin(Game g, int id)
		{
			string key = g != null ? g.FxSkinKey(id) : "";
			return key.Length == 0 ? null : FromGame(g, "2d_boost/skin/" + key);
		}

		/// <summary>A sound set's icon (se.dat key: se0000 ...).</summary>
		public static Texture2D SoundSet(Game g, string key)
		{
			return string.IsNullOrEmpty(key) ? null : FromGame(g, "2d_boost/se/" + key);
		}

		public static void Clear()
		{
			foreach (Texture2D t in cache.Values) if (t != null) Object.Destroy(t);
			cache.Clear();
			cachedFor = null;
		}

		/// <summary>An icon in r: a game's sheet by its left square, any other picture whole (fitted).</summary>
		public static void Draw(Rect r, Texture2D t)
		{
			if (t == null || UnityEngine.Event.current.type != EventType.Repaint) return;
			if (t.width == 2 * t.height) GUI.DrawTextureWithTexCoords(r, t, new Rect(0f, 0f, 0.5f, 1f), true);
			else GUI.DrawTexture(r, t, ScaleMode.ScaleToFit, true);
		}

		/// <summary>UGCC's badge where a game has no icon: a disc in `c` with a light rim and `glyph`.</summary>
		public static void Badge(Rect r, string glyph, Color c, float u)
		{
			Vector2 m = r.center;
			float rad = Mathf.Min(r.width, r.height) * 0.46f;
			Ui.Disc(m, rad, Color.Lerp(c, Color.white, 0.75f));
			Ui.Disc(m, rad * 0.84f, c);
			Ui.Disc(new Vector2(m.x, m.y - rad * 0.3f), rad * 0.5f, Theme.A(Color.white, 0.12f));
			Ui.Ring(m, rad, Mathf.Max(1f, 2f * u), Color.Lerp(c, Color.black, 0.35f));
			Ui.Fit(new Rect(m.x - rad * 0.8f, m.y - rad, rad * 1.6f, rad * 2f), glyph, rad * (glyph.Length > 2 ? 0.7f : 0.95f), Color.white, TextAnchor.MiddleCenter, true, 1.5f * u, Color.Lerp(c, Color.black, 0.5f));
		}

		/// <summary>An icon if there is one, else UGCC's badge.</summary>
		public static void DrawOr(Rect r, Texture2D t, string glyph, Color c, float u)
		{
			if (t != null) Draw(r, t);
			else Badge(r, glyph, c, u);
		}

		/// <summary>A badge's colour for a name (stable: the same name, the same colour).</summary>
		public static Color ColorFor(string name)
		{
			int h = 17;
			foreach (char ch in name ?? "") h = h * 31 + ch;
			return Color.HSVToRGB(Mathf.Repeat(h * 0.61803f, 1f), 0.55f, 0.85f);
		}

		/// <summary>Up to two letters of a name for a badge ("EASY TARGET" -> "ET", "SAFE" -> "SA").</summary>
		public static string Initials(string name)
		{
			if (string.IsNullOrEmpty(name)) return "?";
			string[] w = name.Split(new[] { ' ', '-', '.' }, System.StringSplitOptions.RemoveEmptyEntries);
			if (w.Length >= 2) return (w[0].Substring(0, 1) + w[1].Substring(0, 1)).ToUpperInvariant();
			return name.Length >= 2 ? name.Substring(0, 2).ToUpperInvariant() : name.ToUpperInvariant();
		}

		// ---- a picture for a sound pack's template (icon.png) -------------------------------------------

		/// <summary>UGCC's sound icon as a 128 x 128 picture: a pink disc with a white eighth note.</summary>
		public static Texture2D RenderSoundIcon()
		{
			const int S = 128;
			Color32[] px = new Color32[S * S];
			Color top = new Color(1f, 0.55f, 0.68f), bottom = new Color(0.86f, 0.2f, 0.4f);
			for (int y = 0; y < S; y++)
				for (int x = 0; x < S; x++) {
					float nx = (x + 0.5f) / S * 2f - 1f, ny = (y + 0.5f) / S * 2f - 1f;   // y up
					float r = Mathf.Sqrt(nx * nx + ny * ny);
					float disc = Mathf.Clamp01((0.94f - r) * S * 0.5f);
					float rim = Mathf.Clamp01((0.94f - r) * S * 0.5f) * Mathf.Clamp01((r - 0.84f) * S * 0.5f);
					Color c = Color.Lerp(bottom, top, (ny + 1f) * 0.5f);
					c = Color.Lerp(c, Color.white, rim * 0.7f);
					// the note: a head (an ellipse), a stem, a flag
					float hx = nx + 0.18f, hy = ny + 0.38f;
					float head = Mathf.Clamp01((1f - Mathf.Sqrt(hx * hx / 0.05f + hy * hy / 0.03f)) * 6f);
					float stem = (nx > 0.03f && nx < 0.12f && ny > -0.38f && ny < 0.5f) ? 1f : 0f;
					float fx = nx - 0.12f, fy = ny - 0.5f;
					float flag = (fx > 0f && fx < 0.3f && fy < 0f && fy > -0.45f && fy > -0.15f - fx * 1.1f && fy < -fx * 0.6f) ? 1f : 0f;
					float note = Mathf.Max(head, Mathf.Max(stem, flag));
					c = Color.Lerp(c, Color.white, note);
					c.a = disc;
					px[y * S + x] = c;
				}
			Texture2D t = new Texture2D(S, S, TextureFormat.RGBA32, false);
			t.SetPixels32(px);
			t.Apply();
			return t;
		}
	}
}
