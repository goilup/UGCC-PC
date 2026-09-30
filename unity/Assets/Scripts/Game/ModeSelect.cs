// ModeSelect.cs -- SELECT MODE, after the arcade's: the song's band (jacket,
// title, artist), a row of settings tabs (the difficulty, Wai Wai Party's
// chart set, autoplay), and the charts as four cards -- the level on a
// coloured slanted strip over a dark panel with the high score, the best
// max chain, the clear and the rate -- the chosen one larger, lit orange.
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class ModeSelect
	{
		public Action<int> Start;             // the chart slot
		public Action Back, Options;

		Game game;
		Records rec;
		Settings st;
		Song song;
		int diff, style;
		float repeatAt, pick = 1f;
		int repeatDir;
		Func<int, string> diffName;

		public int Slot { get { return style * 4 + diff; } }
		public Song Song { get { return song; } }

		public void Open(Game g, Records r, Settings s, Song so, int slot, int wantStyle, int wantDiff, Func<int, string> names)
		{
			game = g;
			rec = r;
			st = s;
			song = so;
			diffName = names;
			style = slot >= 0 ? slot >> 2 : wantStyle;
			diff = slot >= 0 ? slot & 3 : wantDiff;
			if (!song.Info.HasStyle(style)) style = song.Info.HasStyle(0) ? 0 : 1;
			Fix(1);
			pick = 1f;
		}

		void Fix(int step)
		{
			for (int k = 0; k < 4 && !song.Info.HasChart(Slot); k++) diff = (diff + step + 4) % 4;
		}

		void MoveDiff(int d)
		{
			int was = diff;
			for (int k = 0; k < 4; k++) {
				int n = diff + d;
				if (n < 0 || n > 3) break;
				diff = n;
				if (song.Info.HasChart(Slot)) { pick = 0f; return; }
			}
			diff = was;
		}

		void SwapStyle()
		{
			if (!song.Info.HasStyle(1 - style)) return;
			style = 1 - style;
			Fix(1);
		}

		public void Input(Keyboard kb, Gamepad pad)
		{
			int v = 0;
			bool go = false, back = false;
			if (kb != null) {
				if (kb.upArrowKey.isPressed || kb.wKey.isPressed) v = -1;
				if (kb.downArrowKey.isPressed || kb.sKey.isPressed) v = 1;
				if (kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame ||
				    kb.dKey.wasPressedThisFrame || kb.f2Key.wasPressedThisFrame) SwapStyle();
				if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame ||
				    kb.fKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame) go = true;
				if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) back = true;
				if (kb.tabKey.wasPressedThisFrame) st.autoplay = !st.autoplay;
				if (kb.oKey.wasPressedThisFrame && Options != null) Options();
			}
			if (pad != null) {
				Vector2 s = pad.leftStick.ReadValue();
				if (pad.dpad.up.isPressed || s.y > 0.6f) v = -1;
				if (pad.dpad.down.isPressed || s.y < -0.6f) v = 1;
				if (pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame) SwapStyle();
				if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) go = true;
				if (pad.buttonEast.wasPressedThisFrame) back = true;
				if (pad.buttonWest.wasPressedThisFrame) st.autoplay = !st.autoplay;
				if (pad.selectButton.wasPressedThisFrame && Options != null) Options();
			}
			float now = Time.unscaledTime;
			if (v != 0) {
				if (v != repeatDir) { MoveDiff(v); repeatDir = v; repeatAt = now + 0.35f; }
				else if (now >= repeatAt) { MoveDiff(v); repeatAt = now + 0.12f; }
			} else {
				repeatDir = 0;
			}
			if (back && Back != null) Back();
			else if (go && Start != null) Start(Slot);
		}

		public void Draw(float t, float dt)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			pick = Mathf.Min(1f, pick + dt * 7f);
			Ui.Page(t);
			float y = Ui.Header("SELECT MODE", game.KindName.ToUpperInvariant(), u);

			// the song's band
			float bh = 150 * u, by = y + 18 * u;
			Ui.HGrad(new Rect(0, by + 20 * u, W * 0.7f, 64 * u), new Color(0.93f, 0.2f, 0.36f), new Color(0.98f, 0.75f, 0.8f, 0.2f));
			Ui.Fill(new Rect(0, by + bh - 6 * u, W, 2 * u), new Color(0.93f, 0.35f, 0.45f, 0.6f));
			Rect jr = new Rect(Mathf.Max(30 * u, W * 0.12f), by, bh - 10 * u, bh - 10 * u);
			Ui.Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, jr.width + 8 * u, jr.height + 8 * u), new Color(0.35f, 0.4f, 0.5f));
			Jackets.Draw(jr, song, true);
			float tx = jr.xMax + 20 * u;
			Ui.Fit(new Rect(tx, by + 20 * u, W - tx - 40 * u, 64 * u), OneLine(song.Title), 40 * u, Color.white, TextAnchor.MiddleLeft, true, 2f * u, new Color(0.55f, 0.1f, 0.2f, 0.9f));
			Ui.Fit(new Rect(tx, by + 88 * u, W - tx - 40 * u, 40 * u), OneLine(song.Artist), 28 * u, Ui.Ink, TextAnchor.MiddleLeft);

			// the tabs
			float tabY = by + bh + 14 * u, tabH = 70 * u;
			string[] names = { "DIFFICULTY", "CHART SET", "AUTOPLAY" };
			string[] vals = { diffName(Slot), song.Info.HasStyle(1) ? (style == 0 ? "STANDARD" : "ACTIVE") : "STANDARD", st.autoplay ? "ON" : "OFF" };
			float tw = Mathf.Min(300 * u, (W - 80 * u) / 3f);
			for (int i = 0; i < 3; i++) {
				Rect r = new Rect(40 * u + i * (tw + 10 * u), tabY, tw, tabH);
				bool on = i == 0;
				if (on) Ui.Hex(r, 22 * u, new Color(1f, 0.85f, 0.45f), new Color(1f, 0.65f, 0.25f));
				else Ui.Hex(r, 22 * u, new Color(0.65f, 0.63f, 0.65f), new Color(0.5f, 0.48f, 0.5f));
				Ui.Text(new Rect(r.x, r.y + 4 * u, r.width, r.height * 0.5f), names[i], 22 * u, on ? new Color(0.45f, 0.2f, 0f) : Color.white, TextAnchor.MiddleCenter, true);
				Ui.Text(new Rect(r.x, r.y + r.height * 0.48f, r.width, r.height * 0.45f), vals[i], 18 * u, on ? new Color(0.75f, 0.2f, 0.3f) : new Color(0.95f, 0.95f, 1f), TextAnchor.MiddleCenter, true);
				if (GUI.Button(r, GUIContent.none, GUIStyle.none)) {
					if (i == 1) SwapStyle();
					if (i == 2) st.autoplay = !st.autoplay;
				}
			}

			// the cards
			float top = tabY + tabH + 30 * u, bottom = H - 140 * u;
			float gap = 16 * u, cw = Mathf.Min(W - 120 * u, 820 * u), ch = Mathf.Min(130 * u, (bottom - top - 3 * gap) / 4.22f);
			float cx = (W - cw) * 0.5f, cy = top;
			for (int d = 0; d < 4; d++) {
				int slot = style * 4 + d;
				bool on = d == diff, has = song.Info.HasChart(slot);
				float grow = on ? Mathf.SmoothStep(0f, 1f, pick) : 0f;
				float h = ch * (1f + 0.22f * grow), w = cw * (1f + 0.08f * grow);
				Rect r = new Rect(cx - 50 * u * grow, cy, w, h);
				Card(r, slot, on, has, u, t);
				if (has && GUI.Button(r, GUIContent.none, GUIStyle.none)) {
					if (on && Start != null) Start(Slot);
					else { diff = d; pick = 0f; }
				}
				cy += h + gap;
			}

			Ui.HelpBar("Choose a difficulty." + (st.autoplay ? "      AUTOPLAY is on (Tab): the play is not recorded." : ""),
				"↑↓ / W S difficulty   ←→ / A D chart set" + (song.Info.HasStyle(1) ? "" : " (Wai Wai Party)") + "   Tab autoplay   Enter / F / J start   Esc back   O options", u);
		}

		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		/// <summary>A chart's level in block digits with a shadow (they sit on light strips).</summary>
		public static void Level(float x, float y, float h, int level)
		{
			DotFont.Draw(x + h * 0.06f, y + h * 0.06f, h, level.ToString(), new Color(0.2f, 0.12f, 0.15f, 0.55f), DotFont.Style.Blocks, TextAnchor.MiddleRight);
			DotFont.Draw(x, y, h, level.ToString(), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleRight);
		}

		void Card(Rect r, int slot, bool on, bool has, float u, float t)
		{
			Color dc = Ui.DiffColor(slot & 3);
			if (on) {
				float glow = 0.35f + 0.15f * Mathf.Sin(t * 4f);
				Ui.HGrad(new Rect(r.x + r.width * 0.25f, r.y - 8 * u, r.width * 0.8f, r.height + 16 * u), new Color(1f, 0.6f, 0.15f, glow), new Color(1f, 0.85f, 0.3f, 0f));
			}
			// the pink back, the coloured strip, the dark panel
			Ui.HGrad(new Rect(r.x, r.y, r.width * 0.9f, r.height * 0.9f), new Color(0.97f, 0.55f, 0.62f, has ? 0.9f : 0.35f), new Color(0.98f, 0.8f, 0.83f, has ? 0.9f : 0.35f));
			Ui.Frame(new Rect(r.x, r.y, r.width * 0.9f, r.height * 0.9f), new Color(0.9f, 0.25f, 0.4f, has ? 0.9f : 0.3f), 2f * u);
			Rect strip = new Rect(r.x, r.y, r.width * 0.45f, r.height * 0.4f);
			Ui.Slant(strip, -20 * u, has ? Color.Lerp(dc, Color.white, on ? 0f : 0.2f) : new Color(0.8f, 0.8f, 0.8f, 0.5f), new Color(1f, 1f, 1f, 0.15f));
			string name = diffName(slot);
			int paren = name.IndexOf(" (");
			if (paren > 0) name = name.Substring(0, paren);
			name = name.Substring(0, 1) + name.Substring(1).ToLowerInvariant();
			Ui.Text(new Rect(r.x + 12 * u, r.y, strip.width, strip.height), name, strip.height * 0.66f, Color.white, TextAnchor.MiddleLeft, true, 2f * u,
			        new Color(0.35f, 0.25f, 0.3f, 0.9f));
			if (has) Level(r.x + strip.width * 0.95f, strip.center.y, strip.height * 0.7f, song.Info.Level(slot));
			if (!has) {
				Ui.Text(new Rect(r.x, r.y + r.height * 0.4f, r.width * 0.9f, r.height * 0.5f), "no chart", 22 * u, new Color(0.4f, 0.35f, 0.38f), TextAnchor.MiddleCenter);
				return;
			}
			Rect panel = new Rect(r.x + r.width * 0.08f, r.y + r.height * 0.34f, r.width * 0.9f, r.height * 0.66f);
			Ui.Slant(panel, -26 * u, new Color(0.28f, 0.25f, 0.27f, 0.95f), new Color(0.2f, 0.18f, 0.2f, 0.95f));
			ChartRecord cr = rec.Get(game, song, slot);
			float lh = panel.height * 0.42f, lx = panel.x + 40 * u;
			Ui.Text(new Rect(lx, panel.y + panel.height * 0.08f, 180 * u, lh), "High Score", lh * 0.62f, Color.white, TextAnchor.MiddleRight);
			Ui.Text(new Rect(lx, panel.y + panel.height * 0.5f, 180 * u, lh), "Max Chain", lh * 0.62f, Color.white, TextAnchor.MiddleRight);
			float dx = lx + 200 * u;
			DotFont.Draw(dx, panel.y + panel.height * 0.08f + lh * 0.5f, lh * 0.62f, Ui.Grouped(cr != null ? cr.score : 0), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			DotFont.Draw(dx, panel.y + panel.height * 0.5f + lh * 0.5f, lh * 0.62f, Ui.Grouped(cr != null ? cr.maxChain : 0), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			float rs = panel.height * 0.86f;
			Rect rb = new Rect(panel.xMax - rs - 16 * u, panel.y + panel.height * 0.07f, rs, rs);
			Ui.Text(new Rect(rb.x - 70 * u, rb.y, 64 * u, rs * 0.4f), "Rate", rs * 0.26f, Color.white, TextAnchor.MiddleRight);
			Ui.RankBadge(rb, cr != null ? Records.Rank(cr.score) : "", u);
			if (cr != null) {
				float bw = Mathf.Min(170 * u, panel.width * 0.24f);
				Ui.ClearBadge(new Rect(rb.x - bw - 20 * u, panel.center.y, bw, rs * 0.36f), (Clear)cr.clear, u);
				Ui.Text(new Rect(rb.x - bw - 20 * u, panel.y + 4 * u, bw, rs * 0.4f), cr.plays + (cr.plays == 1 ? " play" : " plays"), rs * 0.22f,
				        new Color(0.8f, 0.8f, 0.85f), TextAnchor.MiddleCenter);
			}
		}
	}
}
