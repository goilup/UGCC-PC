// MenuUI.cs -- one small menu system for the pause screen and the options:
// a list of rows (a label, a value, left / right to change it, Enter to act),
// optional tabs, driven by the mouse, the keyboard or a gamepad alike --
// arrows / W S, Enter / Space, Escape / Backspace, Q E or the shoulders for
// tabs; held directions repeat.  Drawn in the menus' look with Ui's kit (the
// skin's font, its page, title band, tabs and rows), as SELECT MUSIC is.  A
// tab may show a page of its own (Page: the CONTROLS page) in place of the
// rows.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ugcc
{
	public sealed class MenuRow
	{
		public string Label;
		public Func<string> Value;          // null: an action row
		public Action<int> Adjust;          // left / right (-1 / +1); null: fixed
		public Action Activate;             // Enter / click
		public bool Disabled;

		public static MenuRow Act(string label, Action a) { return new MenuRow { Label = label, Activate = a }; }

		public static MenuRow Toggle(string label, Func<bool> get, Action<bool> set)
		{
			return new MenuRow {
				Label = label, Value = () => get() ? "ON" : "OFF",
				Adjust = d => set(!get()), Activate = () => set(!get())
			};
		}

		public static MenuRow Choice(string label, Func<string> value, Action<int> step)
		{
			return new MenuRow { Label = label, Value = value, Adjust = step, Activate = () => step(1) };
		}
	}

	public enum MenuResult { None, Back }

	public sealed class MenuList
	{
		public string Title = "";
		public string Hint = "";
		public string[] Tabs;
		public int Tab;
		public Action<int> TabChanged;
		public List<MenuRow> Items = new List<MenuRow>();
		public int Sel;
		public string Overlay;              // a modal message (e.g. "press a key"); input is left alone
		public IMenuPage Page;              // drawn in place of the rows (null: the rows)

		float repeatAt;
		int repeatDir, top;                 // top: the first row shown

		/// <summary>Keyboard / gamepad for one frame.</summary>
		public MenuResult Input(Keyboard kb, Gamepad pad)
		{
			if (Overlay != null) return MenuResult.None;
			if (Page != null && Page.Input(kb, pad)) return MenuResult.None;
			int v = 0, h = 0, tab = 0;
			bool act = false, back = false;
			if (kb != null) {
				if (kb.upArrowKey.isPressed || kb.wKey.isPressed) v = -1;
				if (kb.downArrowKey.isPressed || kb.sKey.isPressed) v = 1;
				if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) h = -1;
				if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) h = 1;
				if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) act = true;
				if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) back = true;
				if (kb.qKey.wasPressedThisFrame || kb.pageUpKey.wasPressedThisFrame) tab = -1;
				if (kb.eKey.wasPressedThisFrame || kb.pageDownKey.wasPressedThisFrame) tab = 1;
			}
			if (pad != null) {
				Vector2 s = pad.leftStick.ReadValue();
				if (pad.dpad.up.isPressed || s.y > 0.6f) v = -1;
				if (pad.dpad.down.isPressed || s.y < -0.6f) v = 1;
				if (pad.dpad.left.wasPressedThisFrame) h = -1;
				if (pad.dpad.right.wasPressedThisFrame) h = 1;
				if (pad.buttonSouth.wasPressedThisFrame) act = true;
				if (pad.buttonEast.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) back = true;
				if (pad.leftShoulder.wasPressedThisFrame) tab = -1;
				if (pad.rightShoulder.wasPressedThisFrame) tab = 1;
			}
			// vertical: a press moves at once, a hold repeats
			float now = Time.unscaledTime;
			if (v != 0) {
				if (v != repeatDir) { Move(v); repeatDir = v; repeatAt = now + 0.38f; }
				else if (now >= repeatAt) { Move(v); repeatAt = now + 0.07f; }
			} else {
				repeatDir = 0;
			}
			if (tab != 0 && Tabs != null && Tabs.Length > 1) {
				Tab = (Tab + tab + Tabs.Length) % Tabs.Length;
				MenuSounds.Play(MenuSounds.Se.Tab);
				Sel = 0;
				if (TabChanged != null) TabChanged(Tab);
			}
			if (Items.Count > 0) {
				Sel = Mathf.Clamp(Sel, 0, Items.Count - 1);
				MenuRow it = Items[Sel];
				if (h != 0 && it.Adjust != null && !it.Disabled) { it.Adjust(h); MenuSounds.Play(MenuSounds.Se.Move); }
				if (act && it.Activate != null && !it.Disabled) { MenuSounds.Play(MenuSounds.Se.Decide); it.Activate(); }
			}
			if (back) MenuSounds.Play(MenuSounds.Se.Cancel);
			return back ? MenuResult.Back : MenuResult.None;
		}

		void Move(int d)
		{
			if (Items.Count == 0) return;
			int was = Sel;
			for (int k = 0; k < Items.Count; k++) {
				Sel = (Sel + d + Items.Count) % Items.Count;
				if (!Items[Sel].Disabled) break;
			}
			if (Sel != was) MenuSounds.Play(MenuSounds.Se.Move);
		}

		/// <summary>Draw in `area` (GUI space); u = the menus' unit (Ui.Unit).</summary>
		public void Draw(Rect area, float u)
		{
			// the panel: the menus' page in a frame, the title band across its top (as SELECT MUSIC's)
			Ui.Fill(new Rect(area.x + 8 * u, area.y + 10 * u, area.width, area.height), new Color(0f, 0f, 0f, 0.3f));
			Ui.VGrad(new Rect(area.x, area.y, area.width, area.height * 0.5f), Theme.PageTop, Theme.PageMiddle);
			Ui.VGrad(new Rect(area.x, area.center.y, area.width, area.height * 0.5f), Theme.PageMiddle, Theme.PageBottom);
			Ui.Frame(area, Theme.HeaderLines, 2f * u);
			float by = area.y + 18 * u, bh = 64 * u;
			if (Ui.Gc4) {
				// the dark band, the title at its right
				Ui.HGrad(new Rect(area.x, by, area.width * 0.45f, bh), Theme.HeaderLeft, Theme.HeaderMiddle);
				Ui.HGrad(new Rect(area.x + area.width * 0.45f, by, area.width * 0.55f, bh), Theme.HeaderMiddle, Theme.HeaderRight);
				Ui.Fill(new Rect(area.x, by, area.width, 1.5f * u), Theme.HeaderLines);
				Ui.Fill(new Rect(area.x, by + bh - 1.5f * u, area.width, 1.5f * u), Theme.A(Theme.HeaderLines, 0.55f));
				Ui.Text(new Rect(area.x + 28 * u, by, area.width - 56 * u, bh), Title, 42 * u, Theme.HeaderText, TextAnchor.MiddleRight);
			} else {
				Ui.HGrad(new Rect(area.x, by, area.width * 0.62f, bh), Theme.HeaderLeft, Theme.HeaderMiddle);
				Ui.HGrad(new Rect(area.x + area.width * 0.62f, by, area.width * 0.38f, bh), Theme.HeaderMiddle, Theme.HeaderRight);
				Ui.Fill(new Rect(area.x, by - 3 * u, area.width, 2 * u), Theme.HeaderLines);
				Ui.Fill(new Rect(area.x, by + bh + 2 * u, area.width, 2 * u), Theme.A(Theme.HeaderLines, 0.75f));
				Ui.Shadowed(new Rect(area.x + 28 * u, by, area.width - 56 * u, bh), Title, 44 * u, Theme.HeaderText, TextAnchor.MiddleLeft, false, false, 2f * u);
			}
			// which build (bug reports): across from the title
			Ui.Text(new Rect(area.x + 28 * u, by, area.width - 56 * u, bh), BuildInfo.Full, 15 * u, Theme.A(Theme.HeaderText, 0.6f), Ui.Gc4 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
			float x = area.x + 30 * u, w = area.width - 60 * u, y = by + bh + 20 * u;
			if (Tabs != null && Tabs.Length > 1) {
				float tw = w / Tabs.Length;
				for (int i = 0; i < Tabs.Length; i++) {
					Rect tr = new Rect(x + i * tw + (Ui.Gc4 ? 14 * u : 0f), y, tw - (Ui.Gc4 ? 34 : 6) * u, 46 * u);
					Ui.Tab(tr, Tabs[i], i == Tab, u);
					if (GUI.Button(tr, GUIContent.none, GUIStyle.none)) { if (Tab != i) MenuSounds.Play(MenuSounds.Se.Tab); Tab = i; Sel = 0; top = 0; if (TabChanged != null) TabChanged(Tab); }
				}
				y += 62 * u;
			}
			Rect list = new Rect(x, y, w, area.yMax - y - 64 * u);
			string hint = Page != null ? Page.Hint : Hint;
			if (Page != null) {
				Page.Draw(list, u);
			} else {
				float rowH = 54 * u;
				int shown = Mathf.Max(1, (int)(list.height / rowH));
				// keep the selection in view; the wheel scrolls
				if (Sel < top) top = Sel;
				if (Sel >= top + shown) top = Sel - shown + 1;
				UnityEngine.Event ev = UnityEngine.Event.current;
				if (ev.type == EventType.ScrollWheel && list.Contains(ev.mousePosition)) { top += ev.delta.y > 0 ? 1 : -1; ev.Use(); }
				top = Mathf.Clamp(top, 0, Mathf.Max(0, Items.Count - shown));
				for (int i = top; i < Items.Count && i < top + shown; i++) {
					MenuRow it = Items[i];
					Rect r = new Rect(list.x, list.y + (i - top) * rowH, list.width - 14 * u, rowH - 8 * u);
					bool on = i == Sel;
					float a = it.Disabled ? 0.45f : 1f;
					if (on) {
						Ui.HGrad(new Rect(r.x - 4 * u, r.y - 4 * u, r.width + 8 * u, r.height + 8 * u), Theme.RowGlow, Theme.A(Theme.RowGlow, 0.35f));
						Ui.HGrad(r, Theme.RowOnLeft, Theme.RowOnRight);
					} else {
						Ui.HGrad(r, Theme.A(Theme.RowLeft, a), Theme.A(Theme.RowRight, a));
					}
					Ui.Frame(r, on ? Theme.RowOnFrame : Theme.A(Theme.RowFrame, a), 2f * u);
					Ui.Fit(new Rect(r.x + 18 * u, r.y, r.width * 0.58f - 18 * u, r.height), it.Label, 25 * u, Theme.A(Theme.RowText, a), TextAnchor.MiddleLeft, true, 1.5f * u, Theme.A(Theme.RowTextRim, a));
					if (it.Value != null) {
						string v = it.Value();
						if (it.Adjust != null) v = "◀  " + v + "  ▶";
						Ui.Fit(new Rect(r.x + r.width * 0.45f, r.y, r.width * 0.55f - 18 * u, r.height), v, 25 * u, Theme.A(Theme.RowText, a), TextAnchor.MiddleRight, true, 1.5f * u, Theme.A(Theme.RowTextRim, a));
					}
					if (!it.Disabled && GUI.Button(r, GUIContent.none, GUIStyle.none)) {
						Sel = i;
						// a click on the value's left / right third steps it; elsewhere it activates
						if (it.Adjust != null && ev.mousePosition.x > r.x + r.width * 0.45f) {
							it.Adjust(ev.mousePosition.x < r.x + r.width * 0.72f ? -1 : 1);
							MenuSounds.Play(MenuSounds.Se.Move);
						} else if (it.Activate != null) {
							MenuSounds.Play(MenuSounds.Se.Decide);
							it.Activate();
						}
					}
				}
				// the scroll bar, when the rows do not all fit
				if (Items.Count > shown) {
					Rect bar = new Rect(list.xMax - 8 * u, list.y, 6 * u, shown * rowH - 8 * u);
					Ui.Fill(bar, Theme.A(Theme.RowFrame, 0.25f));
					Ui.Fill(new Rect(bar.x, bar.y + bar.height * top / Items.Count, bar.width, bar.height * shown / Items.Count), Theme.RowFrame);
				}
			}
			Prompts.Draw(new Rect(x, area.yMax - 54 * u, w, 40 * u), hint, 20 * u, Theme.TextDim);
			if (Overlay != null) {
				Ui.Fill(area, new Color(0f, 0f, 0f, 0.45f));
				Rect c = new Rect(area.x + 40 * u, area.center.y - 130 * u, area.width - 80 * u, 260 * u);
				Ui.VGrad(c, Theme.CardTop, Theme.CardBottom);
				Ui.Frame(c, Theme.CardFrame, 3f * u);
				Ui.Text(c, Overlay, 30 * u, Theme.CardText, TextAnchor.MiddleCenter, true);
			}
		}
	}
}
