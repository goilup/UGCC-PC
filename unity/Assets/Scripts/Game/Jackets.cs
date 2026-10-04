// Jackets.cs -- the songs' jacket squares for the menus, cut out of the
// games' menu atlases (the arcade's 512 x 256 DDS: 196 x 196 at (1, 1) in
// GC4MAX's, 160 x 160 at the top left in GC1EX's; Wai Wai Party's 512 x 512
// BNTX: 336 x 336 at (2, 0); a modder's plain picture whole: Layout) and kept
// in a small cache.  Decoding a BC7 jacket takes a few milliseconds, so the
// list asks for what it shows and Pump() decodes within a per-frame budget.
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class Jackets
	{
		const int Keep = 96;
		static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();
		static readonly LinkedList<string> order = new LinkedList<string>();
		static readonly List<string> want = new List<string>();
		static readonly HashSet<string> failed = new HashSet<string>();
		static int kind;

		public static void Reset(int gameKind)
		{
			foreach (Texture2D t in cache.Values) if (t != null) Object.Destroy(t);
			cache.Clear();
			order.Clear();
			want.Clear();
			failed.Clear();
			kind = gameKind;
		}

		/// <summary>The song's jacket if it is decoded (else null, and it is queued).</summary>
		public static Texture2D Get(Song s)
		{
			string p = s.JacketPath;
			if (string.IsNullOrEmpty(p) || failed.Contains(p)) return null;
			Texture2D t;
			if (cache.TryGetValue(p, out t)) {
				order.Remove(p);
				order.AddFirst(p);
				return t;
			}
			if (!want.Contains(p)) want.Add(p);
			return null;
		}

		/// <summary>The song's jacket now, decoding it at once if need be.</summary>
		public static Texture2D Now(Song s)
		{
			Texture2D t = Get(s);
			if (t != null || string.IsNullOrEmpty(s.JacketPath) || failed.Contains(s.JacketPath)) return t;
			Load(s.JacketPath);
			return Get(s);
		}

		/// <summary>Decode queued jackets, the latest asked first, for up to `ms` milliseconds.</summary>
		public static void Pump(float ms)
		{
			Stopwatch w = Stopwatch.StartNew();
			while (want.Count > 0 && w.Elapsed.TotalMilliseconds < ms) {
				string p = want[want.Count - 1];
				want.RemoveAt(want.Count - 1);
				if (!cache.ContainsKey(p)) Load(p);
			}
			if (want.Count > 64) want.RemoveRange(0, want.Count - 64);    // what scrolled past long ago
		}

		static void Load(string path)
		{
			want.Remove(path);
			try {
				Decode(path);
			} catch (System.Exception e) {
				UnityEngine.Debug.LogWarning("jacket " + path + ": " + e.Message);
				failed.Add(path);
			}
		}

		/// <summary>A picture of the player's own (a custom song's jacket): PNG or JPEG.</summary>
		static bool IsPicture(string path)
		{
			string e = System.IO.Path.GetExtension(path).ToLowerInvariant();
			return e == ".png" || e == ".jpg" || e == ".jpeg";
		}

		/// <summary>A PNG / JPEG as a texture, cut to its central square when `square`; null if it does not decode.</summary>
		static Texture2D LoadPicture(string path, bool square)
		{
			Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
			if (!t.LoadImage(System.IO.File.ReadAllBytes(path))) { Object.Destroy(t); return null; }
			if (square && t.width != t.height) {
				int n = Mathf.Min(t.width, t.height);
				Texture2D q = new Texture2D(n, n, TextureFormat.RGBA32, true);
				q.SetPixels(t.GetPixels((t.width - n) / 2, (t.height - n) / 2, n, n));
				Object.Destroy(t);
				t = q;
			}
			t.wrapMode = TextureWrapMode.Clamp;
			t.filterMode = FilterMode.Trilinear;
			t.anisoLevel = 2;
			t.Apply(true, true);
			return t;
		}

		static void Store(string path, Texture2D t)
		{
			cache[path] = t;
			order.AddFirst(path);
			while (order.Count > Keep) {
				string old = order.Last.Value;
				order.RemoveLast();
				Texture2D o;
				if (cache.TryGetValue(old, out o)) { Object.Destroy(o); cache.Remove(old); }
			}
		}

		static void Decode(string path)
		{
			if (IsPicture(path)) {
				// a custom song's jacket: the whole picture is the jacket
				Texture2D pic = LoadPicture(path, true);
				if (pic == null) { failed.Add(path); return; }
				Store(path, pic);
				return;
			}
			int size;
			byte[] sq = Square(path, out size);
			if (sq == null) { failed.Add(path); return; }
			Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2 };
			t.SetPixelData(sq, 0);                                  // the top level; Apply makes the rest
			t.Apply(true, true);
			Store(path, t);
		}

		/// <summary>The jacket square of a game's menu atlas, RGBA8 rows bottom-up (null: it does not decode).</summary>
		static byte[] Square(string path, out int size)
		{
			int w, h;
			size = 0;
			byte[] px = ImageDecoder.Load(path, true, out w, out h);
			if (px == null) return null;
			int x0, y0;
			Layout(px, w, h, out x0, out y0, out size);
			if (size <= 0) return null;
			// the square y0 rows down from the top (the rows run bottom-up)
			byte[] sq = new byte[size * size * 4];
			for (int y = 0; y < size; y++)
				System.Buffer.BlockCopy(px, ((h - y0 - size + y) * w + x0) * 4, sq, y * size * 4, size * 4);
			return sq;
		}

		/// <summary>Where the jacket is in a menu image (pixels bottom-up), measured on every shipped one:
		/// Wai Wai Party's 512 x 512 atlas has it at (2, 0), 336 across; the arcade's 512 x 256 atlas at
		/// (1, 1), 196 across, a clear first column round it (GC4MAX's), else at (0, 0), 160 across
		/// (GC1EX's and GC4MAX's older ones) -- each scaled with the atlas.  A picture all but opaque is not
		/// an atlas (every shipped one is a fifth clear or more): a modder's jacket, its central square.</summary>
		static void Layout(byte[] px, int w, int h, out int x0, out int y0, out int size)
		{
			int clear = 0, step = Mathf.Max(1, w * h / 20000);
			for (int i = 0; i < w * h; i += step) if (px[i * 4 + 3] < 16) clear++;
			if (clear * step < w * h / 20) {
				size = Mathf.Min(w, h);
				x0 = (w - size) / 2;
				y0 = (h - size) / 2;
				return;
			}
			float s = w / 512f;
			if (kind == GameKind.WaiWaiParty) { x0 = Mathf.RoundToInt(2 * s); y0 = 0; size = Mathf.RoundToInt(336 * s); }
			else {
				// the first column clear over the jacket's middle, the second not: GC4MAX's frame
				int c0 = 0, c1 = 0, rows = 0, x1 = Mathf.Max(1, Mathf.RoundToInt(s));
				for (int yt = Mathf.RoundToInt(20 * s); yt < Mathf.RoundToInt(150 * s) && yt < h; yt++, rows++) {
					int row = (h - 1 - yt) * w;
					if (px[row * 4 + 3] < 16) c0++;
					if (px[(row + x1) * 4 + 3] < 16) c1++;
				}
				bool framed = rows > 0 && c0 > rows * 0.8f && c1 < rows * 0.2f;
				x0 = y0 = framed ? Mathf.RoundToInt(s) : 0;
				size = Mathf.RoundToInt((framed ? 196 : 160) * s);
			}
			size = Mathf.Min(size, Mathf.Min(w - x0, h - y0));
		}

		/// <summary>A game song's jacket as a PNG file's bytes (a stage project imported from the game keeps it), or null.</summary>
		public static byte[] Png(Song s)
		{
			if (s == null || string.IsNullOrEmpty(s.JacketPath) || IsPicture(s.JacketPath) || !System.IO.File.Exists(s.JacketPath)) return null;
			try {
				int size;
				byte[] sq = Square(s.JacketPath, out size);
				if (sq == null) return null;
				Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
				t.SetPixelData(sq, 0);
				t.Apply(false, false);
				byte[] png = t.EncodeToPNG();
				Object.Destroy(t);
				return png;
			} catch (System.Exception e) {
				UnityEngine.Debug.LogWarning("jacket " + s.JacketPath + ": " + e.Message);
				return null;
			}
		}

		/// <summary>A whole image of the game (e.g. a song's title card) as a texture, or null.</summary>
		public static Texture2D LoadImage(string path)
		{
			if (string.IsNullOrEmpty(path)) return null;
			try {
				int w, h;
				if (IsPicture(path)) return LoadPicture(path, false);
				byte[] px = ImageDecoder.Load(path, true, out w, out h);
				if (px == null) return null;
				Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
				t.SetPixelData(px, 0);
				t.Apply(true, true);
				return t;
			} catch (System.Exception e) {
				UnityEngine.Debug.LogWarning("image " + path + ": " + e.Message);
				return null;
			}
		}

		/// <summary>Draw the jacket (or a placeholder) in r.</summary>
		public static void Draw(Rect r, Song s, bool now = false)
		{
			Texture2D t = s == null ? null : now ? Now(s) : Get(s);
			if (t != null) {
				if (UnityEngine.Event.current.type == EventType.Repaint) GUI.DrawTexture(r, t, ScaleMode.StretchToFill, false);
			} else {
				// (a GUI texture, so a list that scrolls moves it too: the UI's own shapes it does not)
				if (UnityEngine.Event.current.type == EventType.Repaint) GUI.DrawTexture(r, Hud.White, ScaleMode.StretchToFill, true, 0, Theme.JacketBack, 0, 0);
				Ui.Text(r, "?", r.height * 0.5f, Theme.A(Theme.PanelText, 0.35f), TextAnchor.MiddleCenter, true);
			}
		}
	}
}
