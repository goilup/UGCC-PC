// StageEditorCourse.cs -- the stage editor's COURSE & CAMERA tab (step E3):
// the course as segments (a map from above and a profile from the side of
// the built course; a segment lane on the timeline; each segment's length,
// turn, climb and speed), the camera as shots on their own lane (follow,
// near, far, high, low, top, side, front, spin, tripod, fixed, free; a blend
// into each; following the course's heading), and the help from the music:
// the song's sections found, a course shaped on them, an automatic camera.
// The preview at the left is the chart at the cursor through the camera.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		int selSeg = -1, selShot = -1;
		MusicShape.Style shapeStyle = MusicShape.Style.Lively;
		int shapeSeed = 1;
		enum LaneDrag { None, Shot, Boundary }
		LaneDrag laneDrag;
		int laneDragIndex;

		CourseModel CourseData
		{
			get {
				if (p.Course == null) p.Course = new CourseModel();
				return p.Course;
			}
		}

		CameraModel CameraData
		{
			get {
				if (p.Camera == null) { p.Camera = new CameraModel(); p.Camera.Shots.Add(new Shot { Beat = Math.Min(0, Math.Floor(p.BeatAt(0))), Kind = "follow" }); }
				return p.Camera;
			}
		}

		void CourseChanged() { p.CourseEdited = true; Changed(); }
		void CameraChanged() { p.CameraEdited = true; Changed(); }

		/// <summary>Where segment k starts (the course starts with the music).</summary>
		double SegStart(int k)
		{
			double b = p.BeatAt(0);
			for (int i = 0; i < k && i < CourseData.Segments.Count; i++) b += CourseData.Segments[i].Beats;
			return b;
		}

		double MusicEndBeat { get { return audio.Clip != null ? p.BeatAt(audio.Length * 1000.0) : (p.Charts[diff] != null && p.Charts[diff].Count > 0 ? p.Charts[diff][p.Charts[diff].Count - 1].EndBeat + 8 : 64); } }

		// ---- the tab -------------------------------------------------------------------------------

		void CourseTab(Rect area)
		{
			float bar = 52 * u;
			CourseToolbar(new Rect(area.x, area.y, area.width, bar));
			float tlH = Mathf.Min(250 * u, area.height * 0.32f);
			Rect tl = new Rect(area.x, area.yMax - tlH, area.width, tlH);
			float midY = area.y + bar + 14 * u, midH = tl.y - midY - 12 * u;
			float pvS = Mathf.Min(midH, area.width * 0.32f);
			Rect pv = new Rect(area.x, midY, pvS, pvS);
			float inspW = Mathf.Min(560 * u, area.width * 0.32f);
			Rect insp = new Rect(area.xMax - inspW, midY, inspW, midH);
			Rect mapArea = new Rect(pv.xMax + 14 * u, midY, insp.x - pv.xMax - 28 * u, midH);
			if (p.Charts[diff] != null) Preview(pv);
			else { Panel(pv); Ui.Fit(pv, "Add a chart to see it here.", 20 * u, Theme.PanelLabel, TextAnchor.MiddleCenter); }
			CourseMap(new Rect(mapArea.x, mapArea.y, mapArea.width, mapArea.height * 0.68f));
			CourseProfile(new Rect(mapArea.x, mapArea.y + mapArea.height * 0.68f + 10 * u, mapArea.width, mapArea.height * 0.32f - 10 * u));
			CourseInspector(insp);
			CourseTimeline(tl);
		}

		void CourseToolbar(Rect r)
		{
			float x = r.x;
			if (Button(new Rect(x, r.y, 270 * u, r.height), "Shape from the music", false, audio.Clip != null && CourseData.Points == null)) ShapeFromMusic(false);
			x += 276 * u;
			string[] names = { "GENTLE", "LIVELY", "WILD" };
			for (int i = 0; i < 3; i++) {
				if (Button(new Rect(x, r.y, 120 * u, r.height), names[i], (int)shapeStyle == i)) shapeStyle = (MusicShape.Style)i;
				x += 126 * u;
			}
			if (Button(new Rect(x, r.y, 140 * u, r.height), "Again", false, audio.Clip != null && CourseData.Points == null)) ShapeFromMusic(true);
			x += 166 * u;
			if (Button(new Rect(x, r.y, 220 * u, r.height), "Auto camera", false, audio.Clip != null)) AutoCamera();
			x += 226 * u;
			if (Button(new Rect(x, r.y, 230 * u, r.height), "Find the sections", false, audio.Clip != null)) FindSections();
			x += 256 * u;
			Label(new Rect(x, r.y, 90 * u, r.height), "SPEED", true);
			x += 84 * u;
			for (int sp = 5; sp <= 9; sp++) {
				if (x + 56 * u > r.xMax) break;
				if (Button(new Rect(x, r.y + 4 * u, 56 * u, r.height - 8 * u), sp.ToString(), Math.Abs(CourseData.Speed - sp) < 1e-6, CourseData.Points == null)) {
					Changing();
					CourseData.Speed = sp;
					CourseChanged();
				}
				x += 60 * u;
			}
		}

		void FindSections()
		{
			Changing();
			p.Sections = MusicShape.FindSections(p, audio.Peaks, EditorAudio.PeakRate);
			Changed();
			Say(p.Sections.Count + " sections found: " + string.Join(", ", p.Sections.ConvertAll(s => s.Name + " at bar " + (Math.Floor(s.Beat / 4) + 1)).ToArray()) + ".");
		}

		void ShapeFromMusic(bool again)
		{
			if (p.Sections.Count == 0) FindSections();
			if (again) shapeSeed++;
			Changing();
			p.Course = MusicShape.ShapeCourse(p, p.Sections, shapeStyle, shapeSeed, CourseData.Speed, MusicEndBeat);
			selSeg = -1;
			CourseChanged();
			Say("A " + shapeStyle.ToString().ToLowerInvariant() + " course on " + p.Sections.Count + " sections (Again for another one; every segment is yours to change).");
		}

		void AutoCamera()
		{
			if (p.Sections.Count == 0) FindSections();
			Changing();
			p.Camera = MusicShape.AutoCamera(p, p.Sections, shapeStyle);
			selShot = -1;
			CameraChanged();
			Say("A camera of " + p.Camera.Shots.Count + " shots, following the course.");
		}

		// ---- the map and the profile ---------------------------------------------------------------

		/// <summary>The course segment a time falls in (by the built course's times), or -1.</summary>
		int SegAtBeat(double beat)
		{
			if (CourseData.Points != null) return -1;
			double b = p.BeatAt(0);
			for (int i = 0; i < CourseData.Segments.Count; i++) {
				if (beat < b + CourseData.Segments[i].Beats) return beat >= b ? i : -1;
				b += CourseData.Segments[i].Beats;
			}
			return -1;
		}

		void CourseMap(Rect r)
		{
			Ui.VGrad(r, new Color(0.03f, 0.04f, 0.1f), new Color(0.06f, 0.07f, 0.16f));
			Ui.Frame(r, Theme.PanelFrame, 1.5f * u);
			Ui.Fit(new Rect(r.x + 10 * u, r.y + 6 * u, r.width - 20 * u, 22 * u), "The course from above (the rider starts at the bottom, heading up)", 15 * u, Theme.A(Color.white, 0.6f), TextAnchor.MiddleLeft);
			if (pvRail.Length < 2) { Ui.Fit(r, "Building...", 20 * u, Theme.PanelLabel, TextAnchor.MiddleCenter); return; }
			// fit (x, z) in, x to the left (the rider's right is the screen's right)
			float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
			foreach (RailPoint q in pvRail) { minX = Mathf.Min(minX, -q.X); maxX = Mathf.Max(maxX, -q.X); minZ = Mathf.Min(minZ, q.Z); maxZ = Mathf.Max(maxZ, q.Z); }
			float pad = 30 * u, sc = Mathf.Min((r.width - 2 * pad) / Mathf.Max(1f, maxX - minX), (r.height - 2 * pad - 20 * u) / Mathf.Max(1f, maxZ - minZ));
			Vector2 c0 = new Vector2(r.center.x - (minX + maxX) * 0.5f * sc, r.center.y + 10 * u + (minZ + maxZ) * 0.5f * sc);
			Func<float, float, Vector2> at = (x, z) => new Vector2(c0.x - x * sc, c0.y - z * sc);
			double cur = audio.Playing ? playBeat : cursorBeat;
			for (int i = 1; i < pvRail.Length; i++) {
				RailPoint a = pvRail[i - 1], b = pvRail[i];
				int seg = SegAtBeat(p.BeatAt(0.5 * (a.TimeMs + b.TimeMs)));
				Color col = seg == selSeg && seg >= 0 ? Theme.Accent : seg % 2 == 0 ? Theme.A(Theme.RailAhead, 0.9f) : Theme.A(new Color(0.55f, 0.85f, 1f), 0.7f);
				Ui.Line(at(a.X, a.Z), at(b.X, b.Z), col, (seg == selSeg ? 4f : 2.5f) * u);
			}
			// the segment boundaries, the rider at the cursor
			for (int k = 1; k < CourseData.Segments.Count && CourseData.Points == null; k++) {
				Vector3 q = RailAt(p.MsAt(SegStart(k)));
				Ui.Disc(at(q.x, q.z), 3.5f * u, Theme.A(Color.white, 0.6f), 10);
			}
			Vector3 rd = RailAt(p.MsAt(cur));
			Ui.Sprite(at(rd.x, rd.z), 18 * u, 0f, Art.Glow, Theme.RiderGlow, true);
			Ui.Disc(at(rd.x, rd.z), 5 * u, Theme.Rider, 14);
			// click: the cursor to the nearest point of the course
			Ev e = Ev.current;
			if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition)) {
				float best = float.MaxValue;
				int bi = -1;
				for (int i = 0; i < pvRail.Length; i++) {
					float d = (at(pvRail[i].X, pvRail[i].Z) - e.mousePosition).sqrMagnitude;
					if (d < best) { best = d; bi = i; }
				}
				if (bi >= 0) { cursorBeat = Math.Round(p.BeatAt(pvRail[bi].TimeMs)); selSeg = SegAtBeat(cursorBeat); selShot = -1; }
				e.Use();
			}
		}

		void CourseProfile(Rect r)
		{
			Ui.VGrad(r, new Color(0.03f, 0.04f, 0.1f), new Color(0.06f, 0.07f, 0.16f));
			Ui.Frame(r, Theme.PanelFrame, 1.5f * u);
			Ui.Fit(new Rect(r.x + 10 * u, r.y + 4 * u, r.width - 20 * u, 20 * u), "Height along the song", 14 * u, Theme.A(Color.white, 0.6f), TextAnchor.MiddleLeft);
			if (pvRail.Length < 2) return;
			float minY = float.MaxValue, maxY = float.MinValue;
			foreach (RailPoint q in pvRail) { minY = Mathf.Min(minY, q.Y); maxY = Mathf.Max(maxY, q.Y); }
			if (maxY - minY < 1f) { minY -= 1f; maxY += 1f; }
			float t0 = pvRail[0].TimeMs, t1 = pvRail[pvRail.Length - 1].TimeMs, pad = 12 * u;
			Func<RailPoint, Vector2> at = q => new Vector2(r.x + pad + (q.TimeMs - t0) / Mathf.Max(1f, t1 - t0) * (r.width - 2 * pad),
			                                               r.yMax - pad - (q.Y - minY) / (maxY - minY) * (r.height - 2 * pad - 20 * u));
			for (int i = 1; i < pvRail.Length; i++) Ui.Line(at(pvRail[i - 1]), at(pvRail[i]), Theme.A(Theme.RailAhead, 0.85f), 2f * u);
			float cx = r.x + pad + (float)((p.MsAt(audio.Playing ? playBeat : cursorBeat) - t0) / Mathf.Max(1f, t1 - t0)) * (r.width - 2 * pad);
			if (cx >= r.x && cx <= r.xMax) Ui.Fill(new Rect(cx - 1, r.y, 2, r.height), Theme.Accent);
		}

		// ---- the timeline's lanes ---------------------------------------------------------------------

		float SegLaneY { get { return tlRect.y + tlRect.height * 0.62f; } }
		float ShotLaneY { get { return tlRect.y + tlRect.height * 0.86f; } }

		void CourseTimeline(Rect r)
		{
			// the lanes take their clicks before the timeline's (which would move the cursor)
			tlRect = r;
			tlFrom = viewStart;
			tlBeats = viewBeats;
			LaneMouse(Ev.current);
			Timeline(r, viewStart, viewBeats, false);
			DrawLanes(r);
		}

		void DrawLanes(Rect r)
		{
			float lh = 26 * u, sy = SegLaneY, hy = ShotLaneY;
			Ui.Text(new Rect(r.x + 6 * u, sy - lh * 0.5f - 18 * u, 200 * u, 16 * u), "COURSE", 12 * u, Theme.A(Color.white, 0.5f), TextAnchor.MiddleLeft, true);
			Ui.Text(new Rect(r.x + 6 * u, hy - lh * 0.5f - 18 * u, 200 * u, 16 * u), "CAMERA", 12 * u, Theme.A(Color.white, 0.5f), TextAnchor.MiddleLeft, true);
			if (CourseData.Points != null) {
				Ui.Fit(new Rect(r.x + 80 * u, sy - lh * 0.5f, r.width - 100 * u, lh), "This course is points (made elsewhere): shown, not edited here.", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			} else {
				for (int k = 0; k < CourseData.Segments.Count; k++) {
					Segment s = CourseData.Segments[k];
					float a = Mathf.Max(r.x, BeatX(SegStart(k))), b = Mathf.Min(r.xMax, BeatX(SegStart(k) + s.Beats));
					if (b <= a) continue;
					Color col = s.Turn > 0 ? new Color(0.95f, 0.45f, 0.3f) : s.Turn < 0 ? new Color(0.35f, 0.6f, 1f) : new Color(0.5f, 0.55f, 0.65f);
					if (s.Climb != 0) col = Color.Lerp(col, s.Climb > 0 ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.85f, 0.3f), 0.45f);
					Rect blk = new Rect(a + 1, sy - lh * 0.5f, b - a - 2, lh);
					Ui.Fill(blk, Theme.A(col, k == selSeg ? 0.95f : 0.6f));
					if (k == selSeg) Ui.Frame(blk, Color.white, 2f * u);
					Ui.Fit(new Rect(blk.x + 4 * u, blk.y, blk.width - 8 * u, blk.height), SegLabel(s), 14 * u, Color.white, TextAnchor.MiddleLeft, true);
				}
			}
			if (p.Camera != null && p.Camera.Keys != null && p.Camera.Shots.Count == 0) {
				Ui.Fit(new Rect(r.x + 80 * u, hy - lh * 0.5f, r.width - 100 * u, lh), "This camera is keys (made elsewhere): shown in the preview; Auto camera replaces it with shots.", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				return;
			}
			List<Shot> shots = CameraData.Shots;
			for (int k = 0; k < shots.Count; k++) {
				Shot s = shots[k];
				double end = k + 1 < shots.Count ? shots[k + 1].Beat : Math.Max(s.Beat + 8, MusicEndBeat);
				float a = Mathf.Max(r.x, BeatX(s.Beat)), b = Mathf.Min(r.xMax, BeatX(end));
				if (b <= a) continue;
				Color col = Color.HSVToRGB(Mathf.Repeat(Array.IndexOf(Shot.Kinds, s.Kind) * 0.11f + 0.55f, 1f), 0.45f, 0.85f);
				Rect blk = new Rect(a + 1, hy - lh * 0.5f, b - a - 2, lh);
				Ui.Fill(blk, Theme.A(col, k == selShot ? 0.95f : 0.6f));
				if (s.Blend > 0 && BeatX(s.Beat) >= r.x) {
					float bx = BeatX(s.Beat - s.Blend);
					Ui.Triangle(new Vector2(bx, blk.yMax), new Vector2(blk.x, blk.y), new Vector2(blk.x, blk.yMax), Theme.A(col, 0.5f));
				}
				if (k == selShot) Ui.Frame(blk, Color.white, 2f * u);
				Ui.Fit(new Rect(blk.x + 4 * u, blk.y, blk.width - 8 * u, blk.height), s.Label, 14 * u, Color.white, TextAnchor.MiddleLeft, true);
			}
		}

		static string SegLabel(Segment s)
		{
			string t = s.Turn > 0 ? "R" + Json.Num(s.Turn) : s.Turn < 0 ? "L" + Json.Num(-s.Turn) : "";
			string c = s.Climb > 0 ? "up " + Json.Num(s.Climb) : s.Climb < 0 ? "down " + Json.Num(-s.Climb) : "";
			string all = (t + " " + c).Trim();
			return all.Length > 0 ? all : "straight";
		}

		void LaneMouse(Ev e)
		{
			Vector2 m = e.mousePosition;
			float lh = 26 * u;
			bool inSeg = Mathf.Abs(m.y - SegLaneY) < lh * 0.6f, inShot = Mathf.Abs(m.y - ShotLaneY) < lh * 0.6f;
			if (e.type == EventType.MouseDown && tlRect.Contains(m) && (inSeg || inShot)) {
				double b = XBeat(m.x);
				GUIUtility.keyboardControl = 0;
				if (inSeg && CourseData.Points == null) {
					selShot = -1;
					// a boundary within 6 pixels: drag it (the segment before it gets longer or shorter)
					for (int k = 0; k < CourseData.Segments.Count; k++)
						if (Mathf.Abs(BeatX(SegStart(k + 1)) - m.x) < 6 * u) { laneDrag = LaneDrag.Boundary; laneDragIndex = k; selSeg = k; Changing(); e.Use(); return; }
					selSeg = SegAtBeat(b);
				} else if (inShot) {
					selSeg = -1;
					selShot = -1;
					for (int k = CameraData.Shots.Count - 1; k >= 0; k--) if (CameraData.Shots[k].Beat <= b + 1e-6) { selShot = k; break; }
					if (e.button == 1 && selShot > 0) { Changing(); CameraData.Shots.RemoveAt(selShot); selShot = -1; CameraChanged(); }
					else if (selShot > 0 && Mathf.Abs(BeatX(CameraData.Shots[selShot].Beat) - m.x) < 10 * u) { laneDrag = LaneDrag.Shot; laneDragIndex = selShot; Changing(); }
				}
				e.Use();
				return;
			}
			if (e.type == EventType.MouseDrag && laneDrag != LaneDrag.None) {
				double b = Math.Round(XBeat(m.x));
				if (laneDrag == LaneDrag.Boundary) {
					double len = Math.Max(1, b - SegStart(laneDragIndex));
					if (len != CourseData.Segments[laneDragIndex].Beats) { CourseData.Segments[laneDragIndex].Beats = len; CourseChanged(); }
				} else {
					List<Shot> sh = CameraData.Shots;
					double lo = sh[laneDragIndex - 1].Beat + 1, hi = laneDragIndex + 1 < sh.Count ? sh[laneDragIndex + 1].Beat - 1 : 1e9;
					b = Math.Max(lo, Math.Min(hi, b));
					if (b != sh[laneDragIndex].Beat) { sh[laneDragIndex].Beat = b; CameraChanged(); }
				}
				e.Use();
				return;
			}
			if (e.type == EventType.MouseUp && laneDrag != LaneDrag.None) { laneDrag = LaneDrag.None; e.Use(); }
		}

		// ---- the inspector ------------------------------------------------------------------------------

		void CourseInspector(Rect r)
		{
			Panel(r);
			float x = r.x + 18 * u, w = r.width - 36 * u, y = r.y + 14 * u, rh = 40 * u;
			if (selSeg >= CourseData.Segments.Count) selSeg = -1;
			if (selShot >= CameraData.Shots.Count) selShot = -1;
			if (selSeg >= 0) SegmentPanel(x, y, w, rh, r);
			else if (selShot >= 0) ShotPanel(x, y, w, rh, r);
			else CourseOverview(x, y, w, rh, r);
		}

		void SegmentPanel(float x, float y, float w, float rh, Rect r)
		{
			Segment s = CourseData.Segments[selSeg];
			double a = SegStart(selSeg);
			Ui.Text(new Rect(x, y, w, 32 * u), "Segment " + (selSeg + 1), 24 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			Ui.Fit(new Rect(x + w * 0.45f, y, w * 0.55f, 32 * u), "beats " + StageProject.Fmt(a) + " to " + StageProject.Fmt(a + s.Beats), 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 44 * u;
			double v;
			Label(new Rect(x, y, 150 * u, rh), "Beats", true);
			if (Number(new Rect(x + 150 * u, y, w - 150 * u, rh), "sgb", s.Beats, 1, 0.25, 4096, "0.##", out v)) { Changing(); s.Beats = v; CourseChanged(); }
			y += rh + 8 * u;
			Label(new Rect(x, y, 150 * u, rh), "Turn (right +)", true);
			if (Number(new Rect(x + 150 * u, y, w - 150 * u, rh), "sgt", s.Turn, 15, -1440, 1440, "0.#", out v)) { Changing(); s.Turn = v; CourseChanged(); }
			y += rh + 8 * u;
			Label(new Rect(x, y, 150 * u, rh), "Climb (up +)", true);
			if (Number(new Rect(x + 150 * u, y, w - 150 * u, rh), "sgc", s.Climb, 5, -720, 720, "0.#", out v)) { Changing(); s.Climb = v; CourseChanged(); }
			y += rh + 8 * u;
			Label(new Rect(x, y, 150 * u, rh), "Speed (0: the course's)", true);
			if (Number(new Rect(x + 150 * u, y, w - 150 * u, rh), "sgs", s.Speed, 1, 0, 100, "0.#", out v)) { Changing(); s.Speed = v; CourseChanged(); }
			y += rh + 14 * u;
			string[] q = { "Straight", "Left 45", "Left 90", "Right 45", "Right 90", "Climb", "Dive", "Spiral L", "Spiral R" };
			float bw = (w - 2 * 6 * u) / 3;
			for (int i = 0; i < q.Length; i++) {
				if (Button(new Rect(x + (i % 3) * (bw + 6 * u), y + (i / 3) * (rh + 6 * u), bw, rh), q[i])) {
					Changing();
					switch (i) {
					case 0: s.Turn = 0; s.Climb = 0; break;
					case 1: s.Turn = -45; break;
					case 2: s.Turn = -90; break;
					case 3: s.Turn = 45; break;
					case 4: s.Turn = 90; break;
					case 5: s.Climb = 20; break;
					case 6: s.Climb = -20; break;
					case 7: s.Turn = -360; s.Climb = 10; break;
					case 8: s.Turn = 360; s.Climb = 10; break;
					}
					CourseChanged();
				}
			}
			y += 3 * (rh + 6 * u) + 10 * u;
			bw = (w - 2 * 6 * u) / 3;
			if (Button(new Rect(x, y, bw, rh), "Insert after")) { Changing(); CourseData.Segments.Insert(selSeg + 1, new Segment { Beats = 8 }); selSeg++; CourseChanged(); }
			if (Button(new Rect(x + bw + 6 * u, y, bw, rh), "Split at cursor", false, cursorBeat > a + 0.25 && cursorBeat < a + s.Beats - 0.25)) {
				Changing();
				double f = (cursorBeat - a) / s.Beats;
				Segment t = new Segment { Beats = s.Beats - (cursorBeat - a), Turn = s.Turn * (1 - f), Climb = s.Climb * (1 - f), Speed = s.Speed };
				s.Beats = cursorBeat - a;
				s.Turn *= f;
				s.Climb *= f;
				CourseData.Segments.Insert(selSeg + 1, t);
				CourseChanged();
			}
			if (Button(new Rect(x + 2 * (bw + 6 * u), y, bw, rh), "Delete")) { Changing(); CourseData.Segments.RemoveAt(selSeg); selSeg = Math.Min(selSeg, CourseData.Segments.Count - 1); CourseChanged(); }
		}

		void ShotPanel(float x, float y, float w, float rh, Rect r)
		{
			Shot s = CameraData.Shots[selShot];
			Ui.Text(new Rect(x, y, w, 32 * u), s.Label, 24 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			double end = selShot + 1 < CameraData.Shots.Count ? CameraData.Shots[selShot + 1].Beat : MusicEndBeat;
			Ui.Fit(new Rect(x + w * 0.4f, y, w * 0.6f, 32 * u), "beats " + StageProject.Fmt(s.Beat) + " to " + StageProject.Fmt(end), 16 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 42 * u;
			float bw = (w - 3 * 5 * u) / 4;
			for (int i = 0; i < Shot.Kinds.Length; i++) {
				string k = Shot.Kinds[i];
				if (Button(new Rect(x + (i % 4) * (bw + 5 * u), y + (i / 4) * (34 * u), bw, 30 * u), k.Replace('_', ' '), s.Kind == k, k != "free")) {
					Changing();
					s.Kind = k;
					s.Course = k != "free";
					CameraChanged();
				}
			}
			y += 4 * 34 * u + 10 * u;
			double v;
			Label(new Rect(x, y, 170 * u, rh), "Blend in (beats)", true);
			if (selShot > 0 && Number(new Rect(x + 170 * u, y, w - 170 * u, rh), "shb", s.Blend, 1, 0, Math.Max(0, s.Beat - CameraData.Shots[selShot - 1].Beat), "0.##", out v)) { Changing(); s.Blend = v; CameraChanged(); }
			if (selShot == 0) Label(new Rect(x + 170 * u, y, w - 170 * u, rh), "the first shot", true);
			y += rh + 8 * u;
			if (Button(new Rect(x, y, w, rh), s.Course ? "Turns with the course" : "Fixed to the world", s.Course, s.Kind != "free")) { Changing(); s.Course = !s.Course; CameraChanged(); }
			y += rh + 10 * u;
			string[] names = { "Distance", "Elevation", "Yaw (from behind)", "Roll", "Spin (degrees)" };
			string[] ids = { "shd", "she", "shy", "shr", "shs" };
			for (int i = 0; i < 5; i++) {
				double cur = i == 0 ? s.Dist : i == 1 ? s.Elev : i == 2 ? s.Yaw : i == 3 ? s.Roll : s.Spin;
				Label(new Rect(x, y, 170 * u, rh), names[i], true);
				bool set = !double.IsNaN(cur);
				double shown = set ? cur : KindDefault(s.Kind, i);
				if (Number(new Rect(x + 170 * u, y, w - 170 * u - 90 * u, rh), ids[i], shown, i == 0 ? 2 : 15, i == 0 ? 1 : -3600, i == 0 ? 500 : 3600, "0.#", out v)) {
					Changing();
					if (i == 0) s.Dist = v; else if (i == 1) s.Elev = v; else if (i == 2) s.Yaw = v; else if (i == 3) s.Roll = v; else s.Spin = v;
					CameraChanged();
				}
				if (Button(new Rect(x + w - 82 * u, y, 82 * u, rh), "reset", false, set)) {
					Changing();
					if (i == 0) s.Dist = double.NaN; else if (i == 1) s.Elev = double.NaN; else if (i == 2) s.Yaw = double.NaN; else if (i == 3) s.Roll = double.NaN; else s.Spin = double.NaN;
					CameraChanged();
				}
				y += rh + 6 * u;
			}
			y += 6 * u;
			if (selShot > 0 && Button(new Rect(x, y, 160 * u, rh), "Delete")) { Changing(); CameraData.Shots.RemoveAt(selShot); selShot = -1; CameraChanged(); }
		}

		/// <summary>A shot kind's own numbers (project.c k_presets): distance, elevation, yaw, roll, spin.</summary>
		static double KindDefault(string kind, int which)
		{
			double[] d = { 20, 120, 0 };
			switch (kind) {
			case "near": d = new double[] { 14, 125, 0 }; break;
			case "far": d = new double[] { 32, 120, 0 }; break;
			case "high": d = new double[] { 24, 100, 0 }; break;
			case "low": d = new double[] { 16, 160, 0 }; break;
			case "top": d = new double[] { 30, 90, 0 }; break;
			case "behind": d = new double[] { 20, 175, 0 }; break;
			case "side_right": d = new double[] { 20, 145, 90 }; break;
			case "side_left": d = new double[] { 20, 145, -90 }; break;
			case "front": d = new double[] { 22, 140, 180 }; break;
			}
			if (which < 3) return d[which];
			return which == 4 && kind == "spin" ? 360 : 0;
		}

		void CourseOverview(float x, float y, float w, float rh, Rect r)
		{
			Ui.Text(new Rect(x, y, w, 32 * u), "Course and camera", 24 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 42 * u;
			string course = CourseData.Points != null ? "The course is " + CourseData.Points.Count + " points." :
				CourseData.Segments.Count + " segments, " + StageProject.Fmt(CourseData.Speed) + " units a beat";
			Ui.Fit(new Rect(x, y, w, 28 * u), course, 18 * u, Theme.PanelText, TextAnchor.MiddleLeft);
			y += 32 * u;
			Ui.Fit(new Rect(x, y, w, 28 * u), CameraData.Shots.Count + " camera shots", 18 * u, Theme.PanelText, TextAnchor.MiddleLeft);
			y += 40 * u;
			float bw = (w - 6 * u) / 2;
			if (Button(new Rect(x, y, bw, rh), "Add a segment", false, CourseData.Points == null)) { Changing(); CourseData.Segments.Add(new Segment { Beats = 8 }); selSeg = CourseData.Segments.Count - 1; CourseChanged(); }
			if (Button(new Rect(x + bw + 6 * u, y, bw, rh), "Shot at the cursor")) {
				double b = Math.Round(cursorBeat);
				if (CameraData.Shots.Exists(s => Math.Abs(s.Beat - b) < 1e-6)) Say("There is a shot on that beat already.", true);
				else {
					Changing();
					CameraData.Shots.Add(new Shot { Beat = b, Kind = "high", Blend = 2 });
					CameraData.Shots.Sort((a2, b2) => a2.Beat.CompareTo(b2.Beat));
					selShot = CameraData.Shots.FindIndex(s => Math.Abs(s.Beat - b) < 1e-6);
					CameraChanged();
				}
			}
			y += rh + 8 * u;
			// a camera stop: the camera holds where it is while the course runs on, then follows again
			double nb;
			if (Button(new Rect(x, y, bw, rh), "Camera stop at the cursor")) CameraStop(stopBeats);
			Label(new Rect(x + bw + 6 * u, y, 70 * u, rh), "beats", true);
			if (Number(new Rect(x + bw + 76 * u, y, bw - 70 * u, rh), "stopb", stopBeats, 1, 0.25, 64, "0.##", out nb)) stopBeats = nb;
			y += rh + 20 * u;
			Ui.Text(new Rect(x, y, w, 28 * u), "Sections", 20 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			y += 34 * u;
			if (p.Sections.Count == 0) { Ui.Fit(new Rect(x, y, w, 26 * u), "None yet: Find the sections, or add one at the cursor.", 16 * u, Theme.PanelLabel, TextAnchor.MiddleLeft); y += 32 * u; }
			for (int i = 0; i < p.Sections.Count && y < r.yMax - 2 * rh - 20 * u; i++) {
				Section s = p.Sections[i];
				Label(new Rect(x, y, 110 * u, 36 * u), "bar " + (Math.Floor(s.Beat / 4) + 1), true);
				string nm = Field(new Rect(x + 110 * u, y, w - 110 * u - 100 * u, 36 * u), s.Name, "sec" + i);
				if (nm != s.Name) { Changing(); s.Name = nm; Changed(); }
				if (Button(new Rect(x + w - 92 * u, y, 92 * u, 36 * u), "remove")) { Changing(); p.Sections.RemoveAt(i); Changed(); break; }
				y += 42 * u;
			}
			if (Button(new Rect(x, Math.Min(y + 6 * u, r.yMax - rh - 14 * u), w, rh), "Add a section at the cursor's bar")) {
				double b = Math.Floor(cursorBeat / 4) * 4;
				if (!p.Sections.Exists(s => Math.Abs(s.Beat - b) < 1e-6)) {
					Changing();
					p.Sections.Add(new Section { Beat = b, Name = "section" });
					p.Sections.Sort((a2, b2) => a2.Beat.CompareTo(b2.Beat));
					Changed();
				}
			}
		}

		double stopBeats = 4;

		/// <summary>A camera stop (the games' gimmick): a FIXED shot at the cursor, cut to, then the shot that ran before it
		/// again, blended in over a beat, `beats` later.</summary>
		void CameraStop(double beats)
		{
			double b = Math.Round(cursorBeat * 4) / 4, e = b + beats;
			Shot before = null;
			foreach (Shot s in CameraData.Shots) if (s.Beat <= b + 1e-6) before = s;
			if (before != null && before.Kind == "fixed" && Math.Abs(before.Beat - b) > 1e-6) { Say("The camera is already stopped there.", true); return; }
			Changing();
			CameraData.Shots.RemoveAll(s => s.Beat > b - 1e-6 && s.Beat < e - 1e-6);
			CameraData.Shots.Add(new Shot { Beat = b, Kind = "fixed", Blend = 0 });
			if (!CameraData.Shots.Exists(s => Math.Abs(s.Beat - e) < 1e-6)) {
				Shot back = before != null && before.Beat < b - 1e-6 ? before.Clone() : new Shot { Kind = "follow" };
				back.Beat = e;
				back.Blend = Math.Min(1, beats);
				CameraData.Shots.Add(back);
			}
			CameraData.Shots.Sort((a2, b2) => a2.Beat.CompareTo(b2.Beat));
			selShot = CameraData.Shots.FindIndex(s => Math.Abs(s.Beat - b) < 1e-6);
			CameraChanged();
			Say(string.Format("The camera stops at beat {0} for {1} beats while the course runs on, then follows again.", StageProject.Fmt(b), StageProject.Fmt(beats)));
		}

		void CourseKeys(Ev e)
		{
			switch (e.keyCode) {
			case KeyCode.LeftArrow: cursorBeat = Math.Round(cursorBeat) - (e.control ? 4 : 1); ShowCursor(); e.Use(); break;
			case KeyCode.RightArrow: cursorBeat = Math.Round(cursorBeat) + (e.control ? 4 : 1); ShowCursor(); e.Use(); break;
			case KeyCode.Escape: selSeg = selShot = -1; e.Use(); break;
			case KeyCode.Delete:
				if (selShot > 0) { Changing(); CameraData.Shots.RemoveAt(selShot); selShot = -1; CameraChanged(); }
				else if (selSeg >= 0 && CourseData.Points == null) { Changing(); CourseData.Segments.RemoveAt(selSeg); selSeg = -1; CourseChanged(); }
				e.Use();
				break;
			}
		}
	}
}
