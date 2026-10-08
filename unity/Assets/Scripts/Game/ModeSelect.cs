// ModeSelect.cs -- SELECT MODE, after the arcade's: the song's band (jacket,
// title, artist) and four tabs -- DIFFICULTY, ITEM, SKIN (the hit effects'
// pictures) and SOUND (the hit sounds) -- that left / right go between and
// up / down choose in; Enter starts from any of them.  DIFFICULTY shows the
// charts as four cards (the level on a coloured slanted strip over a dark
// panel with the high score, the best max chain, the clear and the rate, the
// chosen one larger and lit); the others a list, where Enter chooses the row
// under the cursor (ITEM: the one item, or an on / off one switched --
// docs/items.md), GC4 opening the row under the cursor to show what it does.
// A tab's content slides in as it is picked; a choice rings out from its row;
// starting lights the card and the page fades out.  Wai Wai Party's chart
// set: F2; autoplay: Tab.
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
		static readonly string[] TabNamesGc3 = { "DIFFICULTY", "ITEM", "SKIN", "SOUND" };
		static readonly string[] TabNamesGc4 = { "DIFFICULTY", "ITEM", "SKIN", "Sound Effect" };
		const int TabCount = 4;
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

		// the motion: the screen opening, the tab's content coming in, a choice ringing out, the start
		const float LeaveSeconds = 0.5f;
		float opened, tabAt, burstAt = -9f, leaveAt = -1f;
		Vector2 burstAtPos;

		public int Slot { get { return style * 4 + diff; } }
		public Song Song { get { return song; } }
		static float Now { get { return Time.realtimeSinceStartup; } }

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
			opened = tabAt = Now;
			leaveAt = -1f;
			burstAt = -9f;
		}

		// ---- the lists: each choice sets the same settings as the options screen ------------------------

		void SetTab(int t)
		{
			int was = tab;
			tab = Mathf.Clamp(t, 0, TabCount - 1);
			if (tab != was) { tabAt = Now; MenuSounds.Play(MenuSounds.Se.Tab); }
			choices.Clear();
			choice = 0;
			listScroll = 0f;
			bool wwp = game.Info.Kind == GameKind.WaiWaiParty;
			if (tab == 1) {
				// the one item a play (Wai Wai Party's slot items), then the on / off ones
				foreach (int id in PlayItems.Slots(game)) {
					int k = id;
					if (k == PlayItems.Slot(game, st)) choice = choices.Count;
					choices.Add(new Choice { Name = PlayItems.Name(k), Note = PlayItems.Note(game, k), Pick = () => st.item = k, Chosen = () => PlayItems.Slot(game, st) == k,
					                         Icon = () => Icons.Item(game, PlayItems.Keys[k]), Glyph = k == PlayItems.None ? "—" : null });
				}
				int[] toggles = PlayItems.Toggles(game);
				if (toggles.Length > 0) choices.Add(new Choice { Name = "ON / OFF", Note = "Use as many of these as you like.", Header = true });
				foreach (int id in toggles) {
					int k = id;
					choices.Add(new Choice { Name = PlayItems.Name(k), Note = PlayItems.Note(game, k), Toggle = true, Pick = () => PlayItems.Toggle(st, k),
					                         Chosen = () => (PlayItems.ToggleMask(game, st) & (1 << k)) != 0, Icon = () => Icons.Item(game, PlayItems.Keys[k]) });
				}
			} else if (tab == 2) {
				int n = Math.Max(1, game.Info.FxSkinCount);
				string own = game.FxSkinName(song.Info.FxSkin);
				if (game.HasData)
					choices.Add(new Choice { Name = "DEFAULT", Note = (GameText.FxSkin(game, 0) ?? "Use effects selected for each song.") + (own.Length > 0 ? "  (This song: " + own + ")" : ""),
					                         Pick = () => { st.hitEffects = 0; st.fxSkin = 0; },
					                         Chosen = () => st.hitEffects == 0 && st.fxSkin <= 0, Icon = () => Icons.FxSkin(game, song.Info.FxSkin), Glyph = "★" });
				for (int k = 1; k < n; k++) {
					int id = k;
					if (st.hitEffects == 0 && st.fxSkin == id) choice = choices.Count;
					choices.Add(new Choice { Name = game.FxSkinName(id), Note = GameText.FxSkin(game, id) ?? "Change the effect to " + game.FxSkinName(id) + ".", Pick = () => { st.hitEffects = 0; st.fxSkin = id; },
					                         Chosen = () => st.hitEffects == 0 && st.fxSkin == id, Icon = () => Icons.FxSkin(game, id) });
				}
				// no game's data: the game's effects are the skin's
				Func<bool> skinFx = () => st.hitEffects == 1 || (st.hitEffects == 0 && !game.HasData);
				if (skinFx()) choice = choices.Count;
				choices.Add(new Choice { Name = "SKIN", Note = "Use the skin's own effects.", Pick = () => st.hitEffects = 1, Chosen = skinFx, Glyph = "✦" });
				if (st.hitEffects == 2) choice = choices.Count;
				choices.Add(new Choice { Name = "NONE", Note = "Turn the effects off.", Pick = () => st.hitEffects = 2, Chosen = () => st.hitEffects == 2,
				                         Icon = () => Icons.FromGame(game, "2d_boost/skin/none"), Glyph = "∅" });
			} else if (tab == 3) {
				List<ArcadeSets.Set> arcade = ArcadeSets.Of(game);
				if (arcade.Count > 0) {
					// the arcade: its hit track always plays (muted by a miss); over it one of its tap sets (the
					// ad-lib's sound and a tap's when a press hits no mark), UGCC's sounds, or none
					for (int k = 0; k < arcade.Count; k++) {
						int id = k;
						if (st.hitSounds == 0 && Mathf.Clamp(st.seSet, 0, arcade.Count - 1) == id) choice = choices.Count;
						choices.Add(new Choice { Name = arcade[k].Name.ToUpperInvariant(), Note = GameText.SoundSet(game, k) ?? "Change the sound effect to " + arcade[k].Name + ".",
						                         Pick = () => { st.hitSounds = 0; st.seSet = id; },
						                         Chosen = () => st.hitSounds == 0 && Mathf.Clamp(st.seSet, 0, arcade.Count - 1) == id,
						                         Icon = () => Icons.SoundSet(game, arcade[id].Key) });
					}
				} else {
					string own = wwp && song.Info.SeSet >= 1 && song.Info.SeSet <= HitSounds.SetNames.Length ? HitSounds.SetNames[song.Info.SeSet - 1] : "";
					string note = wwp ? "Use sound effects selected for each song." + (own.Length > 0 ? "  (This song: " + own + ")" : "")
					            : !game.HasData ? "The song's own hit track when it has one, else UGCC's sounds." : "Use the song's own sound effects.";
					choices.Add(new Choice { Name = "DEFAULT", Note = note,
					                         Pick = () => { st.hitSounds = 0; st.seSet = 0; },
					                         Chosen = () => st.hitSounds == 0 && (!wwp || st.seSet <= 0), Icon = () => Icons.SoundSet(game, "se0000"), Glyph = "★" });
				}
				if (wwp) {
					for (int k = 1; k <= HitSounds.SetNames.Length; k++) {
						int id = k;
						if (st.hitSounds == 0 && st.seSet == id) choice = choices.Count;
						choices.Add(new Choice { Name = HitSounds.SetNames[id - 1], Note = "Change the sound effect to " + HitSounds.SetNames[id - 1] + ".", Pick = () => { st.hitSounds = 0; st.seSet = id; },
						                         Chosen = () => st.hitSounds == 0 && st.seSet == id, Icon = () => Icons.SoundSet(game, "se" + id.ToString("0000")) });
					}
				}
				if (st.hitSounds == 1) choice = choices.Count;
				choices.Add(new Choice { Name = "SKIN", Note = "Use the skin's own sound effects.",
				                         Pick = () => st.hitSounds = 1, Chosen = () => st.hitSounds == 1, Glyph = "♪" });
				// the sound packs (SoundPacks/: anyone's), each with its icon
				foreach (SoundPack pk in SoundPack.All()) {
					SoundPack p = pk;
					if (st.hitSounds == 3 && string.Equals(st.soundPack, p.Name, StringComparison.OrdinalIgnoreCase)) choice = choices.Count;
					choices.Add(new Choice { Name = p.Name.ToUpperInvariant(), Note = "Change the sound effect to " + p.Name + "." + (p.Author.Length > 0 ? "  (Sound pack by " + p.Author + ")" : ""),
					                         Pick = () => { st.hitSounds = 3; st.soundPack = p.Name; },
					                         Chosen = () => st.hitSounds == 3 && string.Equals(st.soundPack, p.Name, StringComparison.OrdinalIgnoreCase),
					                         Icon = () => p.Icon });
				}
				if (st.hitSounds == 2) choice = choices.Count;
				choices.Add(new Choice { Name = "NONE", Note = wwp ? "Turn the sound effects off." : "Turn the sound effects off. The song's own hit track still plays.", Pick = () => st.hitSounds = 2, Chosen = () => st.hitSounds == 2, Glyph = "∅" });
			}
		}

		/// <summary>(The autotest) show a tab as a player would.</summary>
		public void ShowTab(int t) { SetTab(t); }

		/// <summary>(The autotest) start as a player would: the card lit, then on.</summary>
		public void Confirm() { BeginStart(); }

		void MoveChoice(int d)
		{
			if (choices.Count == 0) return;
			int n = choice;
			do { n += d; } while (n >= 0 && n < choices.Count && choices[n].Header);
			if (n < 0 || n >= choices.Count) return;
			choice = n;
			MenuSounds.Play(MenuSounds.Se.Move);
		}

		/// <summary>Enter on a list tab: choose the row (switch an on / off one), a ring bursting from it.</summary>
		void PickChoice()
		{
			if (choice < 0 || choice >= choices.Count || choices[choice].Header) return;
			MenuSounds.Play(MenuSounds.Se.Decide);
			choices[choice].Pick();
			burstAt = Now;
			burstAtPos = lastChoicePos;
		}

		Vector2 lastChoicePos, lastCardPos;

		/// <summary>A tab's current value, for its label.</summary>
		string TabValue(int i)
		{
			switch (i) {
			case 0: return diffName(Slot) + (song.Info.HasStyle(1) ? (style == 0 ? "  STANDARD" : "  ACTIVE") : "");
			case 1: return PlayItems.Label(game, st);
			case 2: return st.hitEffects == 2 ? "NONE" : st.hitEffects == 1 || !game.HasData ? "SKIN" : st.fxSkin > 0 ? game.FxSkinName(st.fxSkin) : "DEFAULT";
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
				if (song.Info.HasChart(Slot)) { pick = 0f; MenuSounds.Play(MenuSounds.Se.Move); return; }
			}
			diff = was;
		}

		void SwapStyle()
		{
			if (!song.Info.HasStyle(1 - style)) return;
			MenuSounds.Play(MenuSounds.Se.Tab);
			style = 1 - style;
			Fix(1);
		}

		void BeginStart()
		{
			if (leaveAt >= 0f) return;
			MenuSounds.Play(MenuSounds.Se.Decide);
			leaveAt = Now;
			burstAt = Now;
			burstAtPos = lastCardPos;
		}

		public void Input(Keyboard kb, Gamepad pad)
		{
			// starting: nothing until the page has gone, then on
			if (leaveAt >= 0f) {
				if (Now - leaveAt >= LeaveSeconds) { leaveAt = -1f; if (Start != null) Start(Slot); }
				return;
			}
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
			if (back && Back != null) { MenuSounds.Play(MenuSounds.Se.Cancel); Back(); }
			else if (go && tab != 0) PickChoice();
			else if (go) BeginStart();
		}

		void Step(int d) { if (tab == 0) MoveDiff(d); else MoveChoice(d); }

		public void Draw(float t, float dt)
		{
			float u = Ui.Unit, W = Screen.width, H = Screen.height, now = Now, k = now - opened;
			bool gc4 = Ui.Gc4, tall = Ui.Tall;
			float leave = leaveAt >= 0f ? Mathf.Clamp01((now - leaveAt) / LeaveSeconds) : 0f;
			pick = Mathf.Min(1f, pick + dt * 7f);
			Ui.Page(t);
			Ui.Wash(k);
			Ui.Navigator(u, k);
			float y = Ui.Header("SELECT MODE", game.KindName.ToUpperInvariant(), u, k, Ui.Tune);

			// the song's band
			float by = y + 18 * u;
			float ba = Motion.Card(k);
			using (Ui.Layer(ba, new Vector2((1f - ba) * -50f * u, 0f))) by = Ui.SongBand(song, by, u);

			// the tabs (the arcade's chevrons between them) and the autoplay switch
			float tabY = by + 14 * u, tabH = (gc4 ? 64f : 70f) * u;
			float tw = Mathf.Min(300 * u, (W - 80 * u - 180 * u) / TabCount - 14 * u);
			string[] names = gc4 ? TabNamesGc4 : TabNamesGc3;
			using (Ui.Fade(Motion.Tabs(k) * (1f - leave))) {
				for (int i = 0; i < TabCount; i++) {
					Rect r = new Rect(40 * u + i * (tw + 18 * u), tabY, tw, tabH);
					bool on = i == tab;
					Ui.Tab(r, names[i], on, u, TabValue(i), i == 0 ? Color.Lerp(Ui.DiffColor(diff), Color.black, gc4 ? 0.1f : 0.3f) : default(Color));
					if (on && i + 1 < TabCount && !gc4)
						Ui.Text(new Rect(r.xMax - 4 * u, r.y, 26 * u, r.height), "»", 26 * u, Ui.Orange, TextAnchor.MiddleCenter, true);
					if (GUI.Button(r, GUIContent.none, GUIStyle.none) && i != tab && leaveAt < 0f) SetTab(i);
				}
				Rect ar = new Rect(W - 170 * u, tabY + 10 * u, 140 * u, tabH - 20 * u);
				Ui.Tab(ar, "AUTOPLAY " + (st.autoplay ? "ON" : "OFF"), st.autoplay, u);
				if (GUI.Button(ar, GUIContent.none, GUIStyle.none) && leaveAt < 0f) st.autoplay = !st.autoplay;
			}

			string legend, more, say;
			if (tab == 0) {
				legend = "[↑↓ W S|DPadUD] Select   [←→ A D|DPadLR] Tabs   [Enter F J|South] Confirm   [Esc|East] Back";
				more = (song.Info.HasStyle(1) ? "[F2|LB RB] chart set   " : "") + "[Tab|West] autoplay   [O|View] options";
				say = "Select a difficulty level.";
			} else {
				legend = "[↑↓ W S|DPadUD] Select   [←→ A D|DPadLR] Tabs   [Enter F J|South] " + (tab == 1 && PlayItems.Toggles(game).Length > 0 ? "Toggle setting" : "Confirm") + "   [Esc|East] Back";
				more = "Back on DIFFICULTY, [Enter|South] starts the song.   [Tab|West] autoplay   [O|View] options";
				say = tab == 1 ? "Select an item to use." : tab == 2 ? "Select a skin for the hit effects." : "Select a sound effect.";
			}
			if (st.autoplay) say += "      AUTOPLAY is on: this play won't be saved.";
			float top = tabY + tabH + 30 * u, bottom = Ui.HelpBarTop(legend, more, u) - 22 * u;

			// the tab's content, sliding in from the left as the tab is picked
			float ca = Motion.Out(now - tabAt, 0f, 0.22f) * Motion.Row(k, 1);
			using (Ui.Layer(ca * (1f - Mathf.Clamp01((leave - 0.5f) * 2f)), new Vector2((1f - ca) * -70f * u, 0f))) {
				if (tab != 0) {
					float lw = Mathf.Min(W - 120 * u, 900 * u);
					DrawList(new Rect(gc4 ? 30 * u : (W - lw) * 0.5f, top, lw, bottom - top), u, dt, gc4, t);
				} else {
					Cards(top, bottom, u, t, leave);
				}
			}
			// a choice ringing out
			float bp = (now - burstAt) / 0.45f;
			if (bp > 0f && bp < 1f) Ui.Burst(burstAtPos, bp, 20 * u, 160 * u, Theme.Chevron, u);

			Ui.HelpBar(say, legend, more, u, k);
			if (leave > 0.5f) Ui.WashOut((leave - 0.5f) / 0.5f);
		}

		/// <summary>The four charts' cards, the chosen one larger (GC4: shifted out and lit in its colour).</summary>
		void Cards(float top, float bottom, float u, float t, float leave)
		{
			float W = Screen.width;
			float gap = 16 * u, cw = Mathf.Min(W - 120 * u, 820 * u), ch = Mathf.Min(130 * u, (bottom - top - 3 * gap) / 4.22f);
			float cx = (W - cw) * 0.5f, cy = top;
			if (Ui.Gc4) cx = Mathf.Max(40 * u, W * 0.06f);
			for (int d = 0; d < 4; d++) {
				int slot = style * 4 + d;
				bool on = d == diff, has = song.Info.HasChart(slot);
				float grow = on ? Mathf.SmoothStep(0f, 1f, pick) : 0f;
				float h = ch * (1f + 0.22f * grow), w = cw * (1f + 0.08f * grow);
				Rect r = new Rect(cx - 50 * u * grow, cy, w, h);
				Card(r, slot, on, has, u, t);
				if (on) {
					lastCardPos = new Vector2(r.x + r.width * 0.3f, r.center.y);
					// starting: the card flashes in the accent, then the light sweeps over it
					if (leave > 0f) {
						Ui.Fill(r, Theme.A(Theme.Chevron, 0.55f * Mathf.Sin(Mathf.Clamp01(leave * 2.2f) * Mathf.PI)));
						Ui.Flash(r, leave * 1.6f);
					}
				}
				if (has && GUI.Button(r, GUIContent.none, GUIStyle.none) && leaveAt < 0f) {
					if (on) BeginStart();
					else { diff = d; pick = 0f; }
				}
				cy += h + gap;
			}
		}

		/// <summary>A tab's list: a row per choice, the chosen one marked; GC4 opens the row under the
		/// cursor to show its note, GC3 shows the note beside each name.</summary>
		void DrawList(Rect area, float u, float dt, bool gc4, float t)
		{
			float rowH = (gc4 ? 50f : 58f) * u, gap = 8 * u, openH = gc4 ? 40f * u : 0f;
			int visible = Mathf.Max(1, (int)((area.height - openH) / (rowH + gap)));
			float target = Mathf.Clamp(choice - visible * 0.4f, 0, Mathf.Max(0, choices.Count - visible));
			listScroll = Motion.Toward(listScroll, target, dt, 0.06f);
			if (Mathf.Abs(listScroll - target) < 0.002f) listScroll = target;
			UnityEngine.Event ev = UnityEngine.Event.current;
			if (ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition)) { MoveChoice(ev.delta.y > 0 ? 1 : -1); ev.Use(); }
			if (gc4) {
				// the rail down the list's left, its mark at the cursor
				Ui.Fill(new Rect(area.x - 14 * u, area.y, 3 * u, area.height), Theme.A(Theme.Difficulty3, 0.8f));
			}
			int first = Mathf.Max(0, (int)listScroll - 1), last = Mathf.Min(choices.Count, (int)listScroll + visible + 2);
			for (int k = first; k < last; k++) {
				float yy = area.y + (k - listScroll) * (rowH + gap);
				if (gc4 && k > choice) yy += openH;
				bool on = k == choice;
				float h = on ? rowH + openH : rowH;
				Rect r = new Rect(area.x, yy, area.width, h);
				if (r.y < area.y - 1f || r.yMax > area.yMax + 1f) continue;
				Choice c = choices[k];
				if (c.Header) {
					Rect hb = new Rect(r.x, r.y + 8 * u, r.width * 0.8f, r.height - 16 * u);
					Ui.HGrad(hb, Theme.FolderLeft, Theme.FolderRight);
					if (Theme.FolderFrame.a > 0.003f) Ui.Frame(hb, Theme.FolderFrame, 1.5f * u);
					Ui.Text(new Rect(r.x + 18 * u, r.y, r.width, r.height), c.Name + "      " + c.Note, 22 * u, Theme.FolderText, TextAnchor.MiddleLeft, true, 1.5f * u, Theme.FolderTextRim);
					continue;
				}
				bool chosen = c.Chosen != null && c.Chosen();
				if (gc4) ChoiceGc4(r, c, on, chosen, u, t, rowH);
				else ChoiceGc3(r, c, on, chosen, u);
				if (GUI.Button(r, GUIContent.none, GUIStyle.none) && leaveAt < 0f) {
					if (on) PickChoice();
					else choice = k;
				}
			}
		}

		void ChoiceGc3(Rect r, Choice c, bool on, bool chosen, float u)
		{
			if (on) {
				Ui.HGrad(new Rect(r.x - 4 * u, r.y - 4 * u, r.width + 8 * u, r.height + 8 * u), Theme.RowGlow, Theme.A(Theme.RowGlow, 0.35f));
				Ui.HGrad(r, Theme.RowOnLeft, Theme.RowOnRight);
			} else {
				Ui.HGrad(r, Theme.RowLeft, Theme.RowRight);
			}
			Ui.Frame(r, on ? Theme.RowOnFrame : Theme.RowFrame, 2f * u);
			// the mark: a filled dot for the chosen one, ON / OFF for a switch
			Rect mk = new Rect(r.x + 12 * u, r.y, 64 * u, r.height);
			Mark(mk, r, c, chosen, u, Theme.RowText);
			if (on) lastChoicePos = new Vector2(mk.x + 20 * u, r.center.y);
			float isz = r.height - 8 * u;
			Rect ic = new Rect(mk.xMax - 2 * u, r.y + 4 * u, isz, isz);
			IconOf(ic, c, u);
			float nx = ic.xMax + 10 * u, nw = r.width * 0.3f;
			Ui.Fit(new Rect(nx, r.y, nw - 10 * u, r.height), c.Name, 26 * u, Theme.RowText, TextAnchor.MiddleLeft, true, 1.5f * u, Theme.RowTextRim);
			Ui.Fit(new Rect(nx + nw, r.y, r.xMax - nx - nw - 16 * u, r.height), c.Note, 19 * u, on ? Theme.CardText : Theme.TextDim, TextAnchor.MiddleLeft);
		}

		/// <summary>GC4's row: lavender with the name in the pixel font; the row under the cursor cream,
		/// reaching further right to a point, its note on a second line.</summary>
		void ChoiceGc4(Rect r, Choice c, bool on, bool chosen, float u, float t, float rowH)
		{
			Rect head = new Rect(r.x, r.y, r.width, rowH);
			if (on) {
				Rect wide = new Rect(r.x - 10 * u, r.y, r.width + 70 * u, r.height);
				float tip = 36 * u;
				Ui.Quad(new Vector2(wide.x, wide.y), new Vector2(wide.xMax - tip, wide.y), new Vector2(wide.xMax - tip, wide.yMax), new Vector2(wide.x, wide.yMax),
				        Theme.RowOnLeft, Theme.RowOnRight, Theme.RowOnRight, Theme.RowOnLeft);
				Ui.Triangle(new Vector2(wide.xMax - tip, wide.y), new Vector2(wide.xMax, wide.center.y), new Vector2(wide.xMax - tip, wide.yMax), Theme.RowOnRight);
				Ui.Fill(new Rect(wide.x, wide.y, 4 * u, wide.height), Theme.RowOnFrame);
				float bob = Mathf.Sin(t * 5f) * 3f * u;
				Ui.Chevron(new Vector2(r.x + r.width * 0.7f, r.y - 10 * u - bob), 26 * u, 10 * u, true, Theme.Difficulty3, 3f * u);
				Ui.Chevron(new Vector2(r.x + r.width * 0.7f, r.yMax + 10 * u + bob), 26 * u, 10 * u, false, Theme.Difficulty3, 3f * u);
			} else {
				Ui.HGrad(r, Theme.RowLeft, Theme.RowRight);
				Ui.Frame(r, Theme.A(Theme.RowFrame, 0.6f), Mathf.Max(1f, u));
			}
			float isz = rowH - 12 * u;
			Rect ic = new Rect(r.x + 12 * u, r.y + 6 * u, isz, isz);
			IconOf(ic, c, u);
			if (on) lastChoicePos = ic.center;
			Color ink = on ? Theme.CardTitle : Theme.CardText;
			string name = c.Name.ToUpperInvariant();
			float nh = rowH * 0.42f, nx = ic.xMax + 16 * u;
			float room = r.width - (nx - r.x) - 110 * u, nw = DotFont.Width(name, nh);
			if (nw > room && nw > 0f) nh *= room / nw;
			DotFont.Draw(nx, r.y + rowH * 0.5f, nh, name, ink, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			// the mark at the right: ON / OFF for a switch, a dot for the one in use
			Rect mk = new Rect(r.xMax - 90 * u, r.y, 76 * u, rowH);
			Mark(mk, head, c, chosen, u, ink);
			if (on && !string.IsNullOrEmpty(c.Note))
				Ui.Fit(new Rect(nx, r.y + rowH - 4 * u, r.width - (nx - r.x), r.height - rowH), c.Note, 20 * u, Theme.CardText, TextAnchor.MiddleLeft);
		}

		static void Mark(Rect mk, Rect row, Choice c, bool chosen, float u, Color ink)
		{
			if (c.Toggle) {
				Rect pill = new Rect(mk.x, row.center.y - 14 * u, 58 * u, 28 * u);
				Ui.Fill(pill, chosen ? Theme.Accent : Theme.A(Theme.PanelBottom, 0.55f));
				Ui.Text(pill, chosen ? "ON" : "OFF", 16 * u, Theme.PanelText, TextAnchor.MiddleCenter, true);
			} else {
				Ui.Ring(new Vector2(mk.x + 20 * u, row.center.y), 11 * u, 2.5f * u, ink);
				if (chosen) Ui.Disc(new Vector2(mk.x + 20 * u, row.center.y), 6.5f * u, ink);
			}
		}

		void IconOf(Rect ic, Choice c, float u)
		{
			Texture2D tex = c.Icon != null ? c.Icon() : null;
			string glyph = c.Glyph ?? Icons.Initials(c.Name);
			Icons.DrawOr(ic, tex, glyph, c.Name == "NONE" || c.Glyph == "—" ? new Color(0.55f, 0.53f, 0.58f) : Icons.ColorFor(c.Name), u);
		}

		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		/// <summary>A chart's level in block digits with a shadow (they sit on light strips).</summary>
		public static void Level(float x, float y, float h, int level) { Level(x, y, h, level, Theme.TextShadow); }

		public static void Level(float x, float y, float h, int level, Color shadow)
		{
			DotFont.Draw(x + h * 0.07f, y + h * 0.07f, h, level.ToString(), shadow, DotFont.Style.Blocks, TextAnchor.MiddleRight);
			DotFont.Draw(x, y, h, level.ToString(), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleRight);
		}

		void Card(Rect r, int slot, bool on, bool has, float u, float t)
		{
			Color dc = Ui.DiffColor(slot & 3);
			bool gc4 = Ui.Gc4;
			if (on) {
				float glow = 0.35f + 0.15f * Mathf.Sin(t * 4f);
				Ui.HGrad(new Rect(r.x + r.width * 0.25f, r.y - 8 * u, r.width * 0.8f, r.height + 16 * u), Theme.A(Theme.RowGlow, glow / 0.55f), Theme.A(Theme.RowGlow, 0f));
			}
			// the back (GC4: lit in the chart's colour when chosen), the coloured strip, the dark panel
			Rect back = new Rect(r.x, r.y, r.width * 0.9f, r.height * 0.9f);
			if (gc4 && on) Ui.HGrad(back, Color.Lerp(dc, Color.white, 0.2f), Theme.A(Color.Lerp(dc, Color.white, 0.5f), 0.85f));
			else Ui.HGrad(back, Theme.A(Theme.RowLeft, has ? 0.9f : 0.35f), Theme.A(Theme.RowRight, has ? 0.9f : 0.35f));
			Ui.Frame(back, Theme.A(Theme.RowFrame, has ? 0.9f : 0.3f), 2f * u);
			Rect strip = new Rect(r.x, r.y, r.width * 0.45f, r.height * 0.4f);
			if (gc4) Ui.Slant(strip, -20 * u, has ? dc : Theme.A(Theme.TabOffTop, 0.5f), has ? Theme.A(Color.Lerp(dc, Color.white, 0.3f), 0.9f) : Theme.A(Theme.TabOffTop, 0.3f));
			else Ui.Slant(strip, -20 * u, has ? Color.Lerp(dc, Color.white, on ? 0f : 0.2f) : Theme.A(Theme.TabOffTop, 0.5f), new Color(1f, 1f, 1f, 0.15f));
			string name = diffName(slot);
			int paren = name.IndexOf(" (");
			if (paren > 0) name = name.Substring(0, paren);
			name = name.Substring(0, 1) + name.Substring(1).ToLowerInvariant();
			Ui.Text(new Rect(r.x + 12 * u, r.y, strip.width, strip.height), name, strip.height * 0.66f, Color.white, TextAnchor.MiddleLeft, true, 2f * u,
			        gc4 ? Theme.A(Color.Lerp(dc, Color.black, 0.45f), 0.9f) : Theme.TitleRim);
			if (has) Level(r.x + strip.width * 0.95f, strip.center.y, strip.height * 0.7f, song.Info.Level(slot), gc4 ? Theme.A(Color.Lerp(dc, Color.black, 0.55f), 0.85f) : Theme.TextShadow);
			if (!has) {
				Ui.Text(new Rect(r.x, r.y + r.height * 0.4f, r.width * 0.9f, r.height * 0.5f), "No chart", 22 * u, Theme.TextDim, TextAnchor.MiddleCenter);
				return;
			}
			Rect panel = new Rect(r.x + r.width * 0.08f, r.y + r.height * 0.34f, r.width * 0.9f, r.height * 0.66f);
			Ui.Slant(panel, -26 * u, Theme.PanelTop, Theme.PanelBottom);
			ChartRecord cr = rec.Get(game, song, slot);
			float lh = panel.height * 0.42f, lx = panel.x + 40 * u;
			Ui.Text(new Rect(lx, panel.y + panel.height * 0.08f, 180 * u, lh), "High Score", lh * 0.62f, Theme.PanelLabel, TextAnchor.MiddleRight);
			Ui.Text(new Rect(lx, panel.y + panel.height * 0.5f, 180 * u, lh), "Max Chain", lh * 0.62f, Theme.PanelLabel, TextAnchor.MiddleRight);
			float dx = lx + 200 * u;
			DotFont.Draw(dx, panel.y + panel.height * 0.08f + lh * 0.5f, lh * 0.62f, cr != null && cr.score > 0 ? Ui.Grouped(cr.score) : "-----", Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			DotFont.Draw(dx, panel.y + panel.height * 0.5f + lh * 0.5f, lh * 0.62f, cr != null && cr.maxChain > 0 ? Ui.Grouped(cr.maxChain) : "--", Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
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
