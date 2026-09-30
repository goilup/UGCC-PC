// Jackets.cs -- the songs' jacket squares for the menus, cut out of the
// games' menu atlases (the arcade's 512 x 256 DDS: 160 x 160 at the top
// left; Wai Wai Party's 512 x 512 BNTX: 336 x 336 at (2, 0)) and kept in a
// small cache.  Decoding a BC7 jacket takes a few milliseconds, so the list
// asks for what it shows and Pump() decodes within a per-frame budget.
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

		static void Decode(string path)
		{
			int w, h;
			byte[] px = ImageDecoder.Load(path, true, out w, out h);
			if (px == null) { failed.Add(path); return; }
			int x0 = 0, size = 160;
			if (kind == GameKind.WaiWaiParty) { x0 = 2; size = 336; }
			size = Mathf.Min(size, Mathf.Min(w - x0, h));
			if (size <= 0) { failed.Add(path); return; }
			// the square at the top (the rows run bottom-up)
			byte[] sq = new byte[size * size * 4];
			for (int y = 0; y < size; y++)
				System.Buffer.BlockCopy(px, ((h - size + y) * w + x0) * 4, sq, y * size * 4, size * 4);
			Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2 };
			t.SetPixelData(sq, 0);                                  // the top level; Apply makes the rest
			t.Apply(true, true);
			cache[path] = t;
			order.AddFirst(path);
			while (order.Count > Keep) {
				string old = order.Last.Value;
				order.RemoveLast();
				Texture2D o;
				if (cache.TryGetValue(old, out o)) { Object.Destroy(o); cache.Remove(old); }
			}
		}

		/// <summary>A whole image of the game (e.g. a song's title card) as a texture, or null.</summary>
		public static Texture2D LoadImage(string path)
		{
			if (string.IsNullOrEmpty(path)) return null;
			try {
				int w, h;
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
				Ui.VGrad(r, new Color(0.3f, 0.28f, 0.32f), new Color(0.15f, 0.14f, 0.17f));
				Ui.Text(r, "?", r.height * 0.5f, new Color(1f, 1f, 1f, 0.35f), TextAnchor.MiddleCenter, true);
			}
		}
	}
}
