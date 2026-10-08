// ControlsPage.cs -- OPTIONS -> CONTROLS: the two hands' roles in a grid (LEFT
// and RIGHT: press, up, down, left, right, stick) under pictures of a gamepad
// and a keyboard on which every control shows what it does -- coloured by its
// hand (both colours when it serves both), marked ● press, ↑ ↓ ← → direction,
// ◎ stick -- and the chosen role's controls ringed.  Binding: click a control
// on a picture to put it into the chosen role or take it out, or Enter / A and
// then press it (a key, a button, or a tilted stick for a STICK role).  The
// face buttons are named as the connected pad names them (Xbox, PlayStation,
// Nintendo).  Esc / Menu (pause) are not bindable.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Ugcc
{
	/// <summary>A page drawn in a menu's list area in place of its rows (MenuList.Page).</summary>
	public interface IMenuPage
	{
		/// <summary>Keyboard / gamepad for one frame; true if the page took the frame's input.</summary>
		bool Input(Keyboard kb, Gamepad pad);
		void Draw(Rect r, float u);
		string Hint { get; }
	}

	public sealed class ControlsPage : IMenuPage
	{
		readonly Func<List<string>[]> get;
		readonly Action<List<string>[]> set;
		int sel;                         // the chosen role
		bool listening;
		float listenSince, resetAsked = -10f;
		string message = "", hover = "";

		public ControlsPage(Func<List<string>[]> get, Action<List<string>[]> set)
		{
			this.get = get;
			this.set = set;
		}

		public string Hint {
			get {
				return listening ? "Press a key or button (or tilt a stick) to add it to " + RoleName(sel) + ", or press one it already has to remove it.   [Esc|] Cancel"
				                 : "[↑↓←→|DPad] Select   [Enter|South] Change (or click a control in the pictures)   [Del|West] Clear   [F5|North] Reset all   [Q E|LB RB] Tabs   [Esc|East] Back";
			}
		}

		static string RoleName(int r) { return (Controls.Side(r) == 0 ? "LEFT " : "RIGHT ") + Controls.Names[r % Controls.PerSide]; }

		// ---- input --------------------------------------------------------------------------------

		public bool Input(Keyboard kb, Gamepad pad)
		{
			float now = Time.unscaledTime;
			if (listening) {
				if (kb != null && kb.escapeKey.wasPressedThisFrame) { listening = false; message = "Cancelled."; MenuSounds.Play(MenuSounds.Se.Cancel); return true; }
				if (now - listenSince < 0.2f) return true;                 // not the press that began it
				string p = Captured(kb, pad, Controls.IsStick(sel));
				if (p != null) { listening = false; Toggle(p); MenuSounds.Play(MenuSounds.Se.Decide); }
				return true;
			}
			int dv = 0, dh = 0;
			bool act = false, clear = false, reset = false;
			if (kb != null) {
				if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) dv = -1;
				if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) dv = 1;
				if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) dh = -1;
				if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) dh = 1;
				if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) act = true;
				if (kb.deleteKey.wasPressedThisFrame) clear = true;
				if (kb.f5Key.wasPressedThisFrame) reset = true;
			}
			if (pad != null) {
				if (pad.dpad.up.wasPressedThisFrame) dv = -1;
				if (pad.dpad.down.wasPressedThisFrame) dv = 1;
				if (pad.dpad.left.wasPressedThisFrame) dh = -1;
				if (pad.dpad.right.wasPressedThisFrame) dh = 1;
				if (pad.buttonSouth.wasPressedThisFrame) act = true;
				if (pad.buttonWest.wasPressedThisFrame) clear = true;
				if (pad.buttonNorth.wasPressedThisFrame) reset = true;
			}
			int side = Controls.Side(sel), k = sel % Controls.PerSide;
			if (dv != 0) k = (k + dv + Controls.PerSide) % Controls.PerSide;
			if (dh != 0) side = 1 - side;
			if (side * Controls.PerSide + k != sel) MenuSounds.Play(MenuSounds.Se.Move);
			sel = side * Controls.PerSide + k;
			if (act) { MenuSounds.Play(MenuSounds.Se.Decide); Listen(); }
			if (clear || reset) MenuSounds.Play(MenuSounds.Se.Cancel);
			if (clear) {
				List<string>[] b = get();
				b[sel].Clear();
				set(b);
				message = RoleName(sel) + " cleared.";
			}
			if (reset) {
				if (now - resetAsked < 3f) {
					set(Controls.Defaults());
					message = "All controls reset.";
					resetAsked = -10f;
				} else {
					resetAsked = now;
					message = "Press F5 (or Y) again to reset all the controls.";
				}
			}
			return dv != 0 || dh != 0 || act || clear || reset;
		}

		void Listen()
		{
			listening = true;
			listenSince = Time.unscaledTime;
			message = "";
		}

		void Toggle(string path)
		{
			List<string>[] b = get();
			int fam = Controls.PadFamily(Gamepad.current);
			if (!Controls.Toggle(b, sel, path)) {
				message = Controls.IsStick(sel) ? RoleName(sel) + " needs a stick." : "Sticks can only go in a STICK slot.";
				return;
			}
			set(b);
			message = Controls.Name(path, fam) + (b[sel].Contains(path) ? " added to " : " removed from ") + RoleName(sel) + ".";
		}

		/// <summary>The control just pressed (or the stick tilted), as a binding path; null if none.</summary>
		static string Captured(Keyboard kb, Gamepad pad, bool stickRole)
		{
			if (pad != null && stickRole) {
				if (pad.leftStick.ReadValue().magnitude > 0.7f) return "<Gamepad>/leftStick";
				if (pad.rightStick.ReadValue().magnitude > 0.7f) return "<Gamepad>/rightStick";
				return null;
			}
			if (kb != null)
				foreach (KeyControl key in kb.allKeys) {
					if (key == null || !key.wasPressedThisFrame) continue;
					string n = key.name;
					if (n == "escape" || (n.Length >= 2 && n[0] == 'f' && char.IsDigit(n[1]))) continue;   // pause, the F keys
					return "<Keyboard>/" + n;
				}
			if (pad != null)
				foreach (InputControl c in pad.allControls) {
					ButtonControl b = c as ButtonControl;
					if (b == null || !b.wasPressedThisFrame || b.synthetic) continue;
					string rel = c.path.Length > pad.path.Length + 1 ? c.path.Substring(pad.path.Length + 1) : c.name;
					if (rel == "start" || rel.StartsWith("leftStick/") || rel.StartsWith("rightStick/")) continue;   // pause, a stick's halves
					return "<Gamepad>/" + rel;
				}
			return null;
		}

		// ---- drawing ------------------------------------------------------------------------------

		public void Draw(Rect r, float u)
		{
			List<string>[] b = get();
			int fam = Controls.PadFamily(Gamepad.current);
			hover = "";
			float rowH = 42 * u, gridH = 36 * u + Controls.PerSide * rowH;
			float lineH = 34 * u;
			Rect pics = new Rect(r.x, r.y, r.width, r.height - gridH - lineH - 14 * u);
			bool wide = pics.width > pics.height * 1.9f;
			Rect padR, keyR;
			if (wide) {
				padR = new Rect(pics.x, pics.y, pics.width * 0.42f, pics.height);
				keyR = new Rect(pics.x + pics.width * 0.45f, pics.y, pics.width * 0.55f, pics.height);
			} else {
				padR = new Rect(pics.x, pics.y, pics.width, pics.height * 0.56f);
				keyR = new Rect(pics.x, pics.y + pics.height * 0.6f, pics.width, pics.height * 0.4f);
			}
			DrawPad(Fit(padR, 1.6f), b, fam, u);
			DrawKeyboard(keyR, b, u);
			// the line under the pictures: what the pointer is on, or what last happened
			string line = hover.Length > 0 ? hover : message.Length > 0 ? message :
			              "Editing " + RoleName(sel) + ". Its controls are circled. Click a control to add or remove it.";
			Ui.Fit(new Rect(r.x, pics.yMax + 6 * u, r.width, lineH), line, 21 * u, Ui.Ink, TextAnchor.MiddleCenter);
			DrawGrid(new Rect(r.x, r.yMax - gridH, r.width, gridH), b, fam, rowH, u);
			if (listening) {
				Ui.Fill(pics, new Color(0f, 0f, 0f, 0.45f));
				Rect c = new Rect(pics.center.x - 300 * u, pics.center.y - 70 * u, 600 * u, 140 * u);
				Ui.VGrad(c, Theme.CardTop, Theme.CardBottom);
				Ui.Frame(c, Theme.CardFrame, 3f * u);
				Ui.Fit(new Rect(c.x + 20 * u, c.y + 16 * u, c.width - 40 * u, 50 * u), RoleName(sel), 36 * u, Theme.CardText, TextAnchor.MiddleCenter, true);
				Ui.Fit(new Rect(c.x + 20 * u, c.y + 70 * u, c.width - 40 * u, 40 * u),
				       Controls.IsStick(sel) ? "Tilt a stick...    (Esc: Cancel)" : "Press a key or button...    (Esc: Cancel)", 24 * u, Theme.CardTextDim, TextAnchor.MiddleCenter);
			}
		}

		static Rect Fit(Rect r, float aspect)
		{
			float w = Mathf.Min(r.width, r.height * aspect), h = w / aspect;
			return new Rect(r.center.x - w * 0.5f, r.center.y - h * 0.5f, w, h);
		}

		void DrawGrid(Rect r, List<string>[] b, int fam, float rowH, float u)
		{
			float colW = (r.width - 16 * u) * 0.5f;
			for (int s = 0; s < 2; s++) {
				float x = r.x + s * (colW + 16 * u);
				Color hand = s == 0 ? Theme.ControlLeft : Theme.ControlRight;
				Ui.Text(new Rect(x + 6 * u, r.y, colW, 32 * u), s == 0 ? "LEFT HAND" : "RIGHT HAND", 24 * u, Theme.A(hand, 1f), TextAnchor.MiddleLeft, true, 1.5f * u, Theme.TextShadow);
				for (int k = 0; k < Controls.PerSide; k++) {
					int role = s * Controls.PerSide + k;
					bool on = role == sel;
					Rect row = new Rect(x, r.y + 36 * u + k * rowH, colW, rowH - 5 * u);
					if (on) {
						Ui.HGrad(new Rect(row.x - 3 * u, row.y - 3 * u, row.width + 6 * u, row.height + 6 * u), Theme.RowGlow, Theme.A(Theme.RowGlow, 0.3f));
						Ui.HGrad(row, Theme.RowOnLeft, Theme.RowOnRight);
					} else {
						Ui.HGrad(row, Theme.RowLeft, Theme.RowRight);
					}
					Ui.Frame(row, on ? Theme.RowOnFrame : Theme.RowFrame, 2f * u);
					Ui.Fill(new Rect(row.x, row.y, 8 * u, row.height), hand);
					Ui.Shadowed(new Rect(row.x + 18 * u, row.y, 130 * u, row.height), Controls.Glyphs[k] + " " + Controls.Names[k], 22 * u, Theme.RowText, TextAnchor.MiddleLeft, true, false, 1.5f * u);
					Ui.Fit(new Rect(row.x + 150 * u, row.y, row.width - 160 * u, row.height), Controls.Describe(b[role], fam), 20 * u, Theme.RowText, TextAnchor.MiddleLeft, false, 1.2f * u, Theme.RowTextRim);
					if (GUI.Button(row, GUIContent.none, GUIStyle.none)) {
						if (on) Listen();
						else { sel = role; message = ""; }
					}
				}
			}
		}

		// ---- the pictures -------------------------------------------------------------------------

		/// <summary>What `path` does under the bindings: the hands it serves (bit 0 left, 1 right), its marks
		/// ("● ↑"), and whether the chosen role has it.</summary>
		void Roles(List<string>[] b, string path, out int hands, out string marks, out bool chosen)
		{
			hands = 0;
			marks = "";
			chosen = b[sel].Contains(path);
			for (int role = 0; role < Controls.Roles; role++) {
				if (!b[role].Contains(path)) continue;
				hands |= 1 << Controls.Side(role);
				string g = Controls.Glyphs[role % Controls.PerSide];
				if (marks.IndexOf(g, StringComparison.Ordinal) < 0) marks += g;
			}
		}

		static Color HandColor(int hands, Color none)
		{
			return hands == 0 ? none : hands == 1 ? Theme.ControlLeft : hands == 2 ? Theme.ControlRight : Color.Lerp(Theme.ControlLeft, Theme.ControlRight, 0.5f);
		}

		/// <summary>A control as a disc: coloured by its hands, its name and marks, ringed if the chosen role has
		/// it; a click puts it in the chosen role or takes it out.</summary>
		void PadDisc(Vector2 c, float rad, string path, string label, List<string>[] b, int fam, float u, bool bindable = true)
		{
			int hands;
			string marks;
			bool chosen;
			Roles(b, path, out hands, out marks, out chosen);
			Rect hit = new Rect(c.x - rad, c.y - rad, 2 * rad, 2 * rad);
			bool over = hit.Contains(UnityEngine.Event.current.mousePosition);
			if (chosen) Ui.Ring(c, rad + 5 * u, 4 * u, Theme.A(Theme.Accent, 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f)));
			Ui.Disc(c, rad, bindable ? HandColor(hands, Theme.TabOffBottom) : Theme.A(Theme.TabOffBottom, 0.5f));
			if (hands == 3) Ui.Ring(c, rad - 2 * u, 4 * u, Theme.ControlRight);
			Ui.Ring(c, rad, Mathf.Max(1f, 1.5f * u), over ? Color.white : Theme.PanelBottom);
			Ui.Fit(new Rect(c.x - rad, c.y - rad * 0.95f, 2 * rad, rad * (marks.Length > 0 ? 1.15f : 1.9f)), label, rad * 0.8f, Color.white, TextAnchor.MiddleCenter, true, 1.2f * u, Theme.PanelBottom);
			if (marks.Length > 0)
				Ui.Text(new Rect(c.x - rad, c.y + rad * 0.15f, 2 * rad, rad * 0.8f), marks, rad * 0.62f, Color.white, TextAnchor.MiddleCenter, true, 1f * u, Theme.PanelBottom);
			Click(hit, path, label, marks, bindable, over);
		}

		/// <summary>A control as a rounded bar (shoulders, triggers, keys).</summary>
		void PadBar(Rect r, string path, string label, List<string>[] b, float u, bool bindable = true)
		{
			int hands;
			string marks;
			bool chosen;
			Roles(b, path, out hands, out marks, out chosen);
			bool over = r.Contains(UnityEngine.Event.current.mousePosition);
			if (chosen) Ui.Frame(new Rect(r.x - 4 * u, r.y - 4 * u, r.width + 8 * u, r.height + 8 * u), Theme.A(Theme.Accent, 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f)), 3f * u);
			Color col = bindable ? HandColor(hands, Theme.TabOffTop) : Theme.A(Theme.TabOffBottom, 0.45f);
			Ui.VGrad(r, Color.Lerp(col, Color.white, 0.25f), col);
			if (hands == 3) Ui.Fill(new Rect(r.center.x, r.y, r.width * 0.5f, r.height), Theme.A(Theme.ControlRight, 0.85f));
			Ui.Frame(r, over ? Color.white : Theme.A(Theme.PanelBottom, 0.8f), Mathf.Max(1f, 1.2f * u));
			string text = marks.Length > 0 && r.width > r.height * 1.6f ? label + " " + marks : label;
			Ui.Fit(new Rect(r.x + 2 * u, r.y, r.width - 4 * u, marks.Length > 0 && r.width <= r.height * 1.6f ? r.height * 0.6f : r.height), text,
			       Mathf.Min(r.height * 0.55f, 22 * u), hands != 0 ? Color.white : Theme.TabOffText, TextAnchor.MiddleCenter, true, hands != 0 ? 1f * u : 0f, Theme.PanelBottom);
			if (marks.Length > 0 && r.width <= r.height * 1.6f)
				Ui.Text(new Rect(r.x, r.y + r.height * 0.5f, r.width, r.height * 0.5f), marks, r.height * 0.36f, Color.white, TextAnchor.MiddleCenter, true, 1f * u, Theme.PanelBottom);
			Click(r, path, label, marks, bindable, over);
		}

		void Click(Rect hit, string path, string label, string marks, bool bindable, bool over)
		{
			if (over) hover = label + (bindable ? (marks.Length > 0 ? "   " + marks : "   (unused)") + "   Click to " + (get()[sel].Contains(path) ? "remove it from " : "add it to ") + RoleName(sel) + "."
			                                    : "   (Pause. Can't be changed.)");
			if (bindable && !listening && GUI.Button(hit, GUIContent.none, GUIStyle.none)) Toggle(path);
		}

		/// <summary>A gamepad: shoulders and triggers over a two-gripped body, the left stick and d-pad on the
		/// left, the face buttons and right stick on the right (named as the connected pad names them).</summary>
		void DrawPad(Rect p, List<string>[] b, int fam, float u)
		{
			float W = p.width, H = p.height;
			Func<float, float, Vector2> at = (x, y) => new Vector2(p.x + x * W, p.y + y * H);
			Color body = Theme.PanelTop, edge = Theme.PanelFrame;
			// the triggers and shoulders first (the body overlaps their lower edge)
			string[] sn = fam == 1 ? new[] { "L1", "R1", "L2", "R2" } : fam == 2 ? new[] { "L", "R", "ZL", "ZR" } : new[] { "LB", "RB", "LT", "RT" };
			PadBar(new Rect(p.x + 0.17f * W, p.y + 0.0f * H, 0.14f * W, 0.1f * H), "<Gamepad>/leftTrigger", sn[2], b, u);
			PadBar(new Rect(p.x + 0.69f * W, p.y + 0.0f * H, 0.14f * W, 0.1f * H), "<Gamepad>/rightTrigger", sn[3], b, u);
			PadBar(new Rect(p.x + 0.12f * W, p.y + 0.12f * H, 0.22f * W, 0.09f * H), "<Gamepad>/leftShoulder", sn[0], b, u);
			PadBar(new Rect(p.x + 0.66f * W, p.y + 0.12f * H, 0.22f * W, 0.09f * H), "<Gamepad>/rightShoulder", sn[1], b, u);
			// the body: a band with two round ends and two grips
			foreach (float s in new[] { 0f, 2f }) {
				Color c = s == 0f ? edge : body;
				float g = s * u;
				Ui.Disc(at(0.25f, 0.5f), 0.29f * H - g, c);
				Ui.Disc(at(0.75f, 0.5f), 0.29f * H - g, c);
				Ui.Disc(at(0.2f, 0.76f), 0.2f * H - g, c);
				Ui.Disc(at(0.8f, 0.76f), 0.2f * H - g, c);
				Ui.Fill(new Rect(p.x + 0.25f * W, p.y + 0.21f * H + g, 0.5f * W, 0.5f * H - 2 * g), c);
				Ui.Quad(at(0.1f, 0.6f) + new Vector2(g, 0), at(0.3f, 0.6f), at(0.29f, 0.9f), at(0.12f, 0.88f) + new Vector2(g, -g), c, c, c, c);
				Ui.Quad(at(0.7f, 0.6f), at(0.9f, 0.6f) - new Vector2(g, 0), at(0.88f, 0.88f) - new Vector2(g, g), at(0.71f, 0.9f), c, c, c, c);
			}
			float stickR = 0.11f * H;
			Stick(at(0.27f, 0.42f), stickR, "leftStick", "L3", b, fam, u);
			Stick(at(0.64f, 0.66f), stickR, "rightStick", "R3", b, fam, u);
			// the d-pad
			Vector2 dp = at(0.36f, 0.66f);
			float a = 0.075f * H;
			PadBar(new Rect(dp.x - a * 0.55f, dp.y - a * 1.65f, a * 1.1f, a * 1.1f), "<Gamepad>/dpad/up", "↑", b, u);
			PadBar(new Rect(dp.x - a * 0.55f, dp.y + a * 0.55f, a * 1.1f, a * 1.1f), "<Gamepad>/dpad/down", "↓", b, u);
			PadBar(new Rect(dp.x - a * 1.65f, dp.y - a * 0.55f, a * 1.1f, a * 1.1f), "<Gamepad>/dpad/left", "←", b, u);
			PadBar(new Rect(dp.x + a * 0.55f, dp.y - a * 0.55f, a * 1.1f, a * 1.1f), "<Gamepad>/dpad/right", "→", b, u);
			// the face buttons, named by the pad's family (north east south west)
			string[][] fn = { new[] { "Y", "B", "A", "X" }, new[] { "△", "○", "✕", "□" }, new[] { "X", "A", "B", "Y" } };
			Vector2 fb = at(0.73f, 0.42f);
			float o = 0.1f * H, br = 0.058f * H;
			PadDisc(fb + new Vector2(0, -o), br, "<Gamepad>/buttonNorth", fn[fam][0], b, fam, u);
			PadDisc(fb + new Vector2(o, 0), br, "<Gamepad>/buttonEast", fn[fam][1], b, fam, u);
			PadDisc(fb + new Vector2(0, o), br, "<Gamepad>/buttonSouth", fn[fam][2], b, fam, u);
			PadDisc(fb + new Vector2(-o, 0), br, "<Gamepad>/buttonWest", fn[fam][3], b, fam, u);
			// View and Menu: View bindable, Menu pauses
			PadBar(new Rect(p.x + 0.42f * W, p.y + 0.38f * H, 0.065f * W, 0.06f * H), "<Gamepad>/select", fam == 1 ? "Share" : fam == 2 ? "-" : "View", b, u);
			PadBar(new Rect(p.x + 0.515f * W, p.y + 0.38f * H, 0.065f * W, 0.06f * H), "<Gamepad>/start", fam == 1 ? "Options" : fam == 2 ? "+" : "Menu", b, u, false);
		}

		/// <summary>A stick: its ring is the stick (a STICK role), its cap the click (L3 / R3).</summary>
		void Stick(Vector2 c, float rad, string name, string click, List<string>[] b, int fam, float u)
		{
			string path = "<Gamepad>/" + name;
			int hands;
			string marks;
			bool chosen;
			Roles(b, path, out hands, out marks, out chosen);
			Rect hit = new Rect(c.x - rad, c.y - rad, 2 * rad, 2 * rad);
			Rect cap = new Rect(c.x - rad * 0.5f, c.y - rad * 0.5f, rad, rad);
			Vector2 m = UnityEngine.Event.current.mousePosition;
			bool overCap = cap.Contains(m), over = hit.Contains(m) && !overCap;
			if (chosen) Ui.Ring(c, rad + 5 * u, 4 * u, Theme.A(Theme.Accent, 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f)));
			Ui.Disc(c, rad, Theme.PanelBottom);
			Ui.Ring(c, rad * 0.8f, rad * 0.32f, HandColor(hands, Theme.TabOffBottom));
			Ui.Ring(c, rad, Mathf.Max(1f, 1.5f * u), over ? Color.white : Theme.PanelFrame);
			if (marks.Length > 0) Ui.Text(new Rect(c.x - rad, c.y - rad * 1.55f, 2 * rad, rad * 0.5f), marks, rad * 0.4f, Color.white, TextAnchor.MiddleCenter, true, 1f * u, Theme.PanelBottom);
			// the click on the cap (drawn after, so it is on top; its button first, so it wins the click)
			int ch;
			string cm;
			bool cc;
			Roles(b, path + "Press", out ch, out cm, out cc);
			if (cc) Ui.Ring(c, rad * 0.5f + 3 * u, 3 * u, Theme.Accent);
			Ui.Disc(c, rad * 0.45f, HandColor(ch, Theme.TabOffTop));
			Ui.Ring(c, rad * 0.45f, Mathf.Max(1f, 1.2f * u), overCap ? Color.white : Theme.PanelFrame);
			Ui.Fit(new Rect(cap.x, cap.y, cap.width, cap.height), click + cm, rad * 0.32f, Color.white, TextAnchor.MiddleCenter, true, 1f * u, Theme.PanelBottom);
			Click(cap, path + "Press", click, cm, true, overCap);
			Click(hit, path, name == "leftStick" ? "left stick" : "right stick", marks, true, over);
		}

		// the keyboard: five rows of the main block (key widths in key units) and the arrows
		static readonly string[][] KeyRows = {
			new[] { "backquote", "digit1", "digit2", "digit3", "digit4", "digit5", "digit6", "digit7", "digit8", "digit9", "digit0", "minus", "equals", "backspace" },
			new[] { "tab", "q", "w", "e", "r", "t", "y", "u", "i", "o", "p", "leftBracket", "rightBracket", "backslash" },
			new[] { "capsLock", "a", "s", "d", "f", "g", "h", "j", "k", "l", "semicolon", "quote", "enter" },
			new[] { "leftShift", "z", "x", "c", "v", "b", "n", "m", "comma", "period", "slash", "rightShift" },
			new[] { "leftCtrl", "", "leftAlt", "space", "rightAlt", "", "rightCtrl" },
		};
		static readonly float[][] KeyWidths = {
			new[] { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 2f },
			new[] { 1.5f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1.5f },
			new[] { 1.75f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 2.25f },
			new[] { 2.25f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 2.75f },
			new[] { 1.5f, 1f, 1.5f, 7f, 1.5f, 1f, 1.5f },
		};

		void DrawKeyboard(Rect area, List<string>[] b, float u)
		{
			const float Cols = 18.75f, Rows = 5f;
			float k = Mathf.Min(area.width / Cols, area.height / Rows);
			float x0 = area.center.x - Cols * k * 0.5f, y0 = area.center.y - Rows * k * 0.5f, gap = Mathf.Max(1f, k * 0.08f);
			Ui.VGrad(new Rect(x0 - 6 * u, y0 - 6 * u, Cols * k + 12 * u, Rows * k + 12 * u), Theme.PanelTop, Theme.PanelBottom);
			for (int row = 0; row < KeyRows.Length; row++) {
				float x = x0;
				for (int i = 0; i < KeyRows[row].Length; i++) {
					float w = KeyWidths[row][i] * k;
					string n = KeyRows[row][i];
					if (n.Length > 0) Key(new Rect(x + gap, y0 + row * k + gap, w - 2 * gap, k - 2 * gap), n, b, u);
					x += w;
				}
			}
			float ax = x0 + 15.75f * k;
			Key(new Rect(ax + k + gap, y0 + 3 * k + gap, k - 2 * gap, k - 2 * gap), "upArrow", b, u);
			Key(new Rect(ax + gap, y0 + 4 * k + gap, k - 2 * gap, k - 2 * gap), "leftArrow", b, u);
			Key(new Rect(ax + k + gap, y0 + 4 * k + gap, k - 2 * gap, k - 2 * gap), "downArrow", b, u);
			Key(new Rect(ax + 2 * k + gap, y0 + 4 * k + gap, k - 2 * gap, k - 2 * gap), "rightArrow", b, u);
		}

		void Key(Rect r, string name, List<string>[] b, float u)
		{
			string path = "<Keyboard>/" + name;
			PadBar(r, path, Controls.Name(path, 0), b, u);
		}
	}
}
