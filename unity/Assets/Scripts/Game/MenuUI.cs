// MenuUI.cs -- one small menu system for the pause screen and the options:
// a list of rows (a label, a value, left / right to change it, Enter to act),
// optional tabs, driven by the mouse, the keyboard or a gamepad alike --
// arrows / W S, Enter / Space, Escape / Backspace, Q E or the shoulders for
// tabs; held directions repeat.  Drawn with IMGUI through Hud's text helpers.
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

		float repeatAt;
		int repeatDir;
		Vector2 scroll;

		/// <summary>Keyboard / gamepad for one frame.</summary>
		public MenuResult Input(Keyboard kb, Gamepad pad)
		{
			if (Overlay != null) return MenuResult.None;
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
				Sel = 0;
				if (TabChanged != null) TabChanged(Tab);
			}
			if (Items.Count > 0) {
				Sel = Mathf.Clamp(Sel, 0, Items.Count - 1);
				MenuRow it = Items[Sel];
				if (h != 0 && it.Adjust != null && !it.Disabled) it.Adjust(h);
				if (act && it.Activate != null && !it.Disabled) it.Activate();
			}
			return back ? MenuResult.Back : MenuResult.None;
		}

		void Move(int d)
		{
			if (Items.Count == 0) return;
			for (int k = 0; k < Items.Count; k++) {
				Sel = (Sel + d + Items.Count) % Items.Count;
				if (!Items[Sel].Disabled) break;
			}
		}

		/// <summary>Draw in `area` (GUI space); u = one unit of a 1080-px-tall screen.</summary>
		public void Draw(Rect area, float u)
		{
			Hud.Box(area, new Color(0.02f, 0.025f, 0.05f, 0.92f));
			Hud.Box(new Rect(area.x, area.y, area.width, 3 * u), new Color(0.3f, 0.85f, 1f, 0.9f));
			float x = area.x + 40 * u, w = area.width - 80 * u, y = area.y + 24 * u;
			Hud.Text(new Rect(x, y, w, 60 * u), Title, (int)(44 * u), Color.white, TextAnchor.MiddleLeft, FontStyle.BoldAndItalic, 0f);
			y += 70 * u;
			if (Tabs != null && Tabs.Length > 1) {
				float tw = w / Tabs.Length;
				for (int i = 0; i < Tabs.Length; i++) {
					Rect tr = new Rect(x + i * tw, y, tw - 8 * u, 50 * u);
					Hud.Box(tr, i == Tab ? new Color(0.3f, 0.85f, 1f, 0.35f) : new Color(1f, 1f, 1f, 0.06f));
					if (GUI.Button(tr, GUIContent.none, GUIStyle.none)) { Tab = i; Sel = 0; if (TabChanged != null) TabChanged(Tab); }
					Hud.Text(tr, Tabs[i], (int)(26 * u), i == Tab ? Color.white : new Color(0.7f, 0.75f, 0.85f), TextAnchor.MiddleCenter, FontStyle.Bold, 0f);
				}
				y += 66 * u;
			}
			float rowH = 58 * u, listH = area.yMax - y - 70 * u;
			float contentH = Items.Count * rowH;
			// keep the selection in view
			float selTop = Sel * rowH;
			if (selTop < scroll.y) scroll.y = selTop;
			if (selTop + rowH > scroll.y + listH) scroll.y = selTop + rowH - listH;
			scroll = GUI.BeginScrollView(new Rect(x, y, w, listH), scroll, new Rect(0, 0, w - 20 * u, Mathf.Max(contentH, listH)), GUIStyle.none, GUIStyle.none);
			for (int i = 0; i < Items.Count; i++) {
				MenuRow it = Items[i];
				Rect r = new Rect(0, i * rowH, w - 20 * u, rowH - 6 * u);
				if (i == Sel) Hud.Box(r, new Color(0.25f, 0.55f, 1f, 0.35f));
				Color lc = it.Disabled ? new Color(0.5f, 0.5f, 0.55f) : Color.white;
				Hud.Text(new Rect(r.x + 18 * u, r.y, r.width * 0.6f, r.height), it.Label, (int)(28 * u), lc, TextAnchor.MiddleLeft, FontStyle.Normal, 0f);
				if (it.Value != null) {
					string v = it.Value();
					if (it.Adjust != null) v = "◀  " + v + "  ▶";
					Hud.Text(new Rect(r.x + r.width * 0.45f, r.y, r.width * 0.55f - 18 * u, r.height), v, (int)(28 * u), new Color(0.6f, 0.9f, 1f), TextAnchor.MiddleRight, FontStyle.Bold, 0f);
				}
				if (!it.Disabled && GUI.Button(r, GUIContent.none, GUIStyle.none)) {
					Sel = i;
					// a click on the value's left / right third steps it; elsewhere it activates
					UnityEngine.Event ev = UnityEngine.Event.current;
					if (it.Adjust != null && ev.mousePosition.x > r.x + r.width * 0.45f)
						it.Adjust(ev.mousePosition.x < r.x + r.width * 0.72f ? -1 : 1);
					else if (it.Activate != null) it.Activate();
				}
			}
			GUI.EndScrollView();
			Hud.Text(new Rect(x, area.yMax - 56 * u, w, 40 * u), Hint, (int)(20 * u), new Color(0.6f, 0.65f, 0.75f), TextAnchor.MiddleLeft, FontStyle.Normal, 0f);
			if (Overlay != null) {
				Hud.Box(area, new Color(0f, 0f, 0f, 0.7f));
				Hud.Text(area, Overlay, (int)(34 * u), Color.white, TextAnchor.MiddleCenter, FontStyle.Bold, 0f);
			}
		}
	}
}
