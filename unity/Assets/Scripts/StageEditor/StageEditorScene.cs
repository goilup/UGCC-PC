// StageEditorScene.cs -- the STAGE tab's editing of an import's own scene: the game's objects (stage.json "scene",
// docs/stage-project.md), listed beside the author's. Each is the game's object as its chart has it: a model with a
// position, scale, rotation and colour, flags, perhaps a parent it moves with, and key channels (visibility, move,
// size, turn, colours) that the editor keeps as they are. Here its model, base transform, colour and flags change,
// it can be hidden (kept, so the objects that hang from it still move, but never drawn) or deleted (when nothing
// hangs from it). Changes go to several at once: what changes is applied to every selected object (a move or a turn
// as the same step, a scale as the same factor).
using System;
using System.Collections.Generic;
using UnityEngine;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		bool listScene;                                        // the object list shows the game's scene, not the author's objects
		readonly List<int> selScene = new List<int>();         // the selected scene objects (the first is the one shown)
		Vector2 sceneScroll;

		JObj SceneAt(int i) { return StageD.Scene != null && i >= 0 && i < StageD.Scene.Count ? StageD.Scene[i] as JObj : null; }

		static double[] SVec(JObj o, string k, double d)
		{
			List<object> a = o != null ? o.Arr(k) : null;
			double[] v = { d, d, d };
			for (int i = 0; a != null && i < 3 && i < a.Count; i++) if (a[i] is double) v[i] = (double)a[i];
			return v;
		}

		static List<object> LVec(double[] v) { List<object> l = new List<object>(); foreach (double x in v) l.Add(Json.Tidy(x, 5)); return l; }

		/// <summary>The object's colour as "#rrggbbaa" (its "rgba", 0..1 each; white when it has none).</summary>
		static string SceneHex(JObj o)
		{
			List<object> a = o != null ? o.Arr("rgba") : null;
			uint c = 0;
			for (int i = 0; i < 4; i++) {
				double v = a != null && i < a.Count && a[i] is double ? (double)a[i] : 1.0;
				c = (c << 8) | (uint)Mathf.Clamp(Mathf.RoundToInt((float)v * 255f), 0, 255);
			}
			return "#" + c.ToString("x8");
		}

		/// <summary>When it first shows: the beat of its first "on" visibility key (NaN: always; -1: never).</summary>
		static double SceneShows(JObj o)
		{
			if (o.Bool("hidden", false)) return -1;
			List<object> vis = o.Arr("vis");
			if (vis == null || vis.Count == 0) return double.NaN;
			foreach (object k in vis) {
				List<object> key = k as List<object>;
				if (key != null && key.Count >= 4 && key[3] is double && (double)key[3] != 0 && key[0] is double) return (double)key[0];
			}
			return -1;
		}

		int SceneKeys(JObj o) { int n = 0; foreach (string ch in new[] { "vis", "move", "size", "turn", "colors" }) { List<object> a = o.Arr(ch); if (a != null) n += a.Count; } return n; }

		bool SceneHasChildren(int i)
		{
			for (int k = 0; k < StageD.SceneCount; k++) { JObj o = SceneAt(k); if (o != null && k != i && (int)o.Num("parent", -1) == i) return true; }
			return false;
		}

		/// <summary>The scene's rows (in the object list, below its header).</summary>
		void SceneRows(Rect view, float rh)
		{
			int n = StageD.SceneCount;
			float contentH = n * (rh + 4 * u);
			sceneScroll = GUI.BeginScrollView(view, sceneScroll, new Rect(0, 0, view.width - 20 * u, contentH), GUIStyle.none, GUI.skin.verticalScrollbar);
			Matrix4x4 keep = GUI.matrix;
			for (int i = 0; i < n; i++) {
				float ry = i * (rh + 4 * u);
				if (ry + rh < sceneScroll.y || ry > sceneScroll.y + view.height) continue;
				JObj o = SceneAt(i);
				if (o == null) continue;
				double shows = SceneShows(o);
				string when = o.Bool("hidden", false) ? "hidden" : double.IsNaN(shows) ? "always shown" : shows < 0 ? "never shown" : "from beat " + StageProject.Fmt(Math.Round(shows, 2));
				int parent = (int)o.Num("parent", -1);
				string label = "#" + (i + 1) + "  " + o.Str("model", "(no model)") + "   ·   " + when + (parent >= 0 ? "   ·   moves with #" + (parent + 1) : "") +
				               (o.Bool("wire", false) ? " wire" : "") + (o.Bool("pulse", false) ? " pulse" : "");
				if (RowButton(new Rect(0, ry, view.width - 24 * u, rh), label, selScene.Contains(i))) {
					if (Ev.current.shift && selScene.Count > 0) {
						int a = Math.Min(selScene[0], i), b = Math.Max(selScene[0], i);
						for (int k = a; k <= b; k++) if (!selScene.Contains(k)) selScene.Add(k);
					} else if (Ev.current.control) {
						if (selScene.Contains(i)) selScene.Remove(i); else selScene.Add(i);
					} else {
						selScene.Clear();
						selScene.Add(i);
						if (!double.IsNaN(shows) && shows >= 0) { cursorBeat = shows; ShowCursor(); }
					}
					selObj = -1;
					selCue = -1;
					selLane = CueLane.None;
				}
			}
			GUI.matrix = keep;
			GUI.EndScrollView();
		}

		/// <summary>The selected scene objects' panel (the inspector).</summary>
		void ScenePanel(float x, float y, float w, Rect r)
		{
			selScene.RemoveAll(i => SceneAt(i) == null);
			if (selScene.Count == 0) return;
			int first = selScene[0];
			JObj o = SceneAt(first);
			float rh = 36 * u, gap = 6 * u;
			string model = o.Str("model", "");
			Ui.Text(new Rect(x, y, w * 0.62f, 30 * u), selScene.Count == 1 ? model : model + " and " + (selScene.Count - 1) + " more", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			Ui.Fit(new Rect(x + w * 0.62f, y, w * 0.38f, 30 * u), selScene.Count == 1 ? "the game's object #" + (first + 1) : selScene.Count + " of the game's objects", 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 38 * u;
			if (Button(new Rect(x, y, w * 0.6f, rh), "Model: " + model, false, game() != null)) {
				List<int> targets = new List<int>(selScene);
				OpenLibrary(m => { Changing(); foreach (int i in targets) StageD.SceneEdit(i)["model"] = m; StageChanged(); });
			}
			if (Button(new Rect(x + w * 0.6f + gap, y, w * 0.4f - gap, rh), "All with this model")) {
				selScene.Clear();
				for (int i = 0; i < StageD.SceneCount; i++) { JObj q = SceneAt(i); if (q != null && q.Str("model", "") == model) selScene.Add(i); }
				Say(selScene.Count + " of the game's objects use " + model + ".");
			}
			y += rh + gap * 2;
			// the base transform: a change moves, scales or turns every selected object by the same step
			string[] names = { "pos", "scale", "rot" }, labels = { "Position", "Scale", "Rotate" };
			string[][] axes = { new[] { "x", "y", "z" }, new[] { "x", "y", "z" }, new[] { "yaw", "pitch", "roll" } };   // (the game's order: stage.c rotation_matrix)
			double[] steps = { 1, 0.25, 15 };
			for (int c = 0; c < 3; c++) {
				double[] v = SVec(o, names[c], c == 1 ? 1 : 0), was = (double[])v.Clone();
				y += 14 * u;
				if (Vec3(new Rect(x, y, w, rh), labels[c], "sc" + names[c], v, steps[c], axes[c])) {
					foreach (int i in selScene) {
						JObj e = StageD.SceneEdit(i);
						double[] cur = SVec(e, names[c], c == 1 ? 1 : 0);
						for (int k = 0; k < 3; k++) {
							if (c == 1) cur[k] = was[k] != 0 ? cur[k] * (v[k] / was[k]) : v[k];
							else cur[k] += v[k] - was[k];
						}
						e[names[c]] = LVec(cur);
					}
					StageChanged();
				}
				y += rh + gap;
			}
			y += gap;
			string hex = SceneHex(o);
			string nc = ColorField(new Rect(x, y, w, rh), "Colour", "scol", hex);
			if (nc != hex) {
				uint cv;
				if (pj_color(nc, out cv)) {
					Changing();
					List<object> rgba = new List<object> { Json.Tidy(((cv >> 24) & 255) / 255.0, 4), Json.Tidy(((cv >> 16) & 255) / 255.0, 4),
					                                       Json.Tidy(((cv >> 8) & 255) / 255.0, 4), Json.Tidy((cv & 255) / 255.0, 4) };
					foreach (int i in selScene) StageD.SceneEdit(i)["rgba"] = new List<object>(rgba);
					StageChanged();
				}
			}
			y += rh + gap;
			List<object> colKeys = o.Arr("colors");
			if (colKeys != null && colKeys.Count > 0) {
				Ui.Fit(new Rect(x, y, w, 26 * u), "Its colour changes over the song (" + colKeys.Count + " colour keys): this one is used only before the first.", 16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				y += 30 * u;
			}
			y += gap;
			float bw = (w - 3 * gap) / 4;
			string[] tg = { "Wireframe", "Beat pulse", "No end fade", "Hidden" }, keys = { "wire", "pulse", "nofade", "hidden" };
			for (int t = 0; t < 4; t++) {
				bool on = o.Bool(keys[t], false);
				if (!Toggle(new Rect(x + t * (bw + gap), y, bw, rh), tg[t], on)) continue;
				Changing();
				foreach (int i in selScene) {
					JObj e = StageD.SceneEdit(i);
					if (on) e.Remove(keys[t]); else e[keys[t]] = true;
				}
				StageChanged();
			}
			y += rh + gap * 2;
			Ui.Para(new Rect(x, y, w, 70 * u), "The game's own object" + (selScene.Count == 1 ? "" : "s") + " (" + SceneKeys(o) + " keys: when it shows, how it moves, turns, grows and changes colour, kept as they are). " +
			        "Hidden keeps it, so what moves with it still moves, but never draws it.", 16 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			if (Button(new Rect(x + w - 160 * u, r.yMax - rh - 14 * u, 160 * u, rh), "Delete")) DeleteScene();
		}

		/// <summary>Delete the selected scene objects that nothing hangs from (the others are kept and named).</summary>
		void DeleteScene()
		{
			List<int> del = new List<int>(), kept = new List<int>();
			foreach (int i in selScene) {
				bool child = false;
				for (int k = 0; k < StageD.SceneCount && !child; k++) {
					JObj q = SceneAt(k);
					if (q != null && !selScene.Contains(k) && (int)q.Num("parent", -1) == i) child = true;
				}
				(child ? kept : del).Add(i);
			}
			if (del.Count == 0) { Say("Other objects move with " + (kept.Count == 1 ? "this one" : "these") + ": hide " + (kept.Count == 1 ? "it" : "them") + " instead.", true); return; }
			Changing();
			del.Sort();
			for (int d = del.Count - 1; d >= 0; d--) StageD.Scene.RemoveAt(del[d]);
			// the parents are indices: those after a deleted object come one nearer
			for (int k = 0; k < StageD.SceneCount; k++) {
				JObj q = SceneAt(k);
				int parent = q != null ? (int)q.Num("parent", -1) : -1;
				if (parent < 0) continue;
				int shift = 0;
				foreach (int d in del) if (d < parent) shift++;
				if (shift > 0) StageD.SceneEdit(k)["parent"] = (double)(parent - shift);
			}
			selScene.Clear();
			StageChanged();
			Say(del.Count + " of the game's objects deleted" + (kept.Count > 0 ? "; " + kept.Count + " kept (other objects move with them: hide them instead)." : "."));
		}
	}
}
