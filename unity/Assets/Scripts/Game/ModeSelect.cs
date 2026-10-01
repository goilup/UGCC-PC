// ModeSelect.cs -- SELECT MODE, after the arcade's: the song's band (jacket,
// title, artist) and four tabs -- DIFFICULTY, ITEM, SKIN (the hit effects'
// pictures) and SOUND (the hit sounds) -- that left / right go between and
// up / down choose in; Enter starts from any of them.  DIFFICULTY shows the
// charts as four cards (the level on a coloured slanted strip over a dark
// panel with the high score, the best max chain, the clear and the rate, the
// chosen one larger, lit orange); the others a list, where Enter chooses the
// row under the cursor (ITEM: the one item, or an on / off one switched --
// docs/items.md).  Wai Wai Party's chart set: F2; autoplay: Tab.
using System;
using System.Collections.Generic;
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

		// the tabs: 0 DIFFICULTY, then the lists
		static readonly string[] TabNames = { "DIFFICULTY", "ITEM", "SKIN", "SOUND" };
		int tab;
		struct Choice
		{
			public string Name, Note;
			public Action Pick;
			public Func<bool> Chosen;
			public bool Toggle, Header;
			public Func<Texture2D> Icon;     // the game's (or a pack's) icon; null, or returning null: UGCC's badge
			public string Glyph;             // the badge's letters (else the name's initials)
		}
		readonly List<Choice> choices = new List<Choice>();
		int choice;
		float listScroll;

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
			tab = 0;
		}

		// ---- the lists: each choice sets the same settings as the options screen ------------------------

		void SetTab(int t)
		{
			tab = Mathf.Clamp(t, 0, TabNames.Length - 1);
			choices.Clear();
			choice = 0;
			if (tab == 1) {
				// the one item a play (Wai Wai Party's slot items), then the on / off ones
				foreach (int id in PlayItems.Slots(game)) {
					int k = id;
					if (k == PlayItems.Slot(game, st)) choice = choices.Count;
					choices.Add(new Choice { Name = PlayItems.Name(k), Note = PlayItems.Note(k), Pick = () => st.item = k, Chosen = () => PlayItems.Slot(game, st) == k,
					                         Icon = () => Icons.Item(game, PlayItems.Keys[k]), Glyph = k == PlayItems.None ? "—" : null });
				}
				int[] toggles = PlayItems.Toggles(game);
				if (toggles.Length > 0) choices.Add(new Choice { Name = "ON / OFF", Note = "as many as you like, with the item", Header = true });
				foreach (int id in toggles) {
					int k = id;
					choices.Add(new Choice { Name = PlayItems.Name(k), Note = PlayItems.Note(k), Toggle = true, Pick = () => PlayItems.Toggle(st, k),
					                         Chosen = () => (PlayItems.ToggleMask(game, st) & (1 << k)) != 0, Icon = () => Icons.Item(game, PlayItems.Keys[k]) });
				}
			} else if (tab == 2) {
				int n = Math.Max(1, game.Info.FxSkinCount);
				string own = game.FxSkinName(song.Info.FxSkin);
				choices.Add(new Choice { Name = "DEFAULT", Note = "each song's own" + (own.Length > 0 ? ": " + own : ""), Pick = () => { st.hitEffects = 0; st.fxSkin = 0; },
				                         Chosen = () => st.hitEffects == 0 && st.fxSkin <= 0, Icon = () => Icons.FxSkin(game, song.Info.FxSkin), Glyph = "★" });
				for (int k = 1; k < n; k++) {
					int id = k;
					if (st.hitEffects == 0 && st.fxSkin == id) choice = choices.Count;
					choices.Add(new Choice { Name = game.FxSkinName(id), Note = "the game's pictures", Pick = () => { st.hitEffects = 0; st.fxSkin = id; },
					                         Chosen = () => st.hitEffects == 0 && st.fxSkin == id, Icon = () => Icons.FxSkin(game, id) });
				}
				if (st.hitEffects == 1) choice = choices.Count;
				choices.Add(new Choice { Name = "SKIN", Note = "the skin's: " + Skin.Current.Name, Pick = () => st.hitEffects = 1, Chosen = () => st.hitEffects == 1, Glyph = "✦" });
				if (st.hitEffects == 2) choice = choices.Count;
				choices.Add(new Choice { Name = "NONE", Note = "no hit effects", Pick = () => st.hitEffects = 2, Chosen = () => st.hitEffects == 2,
				                         Icon = () => Icons.FromGame(game, "2d_boost/skin/none"), Glyph = "∅" });
			} else if (tab == 3) {
				bool wwp = game.Info.Kind == GameKind.WaiWaiParty;
				List<ArcadeSets.Set> arcade = ArcadeSets.Of(game);
				if (arcade.Count > 0) {
					// the arcade: its hit track always plays (muted by a miss); over it one of its tap sets (the
					// ad-lib's sound and a tap's when a press hits no mark), UGCC's sounds, or none
					for (int k = 0; k < arcade.Count; k++) {
						int id = k;
						if (st.hitSounds == 0 && Mathf.Clamp(st.seSet, 0, arcade.Count - 1) == id) choice = choices.Count;
						choices.Add(new Choice { Name = arcade[k].Name.ToUpperInvariant(), Note = "the arcade's tap sounds" + (k == 0 ? " (the default)" : ""),
						                         Pick = () => { st.hitSounds = 0; st.seSet = id; },
						                         Chosen = () => st.hitSounds == 0 && Mathf.Clamp(st.seSet, 0, arcade.Count - 1) == id,
						                         Icon = () => Icons.SoundSet(game, arcade[id].Key) });
					}
				} else {
					string own = wwp && song.Info.SeSet >= 1 && song.Info.SeSet <= HitSounds.SetNames.Length ? HitSounds.SetNames[song.Info.SeSet - 1] : "";
					choices.Add(new Choice { Name = "DEFAULT", Note = wwp ? "each song's own" + (own.Length > 0 ? ": " + own : "") : "the song's hit track", Pick = () => { st.hitSounds = 0; st.seSet = 0; },
					                         Chosen = () => st.hitSounds == 0 && (!wwp || st.seSet <= 0), Icon = () => Icons.SoundSet(game, "se0000"), Glyph = "★" });
				}
				if (wwp) {
					for (int k = 1; k <= HitSounds.SetNames.Length; k++) {
						int id = k;
						if (st.hitSounds == 0 && st.seSet == id) choice = choices.Count;
						choices.Add(new Choice { Name = HitSounds.SetNames[id - 1], Note = "the game's sound set", Pick = () => { st.hitSounds = 0; st.seSet = id; },
						                         Chosen = () => st.hitSounds == 0 && st.seSet == id, Icon = () => Icons.SoundSet(game, "se" + id.ToString("0000")) });
					}
				}
				if (st.hitSounds == 1) choice = choices.Count;
				choices.Add(new Choice { Name = "SKIN", Note = "the skin's: " + Skin.Current.Name + (wwp ? "" : ", with the hit track"), Pick = () => st.hitSounds = 1, Chosen = () => st.hitSounds == 1,
				                         Glyph = "♪" });
				// the sound packs (SoundPacks/: anyone's), each with its icon
				foreach (SoundPack pk in SoundPack.All()) {
					SoundPack p = pk;
					if (st.hitSounds == 3 && string.Equals(st.soundPack, p.Name, StringComparison.OrdinalIgnoreCase)) choice = choices.Count;
					choices.Add(new Choice { Name = p.Name.ToUpperInvariant(), Note = "a sound pack" + (p.Author.Length > 0 ? " by " + p.Author : "") + (wwp ? "" : ", with the hit track"),
					                         Pick = () => { st.hitSounds = 3; st.soundPack = p.Name; },
					                         Chosen = () => st.hitSounds == 3 && string.Equals(st.soundPack, p.Name, StringComparison.OrdinalIgnoreCase),
					                         Icon = () => p.Icon });
				}
				if (st.hitSounds == 2) choice = choices.Count;
				choices.Add(new Choice { Name = "NONE", Note = wwp ? "no hit sounds" : "the hit track only", Pick = () => st.hitSounds = 2, Chosen = () => st.hitSounds == 2, Glyph = "∅" });
			}
		}

		/// <summary>(The autotest) show a tab as a player would.</summary>
		public void ShowTab(int t) { SetTab(t); }

		void MoveChoice(int d)
		{
			if (choices.Count == 0) return;
			int n = choice;
			do { n += d; } while (n >= 0 && n < choices.Count && choices[n].Header);
			if (n < 0 || n >= choices.Count) return;
			choice = n;
		}

		/// <summary>Enter on a list tab: choose the row (switch an on / off one).</summary>
		void PickChoice()
		{
			if (choice < 0 || choice >= choices.Count || choices[choice].Header) return;
			choices[choice].Pick();
		}

		/// <summary>A tab's current value, for its label.</summary>
		string TabValue(int i)
		{
			switch (i) {
			case 0: return diffName(Slot) + (song.Info.HasStyle(1) ? (style == 0 ? "  STANDARD" : "  ACTIVE") : "");
			case 1: return PlayItems.Label(game, st);
			case 2: return st.hitEffects == 2 ? "NONE" : st.hitEffects == 1 ? "SKIN" : st.fxSkin > 0 ? game.FxSkinName(st.fxSkin) : "DEFAULT";
			default:
				if (st.hitSounds == 1) return "SKIN";
				if (st.hitSounds == 2) return "NONE";
				if (st.hitSounds == 3) return st.soundPack.ToUpperInvariant();
				List<ArcadeSets.Set> arcade = ArcadeSets.Of(game);
				if (arcade.Count > 0) return arcade[Mathf.Clamp(st.seSet, 0, arcade.Count - 1)].Name.ToUpperInvariant();
				return st.seSet >= 1 && st.seSet <= HitSounds.SetNames.Length && game.Info.Kind == GameKind.WaiWaiParty ? HitSounds.SetNames[st.seSet - 1] : "DEFAULT";
			}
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
			int v = 0, h = 0;
			bool go = false, back = false;
			if (kb != null) {
				if (kb.upArrowKey.isPressed || kb.wKey.isPressed) v = -1;
				if (kb.downArrowKey.isPressed || kb.sKey.isPressed) v = 1;
				if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) h = -1;
				if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) h = 1;
				if (kb.f2Key.wasPressedThisFrame) SwapStyle();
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
				if (pad.dpad.left.wasPressedThisFrame) h = -1;
				if (pad.dpad.right.wasPressedThisFrame) h = 1;
				if (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame) SwapStyle();
				if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) go = true;
				if (pad.buttonEast.wasPressedThisFrame) back = true;
				if (pad.buttonWest.wasPressedThisFrame) st.autoplay = !st.autoplay;
				if (pad.selectButton.wasPressedThisFrame && Options != null) Options();
			}
			if (h != 0) SetTab(tab + h);
			float now = Time.unscaledTime;
			if (v != 0) {
				if (v != repeatDir) { Step(v); repeatDir = v; repeatAt = now + 0.35f; }
				else if (now >= repeatAt) { Step(v); repeatAt = now + 0.12f; }
			} else {
				repeatDir = 0;
			}
			if (back && Back != null) Back();
			else if (go && tab != 0) PickChoice();
			else if (go && Start != null) Start(Slot);
		}

		void Step(int d) { if (tab == 0) MoveDiff(d); else MoveChoice(d); }

		public void Draw(float t, float dt)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			pick = Mathf.Min(1f, pick + dt * 7f);
			Ui.Page(t);
			float y = Ui.Header("SELECT MODE", game.KindName.ToUpperInvariant(), u);

			// the song's band
			float bh = 150 * u, by = y + 18 * u;
			Ui.HGrad(new Rect(0, by + 20 * u, W * 0.7f, 64 * u), Theme.HeaderLeft, Theme.A(Theme.HeaderRight, 0.2f));
			Ui.Fill(new Rect(0, by + bh - 6 * u, W, 2 * u), Theme.A(Theme.HeaderLines, 0.75f));
			Rect jr = new Rect(Mathf.Max(30 * u, W * 0.12f), by, bh - 10 * u, bh - 10 * u);
			Ui.Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, jr.width + 8 * u, jr.height + 8 * u), Theme.JacketFrame);
			Jackets.Draw(jr, song, true);
			float tx = jr.xMax + 20 * u;
			Ui.Fit(new Rect(tx, by + 20 * u, W - tx - 40 * u, 64 * u), OneLine(song.Title), 40 * u, Theme.RowText, TextAnchor.MiddleLeft, true, 2f * u, Theme.TitleRim);
			Ui.Fit(new Rect(tx, by + 88 * u, W - tx - 40 * u, 40 * u), OneLine(song.Artist), 28 * u, Ui.Ink, TextAnchor.MiddleLeft);

			// the tabs (with the chevrons between them, as the arcade's) and the autoplay switch
			float tabY = by + bh + 14 * u, tabH = 70 * u;
			float tw = Mathf.Min(300 * u, (W - 80 * u - 180 * u) / TabNames.Length - 14 * u);
			for (int i = 0; i < TabNames.Length; i++) {
				Rect r = new Rect(40 * u + i * (tw + 18 * u), tabY, tw, tabH);
				bool on = i == tab;
				if (on) Ui.Hex(r, 22 * u, Theme.TabOnTop, Theme.TabOnBottom);
				else Ui.Hex(r, 22 * u, Theme.TabOffTop, Theme.TabOffBottom);
				Ui.Text(new Rect(r.x, r.y + 4 * u, r.width, r.height * 0.5f), TabNames[i], 22 * u, on ? Theme.TabOnText : Theme.TabOffText, TextAnchor.MiddleCenter, true);
				Ui.Fit(new Rect(r.x + 18 * u, r.y + r.height * 0.48f, r.width - 36 * u, r.height * 0.45f), TabValue(i), 18 * u, on ? Theme.HeaderLeft : Theme.TabOffText, TextAnchor.MiddleCenter, true);
				if (on && i + 1 < TabNames.Length)
					Ui.Text(new Rect(r.xMax - 4 * u, r.y, 26 * u, r.height), "»", 26 * u, Ui.Orange, TextAnchor.MiddleCenter, true);
				if (GUI.Button(r, GUIContent.none, GUIStyle.none) && i != tab) SetTab(i);
			}
			Rect ar = new Rect(W - 170 * u, tabY + 10 * u, 140 * u, tabH - 20 * u);
			Ui.Hex(ar, 16 * u, st.autoplay ? Theme.TabOnTop : Theme.TabOffTop, st.autoplay ? Theme.TabOnBottom : Theme.TabOffBottom);
			Ui.Fit(new Rect(ar.x + 12 * u, ar.y, ar.width - 24 * u, ar.height), "AUTOPLAY " + (st.autoplay ? "ON" : "OFF"), 18 * u, st.autoplay ? Theme.TabOnText : Theme.TabOffText, TextAnchor.MiddleCenter, true);
			if (GUI.Button(ar, GUIContent.none, GUIStyle.none)) st.autoplay = !st.autoplay;

			string help = tab == 0 ? "[←→ A D|DPadLR] tabs   [↑↓ W S|DPadUD] difficulty   [Enter F J|South] start   " + (song.Info.HasStyle(1) ? "[F2|LB RB] chart set   " : "") + "[Tab|West] autoplay   [Esc|East] back   [O|View] options"
			                       : "[←→ A D|DPadLR] tabs (DIFFICULTY: [Enter|South] starts)   [↑↓ W S|DPadUD] move   [Enter F J|South] choose" + (tab == 1 && PlayItems.Toggles(game).Length > 0 ? " / switch" : "") + "   [Esc|East] back   [O|View] options";
			float top = tabY + tabH + 30 * u, bottom = Ui.HelpBarTop(help, u) - 22 * u;
			if (tab != 0) {
				DrawList(new Rect((W - Mathf.Min(W - 120 * u, 900 * u)) * 0.5f, top, Mathf.Min(W - 120 * u, 900 * u), bottom - top), u, dt);
				string what = tab == 1 ? "Choose an item." : tab == 2 ? "Choose the hit effects' pictures." : "Choose the hit sounds.";
				Ui.HelpBar(what + "   " + diffName(Slot) + " " + song.Info.Level(Slot) + (st.autoplay ? "      AUTOPLAY is on [Tab|West]: the play is not recorded." : ""), help, u);
				return;
			}

			// the cards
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

			Ui.HelpBar("Choose a difficulty." + (st.autoplay ? "      AUTOPLAY is on [Tab|West]: the play is not recorded." : ""), help, u);
		}

		/// <summary>A tab's list: a row per choice, the chosen one lit, its note beside it.</summary>
		void DrawList(Rect area, float u, float dt)
		{
			float rowH = 58 * u, gap = 8 * u;
			int visible = Mathf.Max(1, (int)(area.height / (rowH + gap)));
			float target = Mathf.Clamp(choice - visible * 0.4f, 0, Mathf.Max(0, choices.Count - visible));
			listScroll = Mathf.Lerp(listScroll, target, 1f - Mathf.Exp(-dt * 16f));
			if (Mathf.Abs(listScroll - target) < 0.002f) listScroll = target;
			UnityEngine.Event ev = UnityEngine.Event.current;
			if (ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition)) { MoveChoice(ev.delta.y > 0 ? 1 : -1); ev.Use(); }
			int first = Mathf.Max(0, (int)listScroll - 1), last = Mathf.Min(choices.Count, (int)listScroll + visible + 2);
			for (int k = first; k < last; k++) {
				Rect r = new Rect(area.x, area.y + (k - listScroll) * (rowH + gap), area.width, rowH);
				if (r.y < area.y - 1f || r.yMax > area.yMax + 1f) continue;
				Choice c = choices[k];
				if (c.Header) {
					Rect hb = new Rect(r.x, r.y + 8 * u, r.width * 0.8f, r.height - 16 * u);
					Ui.HGrad(hb, Theme.FolderLeft, Theme.FolderRight);
					Ui.Text(new Rect(r.x + 18 * u, r.y, r.width, r.height), c.Name + "      " + c.Note, 22 * u, Theme.FolderText, TextAnchor.MiddleLeft, true, 1.5f * u, Theme.FolderTextRim);
					continue;
				}
				bool on = k == choice, chosen = c.Chosen != null && c.Chosen();
				if (on) {
					Ui.HGrad(new Rect(r.x - 4 * u, r.y - 4 * u, r.width + 8 * u, r.height + 8 * u), Theme.RowGlow, Theme.A(Theme.RowGlow, 0.35f));
					Ui.HGrad(r, Theme.RowOnLeft, Theme.RowOnRight);
				} else {
					Ui.HGrad(r, Theme.RowLeft, Theme.RowRight);
				}
				Ui.Frame(r, on ? Theme.RowOnFrame : Theme.RowFrame, 2f * u);
				// the mark: a filled dot for the chosen one, ON / OFF for a switch
				Rect mk = new Rect(r.x + 12 * u, r.y, 64 * u, r.height);
				if (c.Toggle) {
					Rect pill = new Rect(mk.x, r.center.y - 14 * u, 58 * u, 28 * u);
					Ui.Fill(pill, chosen ? Theme.Accent : Theme.A(Theme.PanelBottom, 0.55f));
					Ui.Text(pill, chosen ? "ON" : "OFF", 16 * u, Theme.PanelText, TextAnchor.MiddleCenter, true);
				} else {
					Ui.Ring(new Vector2(mk.x + 20 * u, r.center.y), 11 * u, 2.5f * u, Theme.RowText);
					if (chosen) Ui.Disc(new Vector2(mk.x + 20 * u, r.center.y), 6.5f * u, Theme.RowText);
				}
				// the icon: the game's, a pack's, or UGCC's badge
				float isz = r.height - 8 * u;
				Rect ic = new Rect(mk.xMax - 2 * u, r.y + 4 * u, isz, isz);
				Texture2D tex = c.Icon != null ? c.Icon() : null;
				string glyph = c.Glyph ?? Icons.Initials(c.Name);
				Icons.DrawOr(ic, tex, glyph, c.Name == "NONE" || c.Glyph == "—" ? new Color(0.55f, 0.53f, 0.58f) : Icons.ColorFor(c.Name), u);
				float nx = ic.xMax + 10 * u, nw = r.width * 0.3f;
				Ui.Fit(new Rect(nx, r.y, nw - 10 * u, r.height), c.Name, 26 * u, Theme.RowText, TextAnchor.MiddleLeft, true, 1.5f * u, Theme.RowTextRim);
				Ui.Fit(new Rect(nx + nw, r.y, r.xMax - nx - nw - 16 * u, r.height), c.Note, 19 * u, on ? Ui.Ink : Theme.TextDim, TextAnchor.MiddleLeft);
				if (GUI.Button(r, GUIContent.none, GUIStyle.none)) { if (on) c.Pick(); else choice = k; }
			}
		}

		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		/// <summary>A chart's level in block digits with a shadow (they sit on light strips).</summary>
		public static void Level(float x, float y, float h, int level)
		{
			DotFont.Draw(x + h * 0.06f, y + h * 0.06f, h, level.ToString(), Theme.TextShadow, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			DotFont.Draw(x, y, h, level.ToString(), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
		}

		void Card(Rect r, int slot, bool on, bool has, float u, float t)
		{
			Color dc = Ui.DiffColor(slot & 3);
			if (on) {
				float glow = 0.35f + 0.15f * Mathf.Sin(t * 4f);
				Ui.HGrad(new Rect(r.x + r.width * 0.25f, r.y - 8 * u, r.width * 0.8f, r.height + 16 * u), Theme.A(Theme.RowGlow, glow / 0.55f), Theme.A(Theme.RowGlow, 0f));
			}
			// the pink back, the coloured strip, the dark panel
			Ui.HGrad(new Rect(r.x, r.y, r.width * 0.9f, r.height * 0.9f), Theme.A(Theme.RowLeft, has ? 0.9f : 0.35f), Theme.A(Theme.RowRight, has ? 0.9f : 0.35f));
			Ui.Frame(new Rect(r.x, r.y, r.width * 0.9f, r.height * 0.9f), Theme.A(Theme.RowFrame, has ? 0.9f : 0.3f), 2f * u);
			Rect strip = new Rect(r.x, r.y, r.width * 0.45f, r.height * 0.4f);
			Ui.Slant(strip, -20 * u, has ? Color.Lerp(dc, Color.white, on ? 0f : 0.2f) : Theme.A(Theme.TabOffTop, 0.5f), new Color(1f, 1f, 1f, 0.15f));
			string name = diffName(slot);
			int paren = name.IndexOf(" (");
			if (paren > 0) name = name.Substring(0, paren);
			name = name.Substring(0, 1) + name.Substring(1).ToLowerInvariant();
			Ui.Text(new Rect(r.x + 12 * u, r.y, strip.width, strip.height), name, strip.height * 0.66f, Theme.RowText, TextAnchor.MiddleLeft, true, 2f * u,
			        Theme.TitleRim);
			if (has) Level(r.x + strip.width * 0.95f, strip.center.y, strip.height * 0.7f, song.Info.Level(slot));
			if (!has) {
				Ui.Text(new Rect(r.x, r.y + r.height * 0.4f, r.width * 0.9f, r.height * 0.5f), "no chart", 22 * u, Theme.TextDim, TextAnchor.MiddleCenter);
				return;
			}
			Rect panel = new Rect(r.x + r.width * 0.08f, r.y + r.height * 0.34f, r.width * 0.9f, r.height * 0.66f);
			Ui.Slant(panel, -26 * u, Theme.PanelTop, Theme.PanelBottom);
			ChartRecord cr = rec.Get(game, song, slot);
			float lh = panel.height * 0.42f, lx = panel.x + 40 * u;
			Ui.Text(new Rect(lx, panel.y + panel.height * 0.08f, 180 * u, lh), "High Score", lh * 0.62f, Theme.PanelLabel, TextAnchor.MiddleRight);
			Ui.Text(new Rect(lx, panel.y + panel.height * 0.5f, 180 * u, lh), "Max Chain", lh * 0.62f, Theme.PanelLabel, TextAnchor.MiddleRight);
			float dx = lx + 200 * u;
			DotFont.Draw(dx, panel.y + panel.height * 0.08f + lh * 0.5f, lh * 0.62f, Ui.Grouped(cr != null ? cr.score : 0), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			DotFont.Draw(dx, panel.y + panel.height * 0.5f + lh * 0.5f, lh * 0.62f, Ui.Grouped(cr != null ? cr.maxChain : 0), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			float rs = panel.height * 0.86f;
			Rect rb = new Rect(panel.xMax - rs - 16 * u, panel.y + panel.height * 0.07f, rs, rs);
			Ui.Text(new Rect(rb.x - 70 * u, rb.y, 64 * u, rs * 0.4f), "Rate", rs * 0.26f, Theme.PanelLabel, TextAnchor.MiddleRight);
			Ui.RankBadge(rb, cr != null ? Records.Rank(cr.score) : "", u);
			if (cr != null) {
				float bw = Mathf.Min(170 * u, panel.width * 0.24f);
				Ui.ClearBadge(new Rect(rb.x - bw - 20 * u, panel.center.y, bw, rs * 0.36f), (Clear)cr.clear, u);
				Ui.Text(new Rect(rb.x - bw - 20 * u, panel.y + 4 * u, bw, rs * 0.4f), cr.plays + (cr.plays == 1 ? " play" : " plays"), rs * 0.22f,
				        Theme.PanelLabel, TextAnchor.MiddleCenter);
			}
		}
	}
}
