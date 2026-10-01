// Controls.cs -- the play's controls as Wai Wai Party has them: each hand (the
// left side, the right side) is a PRESS and a DIRECTION, and one button may be
// both.  On a gamepad the d-pad presses the left side and points it, the four
// face buttons press the right side and point it by where they sit (top up,
// bottom down, left left, right right), the shoulders and triggers only press,
// the sticks only point -- "When using buttons, just press a button in the
// desired direction" (the game's own help text; wwp3ds PLAN.md 4.1, its button
// mode in game-rules.md 8.1: per side one press made of many buttons, four
// direction bits, the stick's direction).  The keyboard keeps a press key and
// four direction keys a hand (a key can be given both roles on the CONTROLS
// page).
//
// A binding is an Input System path ("<Keyboard>/f", "<Gamepad>/dpad/up",
// "<Gamepad>/leftStick"); each of the twelve roles holds a list of them, and a
// path may sit in several roles.  Saved as one line in the settings:
// "LeftPress=<Keyboard>/f,<Gamepad>/leftShoulder;LeftUp=...".
using System;
using System.Collections.Generic;
using System.Text;

namespace Ugcc
{
	public static class Controls
	{
		public enum Role { LeftPress, LeftUp, LeftDown, LeftLeft, LeftRight, LeftStick, RightPress, RightUp, RightDown, RightLeft, RightRight, RightStick, Count }

		public const int Roles = (int)Role.Count, PerSide = 6;
		static readonly string[] Keys = { "LeftPress", "LeftUp", "LeftDown", "LeftLeft", "LeftRight", "LeftStick",
		                                  "RightPress", "RightUp", "RightDown", "RightLeft", "RightRight", "RightStick" };
		/// <summary>A role's name on the CONTROLS page (the hand is the column's).</summary>
		public static readonly string[] Names = { "PRESS", "UP", "DOWN", "LEFT", "RIGHT", "STICK" };
		/// <summary>A role's mark on the pictures: a dot for a press, an arrow for a direction, a ring for a stick.</summary>
		public static readonly string[] Glyphs = { "●", "↑", "↓", "←", "→", "◎" };

		public static int Side(int role) { return role / PerSide; }
		/// <summary>0..3 = up, down, left, right for a direction role, else -1.</summary>
		public static int Direction(int role) { int k = role % PerSide; return k >= 1 && k <= 4 ? k - 1 : -1; }
		public static bool IsStick(int role) { return role % PerSide == 5; }
		public static bool IsStickPath(string p) { return p == "<Gamepad>/leftStick" || p == "<Gamepad>/rightStick"; }

		/// <summary>Wai Wai Party's button mode on a gamepad; F / Space and J / Enter with W A S D and the arrows
		/// on the keyboard.</summary>
		public static List<string>[] Defaults()
		{
			List<string>[] b = Empty();
			Add(b, Role.LeftPress, "<Keyboard>/f", "<Keyboard>/space", "<Gamepad>/leftShoulder", "<Gamepad>/leftTrigger",
			    "<Gamepad>/dpad/up", "<Gamepad>/dpad/down", "<Gamepad>/dpad/left", "<Gamepad>/dpad/right");
			Add(b, Role.LeftUp, "<Keyboard>/w", "<Gamepad>/dpad/up");
			Add(b, Role.LeftDown, "<Keyboard>/s", "<Gamepad>/dpad/down");
			Add(b, Role.LeftLeft, "<Keyboard>/a", "<Gamepad>/dpad/left");
			Add(b, Role.LeftRight, "<Keyboard>/d", "<Gamepad>/dpad/right");
			Add(b, Role.LeftStick, "<Gamepad>/leftStick");
			Add(b, Role.RightPress, "<Keyboard>/j", "<Keyboard>/enter", "<Gamepad>/rightShoulder", "<Gamepad>/rightTrigger",
			    "<Gamepad>/buttonNorth", "<Gamepad>/buttonSouth", "<Gamepad>/buttonWest", "<Gamepad>/buttonEast");
			Add(b, Role.RightUp, "<Keyboard>/upArrow", "<Gamepad>/buttonNorth");
			Add(b, Role.RightDown, "<Keyboard>/downArrow", "<Gamepad>/buttonSouth");
			Add(b, Role.RightLeft, "<Keyboard>/leftArrow", "<Gamepad>/buttonWest");
			Add(b, Role.RightRight, "<Keyboard>/rightArrow", "<Gamepad>/buttonEast");
			Add(b, Role.RightStick, "<Gamepad>/rightStick");
			return b;
		}

		static List<string>[] Empty()
		{
			List<string>[] b = new List<string>[Roles];
			for (int i = 0; i < Roles; i++) b[i] = new List<string>();
			return b;
		}

		static void Add(List<string>[] b, Role r, params string[] paths) { b[(int)r].AddRange(paths); }

		public static List<string>[] Copy(List<string>[] b)
		{
			List<string>[] c = Empty();
			for (int i = 0; i < Roles; i++) c[i].AddRange(b[i]);
			return c;
		}

		public static string Save(List<string>[] b)
		{
			StringBuilder sb = new StringBuilder();
			for (int i = 0; i < Roles; i++) {
				if (i > 0) sb.Append(';');
				sb.Append(Keys[i]).Append('=').Append(string.Join(",", b[i].ToArray()));
			}
			return sb.ToString();
		}

