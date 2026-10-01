// Prompts.cs -- the hint lines' button prompts, drawn as icons of the device
// in use: keycaps for the keyboard, the pad's own buttons for a gamepad (its
// face buttons as that pad shows them: Xbox's coloured A B X Y, PlayStation's
// ✕ ○ □ △, Nintendo's B A Y X; the shoulders, triggers, d-pad, sticks, View /
// Menu), switching to whichever was used last.
//
// A hint is text with prompts in brackets, "[keys|pad] what it does":
//   "[↑↓ W S|DPadUD] select  [Q E|LB RB] tab  [Esc|East] back  [/|] search"
// keys are keycaps (space-separated); pad tokens are South East West North
// (the face buttons by where they sit), LB RB LT RT L3 R3 DPad DPadUD DPadLR
// LStick RStick View Menu.  A prompt with nothing for the device in use is
// left out with its words (search has no pad button).  Text outside the
// brackets draws as it is.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ugcc
{
	public static class Prompts
	{
		/// <summary>True when the last input came from a gamepad (the pad's icons are shown).</summary>
		public static bool UsingPad { get; private set; }
		/// <summary>(The autotest, -padicons) the pad's icons whatever is used.</summary>
		public static bool ForcePad;
		static bool started;

		/// <summary>Once a frame: which device was used last.</summary>
		public static void Track()
		{
			Gamepad p = Gamepad.current;
			if (ForcePad) { UsingPad = true; return; }
			if (!started) { started = true; UsingPad = p != null; }
			if (p != null && Active(p)) UsingPad = true;
			Keyboard k = Keyboard.current;
			Mouse m = Mouse.current;
			if ((k != null && k.anyKey.wasPressedThisFrame) ||
			    (m != null && (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame || m.delta.ReadValue().sqrMagnitude > 64f)))
				UsingPad = false;
		}

		static bool Active(Gamepad p)
		{
			return p.buttonSouth.wasPressedThisFrame || p.buttonEast.wasPressedThisFrame || p.buttonWest.wasPressedThisFrame ||
			       p.buttonNorth.wasPressedThisFrame || p.leftShoulder.wasPressedThisFrame || p.rightShoulder.wasPressedThisFrame ||
			       p.leftTrigger.wasPressedThisFrame || p.rightTrigger.wasPressedThisFrame || p.startButton.wasPressedThisFrame ||
			       p.selectButton.wasPressedThisFrame || p.dpad.up.wasPressedThisFrame || p.dpad.down.wasPressedThisFrame ||
			       p.dpad.left.wasPressedThisFrame || p.dpad.right.wasPressedThisFrame ||
			       p.leftStick.ReadValue().sqrMagnitude > 0.36f || p.rightStick.ReadValue().sqrMagnitude > 0.36f;
		}

		// ---- the hint, parsed ---------------------------------------------------------------------

		sealed class Piece
		{
			public bool Prompt;
			public string[] Keys, Pad;      // a prompt's
			public string Text;             // a run of words
		}

		static readonly Dictionary<string, List<Piece>> parsed = new Dictionary<string, List<Piece>>();

		static List<Piece> Parse(string hint)
		{
			List<Piece> l;
			if (parsed.TryGetValue(hint, out l)) return l;
			l = new List<Piece>();
			int i = 0;
			while (i < hint.Length) {
				int b = hint.IndexOf('[', i);
				if (b < 0) { l.Add(new Piece { Text = hint.Substring(i) }); break; }
				if (b > i) l.Add(new Piece { Text = hint.Substring(i, b - i) });
				int e = hint.IndexOf(']', b + 1);
				if (e < 0) { l.Add(new Piece { Text = hint.Substring(b) }); break; }
				string inner = hint.Substring(b + 1, e - b - 1);
				int bar = inner.IndexOf('|');
				string keys = bar >= 0 ? inner.Substring(0, bar) : inner, pad = bar >= 0 ? inner.Substring(bar + 1) : "";
				l.Add(new Piece { Prompt = true, Keys = Split(keys), Pad = Split(pad) });
				i = e + 1;
			}
			if (parsed.Count > 256) parsed.Clear();
			parsed[hint] = l;
			return l;
		}

		static string[] Split(string s) { return s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }

		// ---- drawing ------------------------------------------------------------------------------

		/// <summary>The hint in `r` at text size `size`, shrunk to fit its width.</summary>
		public static void Draw(Rect r, string hint, float size, Color ink, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
		{
			if (string.IsNullOrEmpty(hint)) return;
			List<Piece> l = Parse(hint);
			bool pad = UsingPad;
			int fam = Controls.PadFamily(Gamepad.current);
			float w = Measure(l, size, pad, fam, bold);
			if (w > r.width && w > 0f) { size *= r.width / w; w = r.width; }
			int ax = (int)anchor % 3;
			float x = ax == 0 ? r.x : ax == 1 ? r.center.x - w * 0.5f : r.xMax - w, cy = r.center.y;
			bool skip = false;
			foreach (Piece p in l) {
				if (p.Prompt) {
					string[] t = pad ? p.Pad : p.Keys;
					skip = t.Length == 0;
					if (skip) continue;
					for (int k = 0; k < t.Length; k++) x += Icon(x, cy, t[k], size, pad, fam, true) + size * 0.18f;
					x += size * 0.15f;
				} else if (!skip) {
					float tw = Ui.TextWidth(p.Text, size, bold);
					Ui.Text(new Rect(x, cy - size, tw + 4f, size * 2f), p.Text, size, ink, TextAnchor.MiddleLeft, bold);
					x += tw;
				}
			}
		}

		/// <summary>The hint's items: each prompt ("[keys|pad]") with the words after it (GC4's controls).</summary>
		public static List<KeyValuePair<string, string>> Items(string hint)
		{
			List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
			if (string.IsNullOrEmpty(hint)) return items;
			int i = hint.IndexOf('[');
			while (i >= 0) {
				int e = hint.IndexOf(']', i + 1);
				if (e < 0) break;
				int next = hint.IndexOf('[', e + 1);
				string words = next < 0 ? hint.Substring(e + 1) : hint.Substring(e + 1, next - e - 1);
				items.Add(new KeyValuePair<string, string>(hint.Substring(i, e - i + 1), words.Trim()));
				i = next;
			}
			return items;
		}

		/// <summary>Whether a prompt has something to show for the device in use.</summary>
		public static bool Shows(string prompt)
		{
			bool pad = UsingPad;
			foreach (Piece p in Parse(prompt)) if (p.Prompt && (pad ? p.Pad : p.Keys).Length > 0) return true;
			return false;
		}

		/// <summary>The hint broken into lines that fit `width` at `size` (at prompts: a prompt keeps its words).</summary>
		public static List<string> Wrap(string hint, float size, float width)
		{
			List<string> lines = new List<string>();
			if (string.IsNullOrEmpty(hint)) return lines;
			bool pad = UsingPad;
			int fam = Controls.PadFamily(Gamepad.current);
			// the items: a prompt and the words after it (the words before the first prompt are one too)
			List<string> items = new List<string>();
			int start = 0;
			for (int i = 1; i < hint.Length; i++)
				if (hint[i] == '[') { items.Add(hint.Substring(start, i - start)); start = i; }
			items.Add(hint.Substring(start));
			string cur = "";
			float curW = 0f;
			foreach (string it in items) {
				float w = Measure(Parse(it), size, pad, fam, false);
				if (cur.Length > 0 && curW + w > width) { lines.Add(cur.TrimEnd()); cur = ""; curW = 0f; }
				cur += it;
				curW += w;
			}
			if (cur.Trim().Length > 0) lines.Add(cur.TrimEnd());
			return lines;
		}

		static float Measure(List<Piece> l, float size, bool pad, int fam, bool bold)
		{
			float w = 0f;
			bool skip = false;
			foreach (Piece p in l) {
				if (p.Prompt) {
					string[] t = pad ? p.Pad : p.Keys;
					skip = t.Length == 0;
					if (skip) continue;
					for (int k = 0; k < t.Length; k++) w += Icon(0, 0, t[k], size, pad, fam, false) + size * 0.18f;
					w += size * 0.15f;
				} else if (!skip) {
					w += Ui.TextWidth(p.Text, size, bold);
				}
			}
			return w;
		}

		static readonly Color Dark = new Color(0.22f, 0.21f, 0.24f), DarkEdge = new Color(0.08f, 0.08f, 0.1f);

		/// <summary>One icon with its left edge at x, centred on cy; its width.  `draw` false only measures.</summary>
		static float Icon(float x, float cy, string t, float size, bool pad, int fam, bool draw)
		{
			float h = size * 1.25f;
			if (!pad) return KeyCap(x, cy, t, size, h, draw);
			switch (t) {
			case "South": case "East": case "West": case "North": return Face(x, cy, t, h, fam, draw);
			case "LB": case "RB": case "LT": case "RT":
				return Pill(x, cy, ShoulderName(t, fam), h, size, t[1] == 'T', draw);
			case "View": case "Menu":
				return Pill(x, cy, MenuName(t, fam), h, size, false, draw);
			case "DPad": case "DPadUD": case "DPadLR": return DPad(x, cy, t, h, draw);
			case "L3": case "R3": case "LStick": case "RStick": return StickIcon(x, cy, t, h, size, draw);
			}
			return KeyCap(x, cy, t, size, h, draw);
		}

		static string ShoulderName(string t, int fam)
		{
			string[] n = fam == 1 ? new[] { "L1", "R1", "L2", "R2" } : fam == 2 ? new[] { "L", "R", "ZL", "ZR" } : new[] { "LB", "RB", "LT", "RT" };
			return n[t == "LB" ? 0 : t == "RB" ? 1 : t == "LT" ? 2 : 3];
		}

		static string MenuName(string t, int fam)
		{
			if (fam == 1) return t == "View" ? "Share" : "Options";
			if (fam == 2) return t == "View" ? "−" : "+";
			return t;
		}

		static float KeyCap(float x, float cy, string t, float size, float h, bool draw)
		{
			float tw = Ui.TextWidth(t, size * 0.78f, true), w = Mathf.Max(h, tw + size * 0.7f);
			if (draw) {
				Rect r = new Rect(x, cy - h * 0.5f, w, h);
				Ui.VGrad(r, new Color(1f, 1f, 1f, 0.95f), new Color(0.86f, 0.85f, 0.88f, 0.95f));
				Ui.Fill(new Rect(r.x, r.yMax - h * 0.12f, r.width, h * 0.12f), new Color(0.6f, 0.58f, 0.62f, 0.9f));
				Ui.Frame(r, new Color(0.45f, 0.42f, 0.47f), Mathf.Max(1f, size * 0.06f));
				Ui.Text(new Rect(r.x, r.y - h * 0.04f, r.width, r.height), t, size * 0.78f, new Color(0.18f, 0.16f, 0.2f), TextAnchor.MiddleCenter, true);
			}
			return w;
		}

		/// <summary>A face button as the pad shows it.</summary>
		static float Face(float x, float cy, string t, float h, int fam, bool draw)
		{
			if (!draw) return h;
			int k = t == "North" ? 0 : t == "East" ? 1 : t == "South" ? 2 : 3;
			Vector2 c = new Vector2(x + h * 0.5f, cy);
			float rad = h * 0.5f;
			string label;
			Color fill, glyph;
			if (fam == 1) {
				label = new[] { "△", "○", "✕", "□" }[k];
				fill = Dark;
				glyph = new[] { new Color(0.35f, 0.88f, 0.7f), new Color(1f, 0.4f, 0.45f), new Color(0.5f, 0.68f, 1f), new Color(1f, 0.55f, 0.85f) }[k];
			} else if (fam == 2) {
				label = new[] { "X", "A", "B", "Y" }[k];
				fill = Dark;
				glyph = Color.white;
			} else {
				label = new[] { "Y", "B", "A", "X" }[k];
				fill = new[] { new Color(0.95f, 0.72f, 0.1f), new Color(0.88f, 0.22f, 0.22f), new Color(0.3f, 0.72f, 0.22f), new Color(0.2f, 0.47f, 0.92f) }[k];
				glyph = Color.white;
			}
			Ui.Disc(c, rad, fill);
			Ui.Ring(c, rad, Mathf.Max(1f, h * 0.06f), DarkEdge);
			Ui.Text(new Rect(c.x - rad, c.y - rad * 1.05f, 2 * rad, 2 * rad), label, h * 0.62f, glyph, TextAnchor.MiddleCenter, true);
			return h;
		}

		static float Pill(float x, float cy, string label, float h, float size, bool trigger, bool draw)
		{
			float tw = Ui.TextWidth(label, size * 0.72f, true), w = Mathf.Max(h * 1.35f, tw + size * 0.8f);
			if (draw) {
				Rect r = new Rect(x, cy - h * (trigger ? 0.5f : 0.4f), w, h * (trigger ? 1f : 0.8f));
				Ui.VGrad(r, new Color(0.34f, 0.33f, 0.37f), Dark);
				Ui.Frame(r, DarkEdge, Mathf.Max(1f, h * 0.05f));
				Ui.Text(new Rect(r.x, r.y - h * 0.03f, r.width, r.height), label, size * 0.72f, Color.white, TextAnchor.MiddleCenter, true);
			}
			return w;
		}

		/// <summary>The d-pad: a cross, the arms in use lit.</summary>
		static float DPad(float x, float cy, string t, float h, bool draw)
		{
			if (!draw) return h;
			float a = h / 3f;
			Vector2 c = new Vector2(x + h * 0.5f, cy);
			bool ud = t != "DPadLR", lr = t != "DPadUD";
			Color on = Color.white, off = new Color(0.45f, 0.44f, 0.48f);
			Ui.Fill(new Rect(c.x - a * 0.5f, cy - h * 0.5f, a, h), Dark);
			Ui.Fill(new Rect(x, cy - a * 0.5f, h, a), Dark);
			Ui.Fill(new Rect(c.x - a * 0.35f, cy - h * 0.45f, a * 0.7f, a * 0.85f), ud ? on : off);
			Ui.Fill(new Rect(c.x - a * 0.35f, cy + h * 0.45f - a * 0.85f, a * 0.7f, a * 0.85f), ud ? on : off);
			Ui.Fill(new Rect(x + h * 0.05f, cy - a * 0.35f, a * 0.85f, a * 0.7f), lr ? on : off);
			Ui.Fill(new Rect(x + h * 0.95f - a * 0.85f, cy - a * 0.35f, a * 0.85f, a * 0.7f), lr ? on : off);
			return h;
		}

		static float StickIcon(float x, float cy, string t, float h, float size, bool draw)
		{
			if (!draw) return h;
			Vector2 c = new Vector2(x + h * 0.5f, cy);
			Ui.Disc(c, h * 0.5f, Dark);
			Ui.Ring(c, h * 0.36f, Mathf.Max(1f, h * 0.08f), new Color(0.6f, 0.6f, 0.65f));
			string label = t == "L3" ? "L3" : t == "R3" ? "R3" : t == "LStick" ? "L" : "R";
			Ui.Text(new Rect(c.x - h * 0.5f, cy - h * 0.52f, h, h), label, size * 0.6f, Color.white, TextAnchor.MiddleCenter, true);
			return h;
		}
	}
}
