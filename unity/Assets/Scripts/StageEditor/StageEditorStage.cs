// StageEditorStage.cs -- the stage editor's STAGE tab (step E4): the scenery,
// built from the game's own models (nothing is copied: a stage names them
// and plays for anyone who has the game).  Objects are placed at a beat on
// the course (left, right, above, ahead of the rider; repeated every so many
// beats; mirrored) or in the world, and given behaviours instead of keys
// (pulse on the beat, spin, bob, show near their beat, fade, colour cycle,
// wireframe).  Kits are ready patterns for a model you pick.  The
// environment is cues on the timeline: background colours, screen effects
// and particles; the fog and the way's colours on the right.  The budget
// meters say what the scene asks of the games, the 3D preview shows it.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		int selObj = -1, selCue = -1;
		enum CueLane { None, Back, Fx, Particles, Way, Fog }
		CueLane selLane = CueLane.None;
		// the model library
		bool libOpen;
		string libFilter = "";
		string[] libNames;
		string libPick;
		Action<string> libDone;
		Vector2 libScroll;
		float[] libVerts;
		int[] libEdges;
		ModelInfo libInfo;
		string libInfoName;

		StageData StageD
		{
			get {
				if (p.Stage == null) p.Stage = new StageData();
				return p.Stage;
			}
		}

		void StageChanged() { p.StageEdited = true; Changed(); }

		static readonly string[] Kits = { "PILLARS", "RINGS", "FLOOR", "ARCHES", "FLOATERS", "STARS" };
		// each kit's size: the model's longest side before the kit's own scale (UGCC's shapes are made to these; any other
		// model is sized to fit by MakeKit)
		static readonly float[] KitSize = { 6f, 3f, 3f, 3f, 1.5f, 2f };
		bool kitFitted;                                           // the last MakeKit sized its model to fit

		// ---- the tab ---------------------------------------------------------------------------------

		void StageTab(Rect area)
		{
			// under the library, the tab is only drawn: its controls must not take the library's clicks
			if (libOpen && Ev.current.type != EventType.Repaint && Ev.current.type != EventType.Layout) { Library(area); return; }
			float bar = 52 * u;
			StageToolbar(new Rect(area.x, area.y, area.width, bar));
			float tlH = Mathf.Min(250 * u, area.height * 0.33f);                 // (the transport's row takes its top)
			Rect tl = new Rect(area.x, area.yMax - tlH, area.width, tlH);
			float midY = area.y + bar + 14 * u, midH = tl.y - midY - 12 * u;
			float pvS = Mathf.Min(midH, area.width * 0.34f);
			Rect pv = new Rect(area.x, midY, pvS, pvS);
			float inspW = Mathf.Min(620 * u, area.width * 0.36f);
			Rect insp = new Rect(area.xMax - inspW, midY, inspW, midH);
			Rect list = new Rect(pv.xMax + 14 * u, midY, insp.x - pv.xMax - 28 * u, midH);
			if (p.Charts[diff] != null) Preview(pv);
			else { Panel(pv); Ui.Fit(pv, "Add a chart to see the stage here.", 20 * u, Theme.PanelLabel, TextAnchor.MiddleCenter); }
			OwnPartBar(pv, "stage");
			ObjectList(list);
			StageInspector(insp);
			StageTimeline(Transport(tl));
			if (libOpen) Library(area);
		}

		void StageToolbar(Rect r)
		{
			float x = r.x;
			if (Button(new Rect(x, r.y, 190 * u, r.height), "+ Object")) {
				OpenLibrary(m => {
					Changing();
					StageD.Objects.Add(new StageObject { Model = m, At = Math.Round(cursorBeat), Offset = new double[] { 10, 0, 0 } });
					selObj = StageD.Objects.Count - 1;
					selCue = -1;
					StageChanged();
				});
			}
			x += 200 * u;
			Label(new Rect(x, r.y, 70 * u, r.height), "KITS", true);
			x += 64 * u;
			for (int i = 0; i < Kits.Length; i++) {
				int k = i;
				if (Button(new Rect(x, r.y, 120 * u, r.height), Kits[i])) OpenLibrary(m => AddKit(k, m));
				x += 126 * u;
			}
			x += 14 * u;
			string[] cues = { "+ Back", "+ Effect", "+ Particles", "+ Way", "+ Fog" };
			CueLane[] lanes = { CueLane.Back, CueLane.Fx, CueLane.Particles, CueLane.Way, CueLane.Fog };
			float cw = Mathf.Min(150 * u, (r.xMax - x - 4 * 6 * u) / 5);
			if (cw >= 90 * u)
				for (int i = 0; i < 5; i++)
					if (Button(new Rect(x + i * (cw + 6 * u), r.y, cw, r.height), cues[i])) AddCue(lanes[i]);
		}

		/// <summary>The current section's stretch (or 32 beats from the cursor's bar).</summary>
		void SectionAt(double beat, out double from, out double to)
		{
			from = Math.Floor(beat / 4) * 4;
			to = from + 32;
			for (int i = 0; i < p.Sections.Count; i++)
				if (p.Sections[i].Beat <= beat + 1e-6) { from = p.Sections[i].Beat; to = i + 1 < p.Sections.Count ? p.Sections[i + 1].Beat : Math.Max(from + 32, MusicEndBeat); }
		}

		void AddKit(int kit, string model)
		{
			double a, b;
			SectionAt(cursorBeat, out a, out b);
			Changing();
			StageObject o = MakeKit(kit, model, a, b);
			StageD.Objects.Add(o);
			selObj = StageD.Objects.Count - 1;
			selCue = -1;
			StageChanged();
			Say(Kits[kit] + " from bar " + (Math.Floor(a / 4) + 1) + " to " + (Math.Floor(o.Until / 4) + 1) + ": " + o.Copies + " copies of " + model + (kitFitted ? ", sized to fit." : "."));
		}

		/// <summary>A kit of `model` over beats a to b (the generator's too).</summary>
		StageObject MakeKit(int kit, string model, double a, double b)
		{
			StageObject o = new StageObject { Name = Kits[kit].ToLowerInvariant(), Model = model, At = a, Until = Math.Max(a, b - 1) };
			switch (kit) {
			case 0:   // pillars either side, every two beats, on the beat
				o.Every = 2; o.Offset = new double[] { 12, 0, 0 }; o.Mirror = true; o.Pulse = 0.15; o.Near = new double[] { 16, 4 };
				break;
			case 1:   // rings round the course on every beat
				o.Every = 1; o.Scale = new double[] { 2, 2, 2 }; o.Hue = true; o.Near = new double[] { 12, 2 };
				break;
			case 2:   // a floor under the course
				o.Every = 1; o.Offset = new double[] { 0, -6, 0 }; o.Scale = new double[] { 4, 1, 4 }; o.Wire = true; o.Near = new double[] { 16, 2 };
				break;
			case 3:   // arches over the course
				o.Every = 4; o.Scale = new double[] { 3, 3, 3 }; o.Wire = true; o.Near = new double[] { 16, 2 };
				break;
			case 4:   // things floating by, bobbing and turning
				o.Every = 4; o.Offset = new double[] { 16, 8, 20 }; o.Mirror = true; o.Bob = 2; o.Spin = 45; o.Near = new double[] { 24, 4 };
				break;
			case 5: { // stars scattered in the world over the section's course
				Vector3 c0 = RailAt(p.MsAt(a)), c1 = RailAt(p.MsAt(b)), mid = (c0 + c1) * 0.5f;
				float spread = Mathf.Max(80f, (c1 - c0).magnitude * 1.5f);
				o.OnCourse = false;
				o.Face = false;
				o.Pos = new double[] { mid.x, mid.y + 10, mid.z };
				o.Scatter = 24;
				o.Spread = new double[] { spread, 40, spread };
				o.Seed = (int)a + 1;
				o.Spin = 30;
				o.Hue = true;
				o.Show = new double[] { a, b };
				break;
			}
			}
			// sized to fit: the model's longest side made the kit's size (a game's model can be anything from a speck to a
			// building; UGCC's shapes are made to the kits already)
			float side = KitModelSide(model);
			kitFitted = side > 0f;
			if (kitFitted) {
				double f = Math.Max(0.001, Math.Round(KitSize[kit] / side, 3));
				for (int i = 0; i < 3; i++) o.Scale[i] = Math.Max(0.001, Math.Round(o.Scale[i] * f, 3));
			}
			return o;
		}

		/// <summary>A model's longest side as the stage draws it (an own model's with its import scale), or 0: one of
		/// UGCC's shapes (made to the kits' sizes) or a model that can't be read.</summary>
		float KitModelSide(string model)
		{
			ModelInfo mi;
			OwnModel own = StageD.Own(model);
			if (own != null) {
				if (Array.IndexOf(UgccShapes.Names, own.Name) >= 0 && own.File == "models/" + own.Name + ".obj") return 0f;
				if (own.IsPicture) return OwnPicture(own).Ok ? (float)(10.0 * own.Scale) : 0f;     // (its longer side: 10 units x its scale)
				if (!OwnMade(own).Ok || !Game.FileModelInfo(OwnPreviewPath(own), out mi)) return 0f;
			} else {
				Game g = game();
				if (g == null || !g.ModelInfo(model, out mi)) return 0f;
			}
			float side = Mathf.Max(mi.MaxX - mi.MinX, Mathf.Max(mi.MaxY - mi.MinY, mi.MaxZ - mi.MinZ));
			return side > 1e-4f ? side : 0f;
		}

		void AddCue(CueLane lane)
		{
			double b = Math.Round(cursorBeat);
			Changing();
			switch (lane) {
			case CueLane.Back: {
				BackKey k = new BackKey { Beat = b, Colors = new[] { "#050510", "#050510", "#102040", "#102040" } };
				StageD.Background.Add(k);
				StageD.Background.Sort((x, y) => x.Beat.CompareTo(y.Beat));
				selCue = StageD.Background.IndexOf(k);
				break;
			}
			case CueLane.Fx: {
				FxCue k = new FxCue { Beat = b };
				StageD.Effects.Add(k);
				StageD.Effects.Sort((x, y) => x.Beat.CompareTo(y.Beat));
				selCue = StageD.Effects.IndexOf(k);
				break;
			}
			case CueLane.Way: {
				WayKey k = new WayKey { Beat = b, Beats = 0 };
				StageD.WayKeys.Add(k);
				StageD.WayKeys.Sort((x, y) => x.Beat.CompareTo(y.Beat));
				selCue = StageD.WayKeys.IndexOf(k);
				break;
			}
			case CueLane.Fog: {
				FogKey k = new FogKey { Beat = b, Density = 0.03, Color = StageD.FogColor, Blend = true };
				StageD.FogKeys.Add(k);
				StageD.FogKeys.Sort((x, y) => x.Beat.CompareTo(y.Beat));
				selCue = StageD.FogKeys.IndexOf(k);
				break;
			}
			default: {
				ParticleCue k = new ParticleCue { Beat = b };
				StageD.Particles.Add(k);
				StageD.Particles.Sort((x, y) => x.Beat.CompareTo(y.Beat));
				selCue = StageD.Particles.IndexOf(k);
				break;
			}
			}
			selLane = lane;
			selObj = -1;
			StageChanged();
		}

		// ---- the object list -------------------------------------------------------------------------

		Vector2 objScroll;

		void ObjectList(Rect r)
		{
			Panel(r);
			float x = r.x + 14 * u, w = r.width - 28 * u, y = r.y + 12 * u, rh = 38 * u;
			int total = 0, scene = StageD.SceneCount;
			foreach (StageObject o in StageD.Objects) total += ObjectCount(o);          // (a picture: an object per colour)
			if (scene == 0) listScene = false;
			if (scene > 0) {
				// an import's scene: the game's own objects, listed and edited beside the author's
				float tw = Mathf.Min(260 * u, w * 0.5f - 4 * u);
				if (Toggle(new Rect(x, y, tw, 32 * u), "Your objects (" + StageD.Objects.Count + ")", !listScene)) { listScene = false; selScene.Clear(); }
				if (Toggle(new Rect(x + tw + 8 * u, y, tw, 32 * u), "The game's (" + scene + ")", listScene)) { listScene = true; selObj = -1; }
			} else Ui.Text(new Rect(x, y, w, 30 * u), "Objects", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			string count = StageD.Objects.Count + (StageD.Objects.Count == 1 ? " entry, " : " entries, ") + total + " objects";
			if (scene == 0) Ui.Fit(new Rect(x + w * 0.4f, y, w * 0.6f, 30 * u), count, 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 40 * u;
			if (scene > 0 && !listScene && StageD.Objects.Count > 0) {                   // (under the two lists' buttons)
				Ui.Fit(new Rect(x, y, w, 24 * u), count, 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				y += 28 * u;
			}
			if (listScene) {
				Ui.Fit(new Rect(x, y, w, 24 * u), "The import's own objects. Click one, Shift or Ctrl for more.", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				y += 28 * u;
				SceneRows(new Rect(r.x + 6 * u, y, r.width - 12 * u, r.yMax - y - 10 * u), rh);
				return;
			}
			if (StageD.Objects.Count == 0) {
				Ui.Para(new Rect(x, y, w, 80 * u), scene > 0 ? "This stage keeps the game's own scene (" + scene + " objects from the import): edit it under \"The game's\". Use + Object or a kit to add your own scenery next to it."
				                                      : "No objects yet. Use + Object or a kit, then pick a model: one of the game's, one of your own, or one of UGCC's shapes.", 17 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
				return;
			}
			Rect view = new Rect(r.x + 6 * u, y, r.width - 12 * u, r.yMax - y - 10 * u);
			float contentH = StageD.Objects.Count * (rh + 4 * u);
			objScroll = GUI.BeginScrollView(view, objScroll, new Rect(0, 0, view.width - 20 * u, contentH), GUIStyle.none, GUI.skin.verticalScrollbar);
			Matrix4x4 keep = GUI.matrix;
			for (int i = 0; i < StageD.Objects.Count; i++) {
				float ry = i * (rh + 4 * u);
				if (ry + rh < objScroll.y || ry > objScroll.y + view.height) continue;
				StageObject o = StageD.Objects[i];
				Rect row = new Rect(0, ry, view.width - 24 * u, rh);
				string when = o.OnCourse ? (o.Every > 0 ? "beats " + StageProject.Fmt(o.At) + "-" + StageProject.Fmt(o.Until) + " every " + StageProject.Fmt(o.Every) : "beat " + StageProject.Fmt(o.At)) : "placed in the world";
				string tags = (o.Mirror ? " both sides" : "") + (o.Pulse != 0 ? " pulse" : "") + (o.Spin != 0 ? " spin" : "") + (o.Bob != 0 ? " bob" : "") + (o.Hue ? " colours" : "") + (o.Wire ? " wire" : "");
				if (RowButton(row, o.Label + "   ·   " + when + "   ·   " + ObjectCount(o) + (ObjectCount(o) == 1 ? " object" : " objects") + tags, i == selObj)) {
					selObj = i;
					selCue = -1;
					selLane = CueLane.None;
					if (o.OnCourse) { cursorBeat = o.At; ShowCursor(); }
				}
			}
			GUI.matrix = keep;
			GUI.EndScrollView();
		}

		/// <summary>A list row (inside a scroll view: GUI coordinates there are the view's).</summary>
		bool RowButton(Rect r, string label, bool on)
		{
			bool hover = r.Contains(Ev.current.mousePosition);
			GUI.color = Color.white;
			if (Ev.current.type == EventType.Repaint) {
				GUI.DrawTexture(r, Hud.White, ScaleMode.StretchToFill, true, 0, on ? Theme.A(Theme.TabOnTop, 0.95f) : hover ? Theme.A(Theme.TabOffTop, 0.9f) : Theme.A(Theme.TabOffBottom, 0.6f), 0, 6 * u);
				// one line, smaller if it is too long for the row
				GUIStyle st = RowStyle(on);
				Rect lr = new Rect(r.x + 10 * u, r.y, r.width - 20 * u, r.height);
				int keep = st.fontSize;
				float tw = st.CalcSize(new GUIContent(label)).x;
				if (tw > lr.width) st.fontSize = Mathf.Max(8, Mathf.FloorToInt(keep * lr.width / tw));
				GUI.Label(lr, label, st);
				st.fontSize = keep;
			}
			return GUI.Button(r, GUIContent.none, GUIStyle.none);
		}

		GUIStyle rowStyle, rowStyleOn;

		GUIStyle RowStyle(bool on)
		{
			int size = (int)(17 * u);
			if (rowStyle == null || rowStyle.fontSize != size) {
				rowStyle = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false, font = Ui.SansFont };
				rowStyle.normal.textColor = Theme.TabOffText;
				rowStyleOn = new GUIStyle(rowStyle);
				rowStyleOn.normal.textColor = Theme.TabOnText;
			}
			return on ? rowStyleOn : rowStyle;
		}

		// ---- the inspector -----------------------------------------------------------------------------

		void StageInspector(Rect r)
		{
			Panel(r);
			float x = r.x + 18 * u, w = r.width - 36 * u, y = r.y + 14 * u;
			if (selObj >= StageD.Objects.Count) selObj = -1;
			if (listScene && selScene.Count > 0 && selCue < 0) ScenePanel(x, y, w, r);
			else if (selObj >= 0) ObjectPanel(StageD.Objects[selObj], x, y, w, r);
			else if (selLane == CueLane.Back && selCue >= 0 && selCue < StageD.Background.Count) BackPanel(StageD.Background[selCue], x, y, w);
			else if (selLane == CueLane.Fx && selCue >= 0 && selCue < StageD.Effects.Count) FxPanel(StageD.Effects[selCue], x, y, w);
			else if (selLane == CueLane.Particles && selCue >= 0 && selCue < StageD.Particles.Count) ParticlePanel(StageD.Particles[selCue], x, y, w);
			else if (selLane == CueLane.Way && selCue >= 0 && selCue < StageD.WayKeys.Count) WayPanel(StageD.WayKeys[selCue], x, y, w);
			else if (selLane == CueLane.Fog && selCue >= 0 && selCue < StageD.FogKeys.Count) FogPanel(StageD.FogKeys[selCue], x, y, w);
			else StageOverview(x, y, w, r);
		}

		bool Num(Rect r, string label, string id, double v, double step, double min, double max, out double result, float lw = 130f)
		{
			Label(new Rect(r.x, r.y, lw * u, r.height), label, true);
			return Number(new Rect(r.x + lw * u, r.y, r.width - lw * u, r.height), id, v, step, min, max, "0.##", out result);
		}

		/// <summary>Three numbers in a row (x y z, or pitch yaw roll ...).</summary>
		bool Vec3(Rect r, string label, string id, double[] v, double step, string[] names)
		{
			bool changed = false;
			Label(new Rect(r.x, r.y, 130 * u, r.height), label, true);
			float fw = (r.width - 130 * u - 2 * 6 * u) / 3;
			for (int k = 0; k < 3; k++) {
				double nv;
				Rect f = new Rect(r.x + 130 * u + k * (fw + 6 * u), r.y, fw, r.height);
				Ui.Text(new Rect(f.x, f.y - 15 * u, f.width, 14 * u), names[k], 11 * u, Theme.PanelLabel, TextAnchor.LowerLeft);
				if (Number(f, id + k, v[k], step, -100000, 100000, "0.##", out nv)) { Changing(); v[k] = nv; changed = true; }
			}
			return changed;
		}

		bool Toggle(Rect r, string label, bool on)
		{
			return Button(r, label, on);
		}

		string ColorField(Rect r, string label, string id, string value)
		{
			Label(new Rect(r.x, r.y, 130 * u, r.height), label, true);
			uint c;
			Rect sw = new Rect(r.x + 130 * u, r.y + 4 * u, r.height - 8 * u, r.height - 8 * u);
			if (pj_color(value, out c)) Ui.Fill(sw, new Color(((c >> 24) & 255) / 255f, ((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, 1f));
			Ui.Frame(sw, Theme.PanelFrame, 1f);
			string v = HexField(new Rect(sw.xMax + 8 * u, r.y, r.width - 130 * u - r.height - 8 * u, r.height), value, id);
			return v ?? value;
		}

		/// <summary>A colour typed as "#rrggbb" or "#rrggbbaa": what is typed is kept while it is typed (a half-typed colour
		/// is not lost); returns the colour once it reads as one and differs from `value`, else null.</summary>
		string HexField(Rect r, string value, string id)
		{
			string shown;
			if (GUI.GetNameOfFocusedControl() != id || !numText.TryGetValue(id, out shown)) shown = value ?? "";
			string typed = Field(r, shown, id);
			if (GUI.GetNameOfFocusedControl() != id) { numText.Remove(id); return null; }
			numText[id] = typed;
			uint c;
			string t = typed.Trim();
			if (t.Length == 0 || !pj_color(t, out c)) return null;
			if (!t.StartsWith("#")) t = "#" + t;
			return string.Equals(t, value, StringComparison.OrdinalIgnoreCase) ? null : t;
		}

		static bool pj_color(string s, out uint c)
		{
			c = 0;
			if (string.IsNullOrEmpty(s)) return false;
			string h = s.StartsWith("#") ? s.Substring(1) : s;
			if (h.Length != 6 && h.Length != 8) return false;
			uint v;
			if (!uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v)) return false;
			c = h.Length == 6 ? (v << 8) | 0xffu : v;
			return true;
		}

		void ObjectPanel(StageObject o, float x, float y, float w, Rect r)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w * 0.6f, 30 * u), o.Label, 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			Ui.Fit(new Rect(x + w * 0.6f, y, w * 0.4f, 30 * u), ObjectCount(o) + (ObjectCount(o) == 1 ? " object" : " objects"), 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 38 * u;
			string nm = Field(new Rect(x, y, w * 0.45f, rh), o.Name, "oname");
			if (nm != o.Name) { Changing(); o.Name = nm; StageChanged(); }
			if (Button(new Rect(x + w * 0.47f, y, w * 0.53f, rh), "Model: " + o.Model, false, game() != null)) {
				StageObject target = o;
				OpenLibrary(m => { Changing(); target.Model = m; StageChanged(); });
			}
			y += rh + gap;
			if (Toggle(new Rect(x, y, w * 0.5f - 3 * u, rh), "On the course", o.OnCourse)) { if (!o.OnCourse) { Changing(); o.OnCourse = true; o.Face = true; StageChanged(); } }
			if (Toggle(new Rect(x + w * 0.5f + 3 * u, y, w * 0.5f - 3 * u, rh), "In the world", !o.OnCourse)) {
				if (o.OnCourse) {
					Changing();
					Vector3 at = RailAt(p.MsAt(o.At));
					o.Pos = new double[] { at.x, at.y, at.z };
					o.OnCourse = false;
					o.Face = false;
					StageChanged();
				}
			}
			y += rh + gap * 2;
			if (o.OnCourse) {
				float hw = (w - gap) / 3;
				if (Num(new Rect(x, y, hw, rh), "At", "oat", o.At, 1, -1000, 100000, out v, 40f)) { Changing(); double d = v - o.At; o.At = v; o.Until += d; StageChanged(); }
				if (Num(new Rect(x + hw + gap * 0.5f, y, hw, rh), "Every", "oev", o.Every, 1, 0, 1000, out v, 60f)) { Changing(); o.Every = v; if (o.Until < o.At) o.Until = o.At; StageChanged(); }
				if (Num(new Rect(x + 2 * (hw + gap * 0.5f), y, hw, rh), "Until", "oun", o.Until, 1, -1000, 100000, out v, 50f)) { Changing(); o.Until = Math.Max(o.At, v); StageChanged(); }
				y += rh + gap + 14 * u;
				if (Vec3(new Rect(x, y, w, rh), "Offset", "oof", o.Offset, 1, new[] { "right", "up", "ahead" })) StageChanged();
			} else {
				y += 14 * u;
				if (Vec3(new Rect(x, y, w, rh), "Position", "ops", o.Pos, 1, new[] { "x", "y", "z" })) StageChanged();
				y += rh + gap + 14 * u;
				if (Num(new Rect(x, y, w * 0.32f, rh), "Scatter", "osct", o.Scatter, 4, 0, 2000, out v, 70f)) { Changing(); o.Scatter = (int)v; StageChanged(); }
				if (o.Scatter > 0 && Vec3(new Rect(x + w * 0.34f, y, w * 0.66f, rh), "over", "osp3", o.Spread, 10, new[] { "x", "up", "z" })) StageChanged();
			}
			y += rh + gap + 14 * u;
			if (Vec3(new Rect(x, y, w, rh), "Scale", "osc", o.Scale, 0.25, new[] { "x", "y", "z" })) StageChanged();
			y += rh + gap + 14 * u;
			if (Vec3(new Rect(x, y, w, rh), "Rotate", "ort", o.Rotate, 15, new[] { "pitch", "yaw", "roll" })) StageChanged();
			y += rh + gap * 2;
			string c = ColorField(new Rect(x, y, w, rh), "Colour", "ocol", o.Color);
			if (c != o.Color) { Changing(); o.Color = c; StageChanged(); }
			y += rh + gap * 2;
			float bw = (w - 5 * gap) / 6;
			string[] tg = { "Both sides", "Faces along", "Wireframe", "Colours", "No end fade", "Near only" };
			bool[] on = { o.Mirror, o.Face, o.Wire, o.Hue, o.NoFade, o.Near != null };
			for (int i = 0; i < 6; i++) {
				if (!Toggle(new Rect(x + i * (bw + gap), y, bw, rh), tg[i], on[i])) continue;
				Changing();
				switch (i) {
				case 0: o.Mirror = !o.Mirror; break;
				case 1: o.Face = !o.Face; break;
				case 2: o.Wire = !o.Wire; break;
				case 3: o.Hue = !o.Hue; break;
				case 4: o.NoFade = !o.NoFade; break;
				case 5: o.Near = o.Near == null ? new double[] { 16, 4 } : null; break;
				}
				StageChanged();
			}
			y += rh + gap * 2;
			float tw = (w - 2 * gap) / 3;
			if (Num(new Rect(x, y, tw, rh), "Pulse", "opu", o.Pulse, 0.05, 0, 4, out v, 56f)) { Changing(); o.Pulse = v; StageChanged(); }
			if (Num(new Rect(x + tw + gap, y, tw, rh), "Spin", "osp", o.Spin, 15, -3600, 3600, out v, 50f)) { Changing(); o.Spin = v; StageChanged(); }
			if (Num(new Rect(x + 2 * (tw + gap), y, tw, rh), "Bob", "obo", o.Bob, 0.5, -100, 100, out v, 46f)) { Changing(); o.Bob = v; StageChanged(); }
			y += rh + gap;
			if (o.Near != null) {
				if (Num(new Rect(x, y, w * 0.5f - gap, rh), "Shown before", "onb", o.Near[0], 2, 0, 1000, out v, 120f)) { Changing(); o.Near[0] = v; StageChanged(); }
				if (Num(new Rect(x + w * 0.5f, y, w * 0.5f, rh), "and after", "ona", o.Near[1], 1, 0, 1000, out v, 90f)) { Changing(); o.Near[1] = v; StageChanged(); }
				y += rh + gap;
			}
			if (y < r.yMax - rh - 14 * u) {
				float b3 = (w - 2 * gap) / 3;
				if (Button(new Rect(x, r.yMax - rh - 14 * u, b3, rh), "Duplicate")) {
					Changing();
					StageObject d = o.Clone();
					StageD.Objects.Insert(selObj + 1, d);
					selObj++;
					StageChanged();
				}
				if (Button(new Rect(x + b3 + gap, r.yMax - rh - 14 * u, b3, rh), "Move to cursor", false, o.OnCourse)) { Changing(); double d = Math.Round(cursorBeat) - o.At; o.At += d; o.Until += d; StageChanged(); }
				if (Button(new Rect(x + 2 * (b3 + gap), r.yMax - rh - 14 * u, b3, rh), "Delete")) { Changing(); StageD.Objects.RemoveAt(selObj); selObj = -1; StageChanged(); }
			}
		}

		static readonly string[][] BackPresets = {
			new[] { "#000000", "#000000", "#000000", "#000000" }, new[] { "#050510", "#050510", "#102040", "#102040" },
			new[] { "#200830", "#200830", "#401060", "#401060" }, new[] { "#301008", "#301008", "#803010", "#803010" },
			new[] { "#002020", "#002020", "#006060", "#006060" }, new[] { "#ffffff", "#ffffff", "#c0e0ff", "#c0e0ff" }
		};
		static readonly string[] BackPresetNames = { "Black", "Night", "Purple", "Dusk", "Sea", "White" };

		void BackPanel(BackKey k, float x, float y, float w)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w, 30 * u), "Background", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 40 * u;
			if (Num(new Rect(x, y, w, rh), "Beat", "bkb", k.Beat, 1, -1000, 100000, out v)) { Changing(); k.Beat = v; StageD.Background.Sort((a, b) => a.Beat.CompareTo(b.Beat)); selCue = StageD.Background.IndexOf(k); StageChanged(); }
			y += rh + gap * 2;
			string[] corners = { "Top left", "Top right", "Bottom left", "Bottom right" };
			for (int i = 0; i < 4; i++) {
				string c = ColorField(new Rect(x, y, w, rh), corners[i], "bkc" + i, k.Colors[i]);
				if (c != k.Colors[i]) { Changing(); k.Colors[i] = c; StageChanged(); }
				y += rh + gap;
			}
			y += gap;
			float bw = (w - 5 * gap) / 6;
			for (int i = 0; i < BackPresets.Length; i++)
				if (Button(new Rect(x + i * (bw + gap), y, bw, rh), BackPresetNames[i])) { Changing(); k.Colors = (string[])BackPresets[i].Clone(); StageChanged(); }
			y += rh + gap * 2;
			if (Toggle(new Rect(x, y, w * 0.5f - gap, rh), "Blend into the next", k.Lerp)) { Changing(); k.Lerp = !k.Lerp; StageChanged(); }
			if (Toggle(new Rect(x + w * 0.5f, y, w * 0.5f, rh), "Pulse on the beat", k.Pulse)) { Changing(); k.Pulse = !k.Pulse; StageChanged(); }
			y += rh + gap * 3;
			if (Button(new Rect(x, y, 160 * u, rh), "Delete")) { Changing(); StageD.Background.Remove(k); selCue = -1; StageChanged(); }
		}

		void FxPanel(FxCue k, float x, float y, float w)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w, 30 * u), "Screen effect", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 40 * u;
			if (Num(new Rect(x, y, w, rh), "Beat", "fxb", k.Beat, 1, -1000, 100000, out v)) { Changing(); k.Beat = v; StageD.Effects.Sort((a, b) => a.Beat.CompareTo(b.Beat)); selCue = StageD.Effects.IndexOf(k); StageChanged(); }
			y += rh + gap * 2;
			float bw = (w - 3 * gap) / 4;
			for (int i = 0; i < FxCue.Kinds.Length; i++)
				if (Button(new Rect(x + (i % 4) * (bw + gap), y + (i / 4) * (rh + gap), bw, rh), FxCue.Kinds[i], k.Effect == FxCue.Kinds[i])) { Changing(); k.Effect = FxCue.Kinds[i]; StageChanged(); }
			y += 2 * (rh + gap) + gap;
			string c = ColorField(new Rect(x, y, w, rh), "Colour", "fxc", k.Color);
			if (c != k.Color) { Changing(); k.Color = c; StageChanged(); }
			y += rh + gap;
			Ui.Para(new Rect(x, y, w, 44 * u), "The effect runs until the next one (\"off\" ends it). The colour's last two digits set its strength (4c is typical).", 15 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			y += 50 * u;
			if (Button(new Rect(x, y, 160 * u, rh), "Delete")) { Changing(); StageD.Effects.Remove(k); selCue = -1; StageChanged(); }
		}

		void ParticlePanel(ParticleCue k, float x, float y, float w)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w, 30 * u), "Particles", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 40 * u;
			if (Num(new Rect(x, y, w, rh), "Beat", "ptb", k.Beat, 1, -1000, 100000, out v)) { Changing(); k.Beat = v; StageD.Particles.Sort((a, b) => a.Beat.CompareTo(b.Beat)); selCue = StageD.Particles.IndexOf(k); StageChanged(); }
			y += rh + gap * 2;
			float bw = (w - 3 * gap) / 4;
			for (int i = 0; i < ParticleCue.Modes.Length; i++)
				if (Button(new Rect(x + i * (bw + gap), y, bw, rh), ParticleCue.Modes[i], k.Mode == ParticleCue.Modes[i])) { Changing(); k.Mode = ParticleCue.Modes[i]; StageChanged(); }
			y += rh + gap * 2;
			bw = (w - 130 * u - 4 * gap) / 5;
			Label(new Rect(x, y, 130 * u, rh), "Picture", true);
			for (int i = 1; i <= 5; i++)
				if (Button(new Rect(x + 130 * u + (i - 1) * (bw + gap), y, bw, rh), i.ToString(), k.Sprite == i)) { Changing(); k.Sprite = i; StageChanged(); }
			y += rh + gap;
			if (Num(new Rect(x, y, w, rh), "Every (beats)", "pte", k.Every, 0.25, 0.05, 64, out v)) { Changing(); k.Every = v; StageChanged(); }
			y += rh + gap;
			if (Num(new Rect(x, y, w, rh), "Life (beats)", "ptl", k.Life, 1, 0.25, 64, out v)) { Changing(); k.Life = v; StageChanged(); }
			y += rh + gap;
			if (k.Mode != "scatter" && Num(new Rect(x, y, w, rh), "Size", "pts", k.Size, 20, 1, 2000, out v)) { Changing(); k.Size = v; StageChanged(); }
			if (k.Mode != "scatter") y += rh + gap;
			y += 14 * u;
			if (Vec3(new Rect(x, y, w, rh), "Drift", "ptd", k.Drift, 0.5, new[] { "x", "y", "z" })) StageChanged();
			y += rh + gap * 2;
			string c = ColorField(new Rect(x, y, w, rh), "Colour", "ptc", k.Color);
			if (c != k.Color) { Changing(); k.Color = c; StageChanged(); }
			y += rh + gap * 2;
			if (Button(new Rect(x, y, 160 * u, rh), "Delete")) { Changing(); StageD.Particles.Remove(k); selCue = -1; StageChanged(); }
		}

		/// <summary>A way key: how far ahead the way is drawn from its beat on -- 0 hides it, the games' "where does it go?"
		/// gimmick (55 of Wai Wai Party's way keys).</summary>
		void WayPanel(WayKey k, float x, float y, float w)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w, 30 * u), "Path ahead", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 40 * u;
			if (Num(new Rect(x, y, w, rh), "Beat", "wkb", k.Beat, 1, -1000, 100000, out v)) { Changing(); k.Beat = v; StageD.WayKeys.Sort((a, b) => a.Beat.CompareTo(b.Beat)); selCue = StageD.WayKeys.IndexOf(k); StageChanged(); }
			y += rh + gap;
			if (Num(new Rect(x, y, w, rh), "Beats ahead", "wkn", k.Beats, 1, 0, 32, out v)) { Changing(); k.Beats = v; StageChanged(); }
			y += rh + gap;
			double[] presets = { 0, 1, 2, 4, 8, 16 };
			string[] names = { "Hidden", "1", "2", "4", "8 (usual)", "16" };
			float bw = (w - 5 * gap) / 6;
			for (int i = 0; i < presets.Length; i++)
				if (Button(new Rect(x + i * (bw + gap), y, bw, rh), names[i], Math.Abs(k.Beats - presets[i]) < 1e-6)) { Changing(); k.Beats = presets[i]; StageChanged(); }
			y += rh + gap;
			Ui.Para(new Rect(x, y, w, 60 * u), "From this beat until the next key, the path is drawn this many beats ahead of the rider. 0 hides the path, so notes appear out of nowhere.", 15 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			y += 70 * u;
			if (Button(new Rect(x, y, 160 * u, rh), "Delete")) { Changing(); StageD.WayKeys.Remove(k); selCue = -1; StageChanged(); }
		}

		/// <summary>A fog key: the fog from its beat on (Wai Wai Party's fog track; the arcade keeps the stage's fog).</summary>
		void FogPanel(FogKey k, float x, float y, float w)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w, 30 * u), "Fog", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 40 * u;
			if (Num(new Rect(x, y, w, rh), "Beat", "fkb", k.Beat, 1, -1000, 100000, out v)) { Changing(); k.Beat = v; StageD.FogKeys.Sort((a, b) => a.Beat.CompareTo(b.Beat)); selCue = StageD.FogKeys.IndexOf(k); StageChanged(); }
			y += rh + gap;
			if (Toggle(new Rect(x, y, w * 0.5f - gap, rh), k.On ? "Fog on" : "Fog off", k.On)) { Changing(); k.On = !k.On; StageChanged(); }
			if (Toggle(new Rect(x + w * 0.5f, y, w * 0.5f, rh), "Fade into the next", k.Blend)) { Changing(); k.Blend = !k.Blend; StageChanged(); }
			y += rh + gap;
			if (Num(new Rect(x, y, w, rh), "Density", "fkd", k.Density, 0.005, 0, 1, out v)) { Changing(); k.Density = v; StageChanged(); }
			y += rh + gap;
			string c = ColorField(new Rect(x, y, w, rh), "Colour", "fkc", k.Color);
			if (c != k.Color) { Changing(); k.Color = c; StageChanged(); }
			y += rh + gap;
			Ui.Para(new Rect(x, y, w, 60 * u), "The fog from this beat on (0.01 is typical, 0.05 is thick). Fade into the next blends it gradually into the next key's fog.", 15 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
			y += 70 * u;
			if (Button(new Rect(x, y, 160 * u, rh), "Delete")) { Changing(); StageD.FogKeys.Remove(k); selCue = -1; StageChanged(); }
		}

		void StageOverview(float x, float y, float w, Rect r)
		{
			float rh = 36 * u, gap = 6 * u;
			double v;
			Ui.Text(new Rect(x, y, w, 30 * u), "The stage", 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 40 * u;
			// the stage from the music (StageEditorStageGen.cs): a style, then made (Again: another one)
			float lw0 = 150 * u, sw0 = (w - lw0 - 2 * gap) / 3;
			Label(new Rect(x, y, lw0, rh), "From the music", true);
			string[] styles = { "GENTLE", "LIVELY", "WILD" };
			for (int i = 0; i < 3; i++)
				if (Button(new Rect(x + lw0 + i * (sw0 + gap), y, sw0, rh), styles[i], (int)shapeStyle == i)) shapeStyle = (MusicShape.Style)i;
			y += rh + gap;
			if (Button(new Rect(x, y, w * 0.68f, rh), "Make the stage from the music", false, audio.Clip != null)) StageFromMusic(false);
			if (Button(new Rect(x + w * 0.68f + gap, y, w * 0.32f - gap, rh), "Again", false, audio.Clip != null)) StageFromMusic(true);
			y += rh + gap * 3;
			if (Toggle(new Rect(x, y, 120 * u, rh), "Fog", StageD.FogOn)) { Changing(); StageD.FogOn = !StageD.FogOn; StageChanged(); }
			if (Number(new Rect(x + 128 * u, y, w * 0.6f - 136 * u, rh), "fogd", StageD.FogDensity, 0.002, 0, 5, "0.####", out v)) { Changing(); StageD.FogDensity = v; StageChanged(); }
			string fc = Field(new Rect(x + w * 0.6f, y, w * 0.4f, rh), StageD.FogColor, "fogc");
			uint tmp;
			if (fc != StageD.FogColor && pj_color(fc, out tmp)) { Changing(); StageD.FogColor = fc; StageChanged(); }
			y += rh + gap * 2;
			if (Num(new Rect(x, y, w, rh), "Way (beats)", "wayb", StageD.WayBeats, 1, 1, 999, out v)) { Changing(); StageD.WayBeats = v; StageChanged(); }
			y += rh + gap;
			string wa = ColorField(new Rect(x, y, w, rh), "Way ahead", "waya", StageD.WayAhead);
			if (wa != StageD.WayAhead) { Changing(); StageD.WayAhead = wa; StageChanged(); }
			y += rh + gap;
			string wp = ColorField(new Rect(x, y, w, rh), "Way passed", "wayp", StageD.WayPassed);
			if (wp != StageD.WayPassed) { Changing(); StageD.WayPassed = wp; StageChanged(); }
			y += rh + gap * 3;
			Meters(new Rect(x, y, w, r.yMax - y - 12 * u));
		}

		/// <summary>The budget meters: amber at the target, red at the ceiling (docs/chart-editor.md 5).</summary>
		void Meters(Rect r)
		{
			Ui.Text(new Rect(r.x, r.y, r.width, 28 * u), "Budget", 20 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			if (!budget.Valid) { Ui.Fit(new Rect(r.x, r.y + 32 * u, r.width, 26 * u), game() == null ? "Load a game folder to measure the scene." : "Measured after the next build.", 16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft); return; }
			string[] names = { "Models", "Objects", "Drawn at once", "Triangles at once", "Line segments at once" };
			int[] val = { budget.Models, budget.Objects, budget.MaxDrawn, budget.MaxTris, budget.MaxSegments };
			int[] target = { 32, 700, 60, 20000, 10000 }, ceil = { 48, 1700, 256, 40000, 12000 };
			float y = r.y + 34 * u, bh = 22 * u;
			for (int i = 0; i < 5 && y + bh <= r.yMax; i++) {
				Ui.Fit(new Rect(r.x, y, r.width * 0.42f, bh), names[i], 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				Rect bar = new Rect(r.x + r.width * 0.42f, y + 3 * u, r.width * 0.4f, bh - 6 * u);
				Ui.Fill(bar, Theme.A(Color.black, 0.35f));
				float f = Mathf.Clamp01(val[i] / (float)ceil[i]);
				Color col = val[i] >= ceil[i] ? Theme.Error : val[i] >= target[i] ? Theme.Accent : new Color(0.4f, 0.85f, 0.5f);
				Ui.Fill(new Rect(bar.x, bar.y, bar.width * f, bar.height), col);
				Ui.Fill(new Rect(bar.x + bar.width * target[i] / ceil[i], bar.y - 2 * u, 2 * u, bar.height + 4 * u), Theme.A(Color.white, 0.7f));
				Ui.Fit(new Rect(bar.xMax + 8 * u, y, r.width * 0.18f - 8 * u, bh), val[i].ToString("N0"), 15 * u, col, TextAnchor.MiddleLeft, true);
				y += bh + 6 * u;
			}
			if (budget.MaxDrawn > 0 && y + 22 * u <= r.yMax)
				Ui.Fit(new Rect(r.x, y + 4 * u, r.width, 22 * u), "Busiest moment: bar " + (Math.Floor(budget.WorstBeat / 4) + 1) + " (in the 9:16 frame).", 14 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
		}

		// ---- the timeline's lanes ---------------------------------------------------------------------------

		float ObjLaneY { get { return tlRect.y + tlRect.height * 0.42f; } }
		float BackLaneY { get { return tlRect.y + tlRect.height * 0.53f; } }
		float FxLaneY { get { return tlRect.y + tlRect.height * 0.64f; } }
		float PtLaneY { get { return tlRect.y + tlRect.height * 0.75f; } }
		float WayLaneY { get { return tlRect.y + tlRect.height * 0.86f; } }
		float FogLaneY { get { return tlRect.y + tlRect.height * 0.96f; } }

		void StageTimeline(Rect r)
		{
			tlRect = r;
			tlFrom = viewStart;
			tlBeats = viewBeats;
			StageLaneMouse(Ev.current);
			Timeline(r, viewStart, viewBeats, false);
			float lh = 18 * u;
			string[] names = { "OBJECTS", "BACKGROUND", "EFFECTS", "PARTICLES", "WAY", "FOG" };
			float[] ys = { ObjLaneY, BackLaneY, FxLaneY, PtLaneY, WayLaneY, FogLaneY };
			for (int i = 0; i < 6; i++) Ui.Text(new Rect(r.x + 6 * u, ys[i] - lh * 0.5f - 13 * u, 160 * u, 12 * u), names[i], 10 * u, Theme.A(Color.white, 0.5f), TextAnchor.MiddleLeft, true);
			// objects: a bar from its beat to its last, the selected one bright
			for (int i = 0; i < StageD.Objects.Count; i++) {
				StageObject o = StageD.Objects[i];
				if (!o.OnCourse) continue;
				float a = Mathf.Max(r.x, BeatX(o.At)), b = Mathf.Min(r.xMax, Mathf.Max(BeatX(o.EndBeat), BeatX(o.At) + 6 * u));
				if (b <= a) continue;
				Ui.Fill(new Rect(a, ObjLaneY - lh * 0.5f + (i % 3) * 3 * u, b - a, lh * 0.5f), Theme.A(i == selObj ? Theme.Accent : new Color(0.6f, 0.75f, 1f), i == selObj ? 0.95f : 0.55f));
			}
			// background keys: their colours
			for (int i = 0; i < StageD.Background.Count; i++) {
				BackKey k = StageD.Background[i];
				float x = BeatX(k.Beat);
				if (x < r.x - 20 * u || x > r.xMax) continue;
				uint c0, c2;
				pj_color(k.Colors[0], out c0);
				pj_color(k.Colors[2], out c2);
				Rect sw = new Rect(Mathf.Min(x, r.xMax - 18 * u), BackLaneY - lh * 0.5f, 18 * u, lh);   // (kept inside the timeline at its end)
				Ui.VGrad(sw, new Color(((c0 >> 24) & 255) / 255f, ((c0 >> 16) & 255) / 255f, ((c0 >> 8) & 255) / 255f), new Color(((c2 >> 24) & 255) / 255f, ((c2 >> 16) & 255) / 255f, ((c2 >> 8) & 255) / 255f));
				Ui.Frame(sw, selLane == CueLane.Back && selCue == i ? Color.white : Theme.A(Color.white, 0.4f), 1.5f * u);
			}
			for (int i = 0; i < StageD.Effects.Count; i++) CueMark(StageD.Effects[i].Beat, FxLaneY, StageD.Effects[i].Effect, selLane == CueLane.Fx && selCue == i, new Color(1f, 0.7f, 0.3f));
			for (int i = 0; i < StageD.Particles.Count; i++) CueMark(StageD.Particles[i].Beat, PtLaneY, StageD.Particles[i].Mode == "off" ? "off" : "* " + (StageD.Particles[i].Sprite > 0 ? StageD.Particles[i].Sprite.ToString() : "game"), selLane == CueLane.Particles && selCue == i, new Color(0.7f, 1f, 0.8f));
			for (int i = 0; i < StageD.WayKeys.Count; i++) CueMark(StageD.WayKeys[i].Beat, WayLaneY, StageD.WayKeys[i].Beats <= 0 ? "hidden" : StageProject.Fmt(StageD.WayKeys[i].Beats) + " beats", selLane == CueLane.Way && selCue == i, new Color(0.4f, 0.95f, 1f));
			for (int i = 0; i < StageD.FogKeys.Count; i++) CueMark(StageD.FogKeys[i].Beat, FogLaneY, StageD.FogKeys[i].On ? StageD.FogKeys[i].Density.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + (StageD.FogKeys[i].Blend ? " >" : "") : "off", selLane == CueLane.Fog && selCue == i, new Color(0.8f, 0.8f, 0.95f));
		}

		void CueMark(double beat, float y, string label, bool sel, Color col)
		{
			float x = BeatX(beat), lh = 18 * u;
			if (x < tlRect.x - 4 || x > tlRect.xMax) return;
			Ui.Fill(new Rect(x - 1.5f * u, y - lh * 0.5f, 3 * u, lh), sel ? Color.white : col);
			// the label after the mark, or before it where it would run past the timeline's end
			if (x + 4 * u + Ui.TextWidth(label, 12 * u, true) <= tlRect.xMax) Ui.Text(new Rect(x + 4 * u, y - lh * 0.5f, 140 * u, lh), label, 12 * u, sel ? Color.white : col, TextAnchor.MiddleLeft, true);
			else Ui.Text(new Rect(x - 144 * u, y - lh * 0.5f, 140 * u, lh), label, 12 * u, sel ? Color.white : col, TextAnchor.MiddleRight, true);
		}

		void StageLaneMouse(Ev e)
		{
			if (e.type != EventType.MouseDown || !tlRect.Contains(e.mousePosition)) return;
			Vector2 m = e.mousePosition;
			float lh = 18 * u;
			Func<double, float> dx = b => Mathf.Abs(BeatX(b) - m.x);
			if (Mathf.Abs(m.y - ObjLaneY) < lh) {
				for (int i = StageD.Objects.Count - 1; i >= 0; i--) {
					StageObject o = StageD.Objects[i];
					if (o.OnCourse && m.x >= BeatX(o.At) - 4 * u && m.x <= Mathf.Max(BeatX(o.EndBeat), BeatX(o.At) + 6 * u) + 4 * u) { selObj = i; selCue = -1; selLane = CueLane.None; break; }
				}
			} else if (Mathf.Abs(m.y - BackLaneY) < lh * 0.6f) PickCue(StageD.Background.ConvertAll(k => k.Beat), CueLane.Back, dx, e.button == 1);
			else if (Mathf.Abs(m.y - FxLaneY) < lh * 0.6f) PickCue(StageD.Effects.ConvertAll(k => k.Beat), CueLane.Fx, dx, e.button == 1);
			else if (Mathf.Abs(m.y - PtLaneY) < lh * 0.6f) PickCue(StageD.Particles.ConvertAll(k => k.Beat), CueLane.Particles, dx, e.button == 1);
			else if (Mathf.Abs(m.y - WayLaneY) < lh * 0.6f) PickCue(StageD.WayKeys.ConvertAll(k => k.Beat), CueLane.Way, dx, e.button == 1);
			else if (Mathf.Abs(m.y - FogLaneY) < lh * 0.6f) PickCue(StageD.FogKeys.ConvertAll(k => k.Beat), CueLane.Fog, dx, e.button == 1);
			else return;
			GUIUtility.keyboardControl = 0;
			e.Use();
		}

		void PickCue(List<double> beats, CueLane lane, Func<double, float> dx, bool delete)
		{
			int best = -1;
			float bd = 14 * u;
			for (int i = 0; i < beats.Count; i++) if (dx(beats[i]) < bd) { bd = dx(beats[i]); best = i; }
			if (best < 0) return;
			if (delete) {
				Changing();
				if (lane == CueLane.Back) StageD.Background.RemoveAt(best);
				else if (lane == CueLane.Fx) StageD.Effects.RemoveAt(best);
				else if (lane == CueLane.Way) StageD.WayKeys.RemoveAt(best);
				else if (lane == CueLane.Fog) StageD.FogKeys.RemoveAt(best);
				else StageD.Particles.RemoveAt(best);
				selCue = -1;
				StageChanged();
				return;
			}
			selLane = lane;
			selCue = best;
			selObj = -1;
		}

		// ---- the model library ---------------------------------------------------------------------------------

		void OpenLibrary(Action<string> done)
		{
			Game g = game();
			if (libNames == null && g != null && g.HasData) libNames = g.ModelNames();
			if (libNames == null) libOwn = true;                  // no game data: only the author's own models
			libDone = done;
			libOpen = true;
			libPick = null;
		}

		void Library(Rect area)
		{
			Ui.Fill(new Rect(0, 0, W, H), Theme.A(Color.black, 0.55f));
			Rect r = new Rect(area.x + area.width * 0.12f, area.y + 20 * u, area.width * 0.76f, area.height - 40 * u);
			Panel(r);
			float x = r.x + 20 * u, y = r.y + 16 * u, w = r.width - 40 * u;
			if (Tab(new Rect(x, y, 300 * u, 42 * u), "GAME MODELS", !libOwn) && libNames != null) { libOwn = false; libPick = null; }
			if (Tab(new Rect(x + 310 * u, y, 300 * u, 42 * u), "YOUR MODELS (" + StageD.Models.Count + ")", libOwn)) { libOwn = true; libPick = null; }
			if (Button(new Rect(x + w - 340 * u, y, 340 * u, 42 * u), "Import a model or picture...")) ImportModel();
			y += 56 * u;
			if (libOwn || libNames == null) { OwnLibrary(r, x, y, w); return; }
			Ui.Fit(new Rect(x + w * 0.58f, y, w * 0.42f, 40 * u), libNames.Length + " models in your game data. Stages refer to them; nothing is copied.", 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			libFilter = Field(new Rect(x, y, w * 0.55f, 40 * u), libFilter, "libfilter");
			y += 52 * u;
			Rect listR = new Rect(x, y, w * 0.55f, r.yMax - y - 70 * u);
			List<string> shown = new List<string>();
			string f = libFilter.Trim().ToLowerInvariant();
			foreach (string n in libNames) if (f.Length == 0 || n.ToLowerInvariant().Contains(f)) shown.Add(n);
			float rh = 30 * u;
			libScroll = GUI.BeginScrollView(listR, libScroll, new Rect(0, 0, listR.width - 20 * u, shown.Count * rh), GUIStyle.none, GUI.skin.verticalScrollbar);
			for (int i = 0; i < shown.Count; i++) {
				float ry = i * rh;
				if (ry + rh < libScroll.y || ry > libScroll.y + listR.height) continue;
				if (RowButton(new Rect(0, ry, listR.width - 24 * u, rh - 2 * u), shown[i], shown[i] == libPick)) libPick = shown[i];
			}
			GUI.EndScrollView();
			// the picked model: its numbers and its edges, turning
			Rect info = new Rect(listR.xMax + 20 * u, listR.y, r.xMax - listR.xMax - 40 * u, listR.height);
			Ui.Fill(info, new Color(0.03f, 0.04f, 0.1f));
			if (libPick != null) {
				Game g = game();
				if (libInfoName != libPick && g != null) {
					libInfoName = libPick;
					libVerts = null;
					libEdges = null;
					if (g.ModelInfo(libPick, out libInfo)) {
						libVerts = new float[libInfo.VertexCount * 3];
						libEdges = new int[libInfo.EdgeIndexCount];
						int[] tris = new int[libInfo.TriIndexCount], lines = new int[libInfo.LineIndexCount];
						if (!g.ModelData(libPick, libVerts, tris, lines, libEdges)) libVerts = null;
						else if (libEdges.Length == 0) libEdges = lines.Length > 0 ? lines : tris.Length > 0 ? TriEdges(tris) : libEdges;
					}
				}
				if (libVerts != null) {
					Vector3 a = new Vector3(libInfo.MinX, libInfo.MinY, libInfo.MinZ), b = new Vector3(libInfo.MaxX, libInfo.MaxY, libInfo.MaxZ), c = (a + b) * 0.5f;
					float s = Mathf.Min(info.width, info.height - 80 * u) * 0.42f / Mathf.Max(0.001f, (b - a).magnitude * 0.5f);
					Quaternion q = Quaternion.Euler(-20f, Time.realtimeSinceStartup * 40f, 0f);
					Vector2 o = new Vector2(info.center.x, info.y + (info.height - 80 * u) * 0.5f);
					int lim = Mathf.Min(libEdges.Length / 2, 6000);
					for (int i = 0; i < lim; i++) {
						Vector3 p0 = q * (new Vector3(libVerts[libEdges[2 * i] * 3], libVerts[libEdges[2 * i] * 3 + 1], libVerts[libEdges[2 * i] * 3 + 2]) - c);
						Vector3 p1 = q * (new Vector3(libVerts[libEdges[2 * i + 1] * 3], libVerts[libEdges[2 * i + 1] * 3 + 1], libVerts[libEdges[2 * i + 1] * 3 + 2]) - c);
						Ui.Line(o + new Vector2(-p0.x, -p0.y) * s, o + new Vector2(-p1.x, -p1.y) * s, Theme.A(Theme.RailAhead, 0.8f), 1.2f * u);
					}
					Vector3 size = b - a;
					Ui.Fit(new Rect(info.x + 10 * u, info.yMax - 70 * u, info.width - 20 * u, 26 * u), libPick, 18 * u, Color.white, TextAnchor.MiddleLeft, true);
					Ui.Fit(new Rect(info.x + 10 * u, info.yMax - 40 * u, info.width - 20 * u, 26 * u),
					       string.Format("{0:N0} vertices, {1:N0} triangles, {2:N0} lines   ·   {3:0.#} x {4:0.#} x {5:0.#}", libInfo.VertexCount, libInfo.TriIndexCount / 3,
					                     libInfo.LineIndexCount / 2, size.x, size.y, size.z), 15 * u, libInfo.VertexCount > 30449 ? Theme.Error : libInfo.VertexCount > 5000 ? Theme.Accent : Theme.PanelLabel, TextAnchor.MiddleLeft);
				} else Ui.Fit(info, "This model can't be read.", 18 * u, Theme.Error, TextAnchor.MiddleCenter);
			}
			if (Button(new Rect(r.xMax - 360 * u, r.yMax - 58 * u, 170 * u, 44 * u), "Use it", false, libPick != null && libVerts != null)) {
				libOpen = false;
				if (libDone != null) libDone(libPick);
			}
			if (Button(new Rect(r.xMax - 180 * u, r.yMax - 58 * u, 160 * u, 44 * u), "Cancel")) libOpen = false;
		}

		static int[] TriEdges(int[] tris)
		{
			int[] e = new int[tris.Length * 2];
			for (int i = 0; i + 2 < tris.Length; i += 3) {
				e[2 * i] = tris[i]; e[2 * i + 1] = tris[i + 1];
				e[2 * i + 2] = tris[i + 1]; e[2 * i + 3] = tris[i + 2];
				e[2 * i + 4] = tris[i + 2]; e[2 * i + 5] = tris[i];
			}
			return e;
		}

		void StageKeys(Ev e)
		{
			if (libOpen) { if (e.keyCode == KeyCode.Escape) { libOpen = false; e.Use(); } return; }
			switch (e.keyCode) {
			case KeyCode.LeftArrow: cursorBeat = Math.Round(cursorBeat) - (e.control ? 4 : 1); ShowCursor(); e.Use(); break;
			case KeyCode.RightArrow: cursorBeat = Math.Round(cursorBeat) + (e.control ? 4 : 1); ShowCursor(); e.Use(); break;
			case KeyCode.Escape: selObj = selCue = -1; selLane = CueLane.None; e.Use(); break;
			case KeyCode.Delete:
				if (selObj >= 0) { Changing(); StageD.Objects.RemoveAt(selObj); selObj = -1; StageChanged(); }
				e.Use();
				break;
			}
		}
	}
}