		/// <summary>The saved line, or the defaults when it is empty or not one of these.</summary>
		public static List<string>[] Load(string s)
		{
			if (string.IsNullOrEmpty(s)) return Defaults();
			List<string>[] b = Empty();
			int found = 0;
			foreach (string part in s.Split(';')) {
				int eq = part.IndexOf('=');
				if (eq <= 0) continue;
				int role = Array.IndexOf(Keys, part.Substring(0, eq).Trim());
				if (role < 0) continue;
				found++;
				foreach (string p in part.Substring(eq + 1).Split(','))
					if (Accepts(role, p.Trim()) && !b[role].Contains(p.Trim())) b[role].Add(p.Trim());
			}
			return found > 0 ? b : Defaults();
		}

		/// <summary>Whether a role takes this control: a stick role a whole stick, the others a key or button.</summary>
		public static bool Accepts(int role, string path)
		{
			if (string.IsNullOrEmpty(path) || !path.StartsWith("<")) return false;
			return IsStick(role) ? IsStickPath(path) : !IsStickPath(path);
		}

		/// <summary>Put `path` into `role`, or take it out if it is there; false if the role does not take it.</summary>
		public static bool Toggle(List<string>[] b, int role, string path)
		{
			if (!Accepts(role, path)) return false;
			if (!b[role].Remove(path)) b[role].Add(path);
			return true;
		}

		// ---- names --------------------------------------------------------------------------------

		/// <summary>The pad's face-button family: 0 Xbox (A B X Y), 1 PlayStation, 2 Nintendo.</summary>
		public static int PadFamily(UnityEngine.InputSystem.Gamepad pad)
		{
			string l = pad != null ? (pad.layout ?? "") + " " + (pad.description.product ?? "") : "";
			if (l.IndexOf("DualShock", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    l.IndexOf("PlayStation", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
			if (l.IndexOf("Switch", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("Nintendo", StringComparison.OrdinalIgnoreCase) >= 0 ||
			    l.IndexOf("Pro Controller", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
			return 0;
		}

		static readonly string[][] FaceNames = {
			new[] { "Y", "B", "A", "X" },          // north east south west: Xbox
			new[] { "△", "○", "✕", "□" },          // PlayStation
			new[] { "X", "A", "B", "Y" },          // Nintendo
		};
		static readonly string[][] ShoulderNames = {
			new[] { "LB", "RB", "LT", "RT", "L3", "R3" },
			new[] { "L1", "R1", "L2", "R2", "L3", "R3" },
			new[] { "L", "R", "ZL", "ZR", "L3", "R3" },
		};

		/// <summary>A control's short name: "F", "↑", "A", "LB", "d-pad ↑", "left stick".</summary>
		public static string Name(string path, int family)
		{
			if (string.IsNullOrEmpty(path)) return "";
			int slash = path.IndexOf('/');
			string dev = slash > 0 ? path.Substring(0, slash) : "", c = slash > 0 ? path.Substring(slash + 1) : path;
			if (dev == "<Gamepad>") {
				string[] f = FaceNames[family], s = ShoulderNames[family];
				switch (c) {
				case "buttonNorth": return f[0];
				case "buttonEast": return f[1];
				case "buttonSouth": return f[2];
				case "buttonWest": return f[3];
				case "leftShoulder": return s[0];
				case "rightShoulder": return s[1];
				case "leftTrigger": return s[2];
				case "rightTrigger": return s[3];
				case "leftStickPress": return s[4];
				case "rightStickPress": return s[5];
				case "dpad/up": return "d-pad ↑";
				case "dpad/down": return "d-pad ↓";
				case "dpad/left": return "d-pad ←";
				case "dpad/right": return "d-pad →";
				case "leftStick": return "left stick";
				case "rightStick": return "right stick";
				case "start": return "Menu";
				case "select": return "View";
				}
				return c;
			}
			switch (c) {
			case "upArrow": return "↑";
			case "downArrow": return "↓";
			case "leftArrow": return "←";
			case "rightArrow": return "→";
			case "space": return "Space";
			case "enter": return "Enter";
			case "leftShift": return "L Shift";
			case "rightShift": return "R Shift";
			case "leftCtrl": return "L Ctrl";
			case "rightCtrl": return "R Ctrl";
			case "leftAlt": return "L Alt";
			case "rightAlt": return "R Alt";
			case "backquote": return "`";
			case "minus": return "-";
			case "equals": return "=";
			case "leftBracket": return "[";
			case "rightBracket": return "]";
			case "backslash": return "\\";
			case "semicolon": return ";";
			case "quote": return "'";
			case "comma": return ",";
			case "period": return ".";
			case "slash": return "/";
			case "capsLock": return "Caps";
			case "backspace": return "Bksp";
			case "tab": return "Tab";
			}
			if (c.StartsWith("digit")) return c.Substring(5);
			if (c.StartsWith("numpad")) return "Num " + c.Substring(6);
			return c.Length == 1 ? c.ToUpperInvariant() : char.ToUpperInvariant(c[0]) + c.Substring(1);
		}

		/// <summary>A role's bindings as one line ("F  Space  LB  LT  d-pad"; the whole d-pad as one).</summary>
		public static string Describe(List<string> paths, int family)
		{
			if (paths.Count == 0) return "-";
			bool wholePad = paths.Contains("<Gamepad>/dpad/up") && paths.Contains("<Gamepad>/dpad/down") &&
			                paths.Contains("<Gamepad>/dpad/left") && paths.Contains("<Gamepad>/dpad/right");
			StringBuilder sb = new StringBuilder();
			bool padDone = false;
			foreach (string p in paths) {
				string n = Name(p, family);
				if (wholePad && p.StartsWith("<Gamepad>/dpad/")) {
					if (padDone) continue;
					padDone = true;
					n = "d-pad";
				}
				if (sb.Length > 0) sb.Append("  ");
				sb.Append(n);
			}
			return sb.ToString();
		}
	}
}
