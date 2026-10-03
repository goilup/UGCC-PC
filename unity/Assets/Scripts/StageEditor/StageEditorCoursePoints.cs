// StageEditorCoursePoints.cs -- the COURSE & CAMERA tab's course as points
// [beat, x, y, z] (an import's, or segments made into points): each point a
// handle on the map from above (drag it across the ground) and on the height
// view (drag it up or down), its beat and place in the inspector, a point added
// after it or deleted, and the rest of the course bent or raised from it with
// the camera keys after it turned along (they show the bent course as they
// showed it before).  Places where the course jumps or runs much faster than
// elsewhere are marked red.  The preview follows each change at once (the
// course made as the build makes it, stagebuild.c build_rail).
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		int selPoint = -1;
		enum PointDrag { None, Map, Height }
		PointDrag pointDrag;
		Vector2 mapC0, profC0;                  // the map's and the height view's mapping, held while a point is dragged
		float mapSc, profSc, profMinY;
		List<int> fastPoints = new List<int>();
		int fastStamp = -1;
		List<CoursePoint> fastOf;

		bool PointsCourse { get { return p.Course != null && p.Course.Points != null; } }

		/// <summary>After a live edit of the course (a point dragged): the preview's course made again at once, built once
		/// the drag ends.</summary>
		void CourseTouched()
		{
			editStamp++;
			p.CourseEdited = true;
			dirty = true;
			liveRail = RailOfPoints();
		}

		/// <summary>The course of points as the build makes it (stagebuild.c build_rail).</summary>
		RailPoint[] RailOfPoints()
		{
			List<CoursePoint> pts = CourseData.Points;
			if (pts == null || pts.Count < 2) return null;
			bool ext = CourseData.Extend;
			List<RailPoint> r = new List<RailPoint>(pts.Count + 2);
			for (int i = 0; i < pts.Count; i++) {
				CoursePoint q = pts[i];
				int t = KeyMs(q.Beat);
				if (i == 0 && ext && t > 0) RailAdd(r, 0, q.X, q.Y, q.Z);
				if (!ext && r.Count > 0) r.Add(new RailPoint { TimeMs = t, X = (float)q.X, Y = (float)q.Y, Z = (float)q.Z });
				else RailAdd(r, t, q.X, q.Y, q.Z);
			}
			int end = pvRail.Length > 0 ? pvRail[pvRail.Length - 1].TimeMs : 0;
			if (ext && r.Count >= 2 && r[r.Count - 1].TimeMs < end) {
				RailPoint a = r[r.Count - 2], z = r[r.Count - 1];
				double dt = z.TimeMs - a.TimeMs, db = dt > 0 ? (end - z.TimeMs) / dt : 0;
				RailAdd(r, end, z.X + (z.X - a.X) * db, z.Y + (z.Y - a.Y) * db, z.Z + (z.Z - a.Z) * db);
			}
			float len = 0;
			for (int i = 0; i < r.Count; i++) {
				if (i > 0) len += new Vector3(r[i].X - r[i - 1].X, r[i].Y - r[i - 1].Y, r[i].Z - r[i - 1].Z).magnitude;
				RailPoint q = r[i];
				q.CumLen = len;
				r[i] = q;
			}
			return r.ToArray();
		}

		static void RailAdd(List<RailPoint> r, int t, double x, double y, double z)
		{
			if (t < 0) t = 0;
			if (r.Count > 0 && t <= r[r.Count - 1].TimeMs) return;           // the same ms: the first point stands
			r.Add(new RailPoint { TimeMs = t, X = (float)x, Y = (float)y, Z = (float)z });
		}

		/// <summary>The points the course jumps to (no time to get there) or runs into much faster than it usually goes.</summary>
		List<int> FastPoints()
		{
			List<CoursePoint> pts = CourseData.Points;
			if (pts == null) { fastPoints.Clear(); return fastPoints; }
			if (fastOf == pts && fastStamp == editStamp) return fastPoints;
			fastOf = pts;
			fastStamp = editStamp;
			fastPoints = new List<int>();
			List<double> speeds = new List<double>();
			double[] dist = new double[pts.Count], dt = new double[pts.Count];
			for (int i = 1; i < pts.Count; i++) {
				double dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y, dz = pts[i].Z - pts[i - 1].Z;
				dist[i] = Math.Sqrt(dx * dx + dy * dy + dz * dz);
				dt[i] = KeyMs(pts[i].Beat) - KeyMs(pts[i - 1].Beat);
				if (dt[i] > 0 && dist[i] > 1e-6) speeds.Add(dist[i] / dt[i]);
			}
			if (speeds.Count == 0) return fastPoints;
			speeds.Sort();
			double med = speeds[speeds.Count / 2];
			for (int i = 1; i < pts.Count; i++)
				if ((dt[i] <= 0 && dist[i] > 0.5) || (dt[i] > 0 && dist[i] > 2 && dist[i] / dt[i] > 4 * med)) fastPoints.Add(i);
			return fastPoints;
		}

		// ---- the handles on the map and the height view ------------------------------------------------

		/// <summary>The points on the map (after the course is drawn); a click near one picks it, a drag moves it.</summary>
		void PointHandles(Rect r, Func<float, float, Vector2> at)
		{
			List<CoursePoint> pts = CourseData.Points;
			List<int> fast = FastPoints();
			float hs = Mathf.Clamp(r.width / Mathf.Max(1, pts.Count) * 0.4f, 2.5f * u, 5f * u);
			for (int i = 0; i < pts.Count; i++) {
				Vector2 s = at((float)pts[i].X, (float)pts[i].Z);
				if (!r.Contains(s)) continue;
				bool bad = fast.Contains(i);
				if (i == selPoint) continue;
				Ui.Fill(new Rect(s.x - hs, s.y - hs, 2 * hs, 2 * hs), bad ? Theme.Error : Theme.A(Color.white, 0.5f));
			}
			if (selPoint >= 0 && selPoint < pts.Count) {
				Vector2 s = at((float)pts[selPoint].X, (float)pts[selPoint].Z);
				Ui.Fill(new Rect(s.x - 6 * u, s.y - 6 * u, 12 * u, 12 * u), Theme.Accent);
				Ui.Frame(new Rect(s.x - 6 * u, s.y - 6 * u, 12 * u, 12 * u), Color.white, 1.5f * u);
			}
		}

		/// <summary>The mouse on the map for the points; true when it was theirs.</summary>
		bool PointMapMouse(Ev e, Rect r, Func<float, float, Vector2> at, Vector2 c0, float sc)
		{
			List<CoursePoint> pts = CourseData.Points;
			if (pointDrag == PointDrag.Map) {
				if (e.type == EventType.MouseDrag && selPoint >= 0 && selPoint < pts.Count) {
					Vector2 m = e.mousePosition;
					CoursePoint q = pts[selPoint];
					q.X = Math.Round((mapC0.x - m.x) / mapSc, 2);
					q.Z = Math.Round((mapC0.y - m.y) / mapSc, 2);
					q.Edited = true;
					CourseTouched();
					e.Use();
					return true;
				}
				if (e.type == EventType.MouseUp) { pointDrag = PointDrag.None; CourseChanged(); e.Use(); return true; }
				return false;
			}
			if (e.type != EventType.MouseDown || e.button != 0 || !r.Contains(e.mousePosition)) return false;
			int best = PointNear(e.mousePosition, i => at((float)pts[i].X, (float)pts[i].Z));
			if (best < 0) return false;
			PickPoint(best);
			Changing();
			pointDrag = PointDrag.Map;
			mapC0 = c0;
			mapSc = sc;
			e.Use();
			return true;
		}

		/// <summary>The point whose handle is within 10 pixels of m (the nearest; the selected one first), or -1.</summary>
		int PointNear(Vector2 m, Func<int, Vector2> at)
		{
			List<CoursePoint> pts = CourseData.Points;
			float lim = 10 * u * 10 * u, bd = lim;
			int best = -1;
			if (selPoint >= 0 && selPoint < pts.Count && (at(selPoint) - m).sqrMagnitude < lim) return selPoint;
			for (int i = 0; i < pts.Count; i++) {
				float d = (at(i) - m).sqrMagnitude;
				if (d < bd) { bd = d; best = i; }
			}
			return best;
		}

		void PickPoint(int i)
		{
			selPoint = i;
			selKey = selSeg = selShot = -1;
			cursorBeat = CourseData.Points[i].Beat;
			ShowCursor();
		}

		/// <summary>The points on the height view (time across, height up), and their mouse.</summary>
		void PointHeights(Rect r, Func<double, double, Vector2> at, float t0, float ts, float minY, float sc)
		{
			List<CoursePoint> pts = CourseData.Points;
			for (int i = 0; i < pts.Count; i++) {
				if (i != selPoint && pts.Count > 400) continue;                 // a long course: only the chosen one
				Vector2 s = at(KeyMs(pts[i].Beat), pts[i].Y);
				if (!r.Contains(s)) continue;
				float hs = i == selPoint ? 5 * u : 2.5f * u;
				Ui.Fill(new Rect(s.x - hs, s.y - hs, 2 * hs, 2 * hs), i == selPoint ? Theme.Accent : Theme.A(Color.white, 0.6f));
			}
			Ev e = Ev.current;
			if (pointDrag == PointDrag.Height) {
				if (e.type == EventType.MouseDrag && selPoint >= 0 && selPoint < pts.Count) {
					CoursePoint q = pts[selPoint];
					q.Y = Math.Round(profMinY + (profC0.y - e.mousePosition.y) / profSc, 2);
					q.Edited = true;
					CourseTouched();
					e.Use();
				} else if (e.type == EventType.MouseUp) { pointDrag = PointDrag.None; CourseChanged(); e.Use(); }
				return;
			}
			if (e.type != EventType.MouseDown || e.button != 0 || !r.Contains(e.mousePosition)) return;
			int best = PointNear(e.mousePosition, i => at(KeyMs(pts[i].Beat), pts[i].Y));
			if (best < 0) return;
			PickPoint(best);
			Changing();
			pointDrag = PointDrag.Height;
			profC0 = new Vector2(r.x, at(0, minY).y);
			profSc = sc;
			profMinY = minY;
			e.Use();
		}

		// ---- the inspector -----------------------------------------------------------------------------------

		void PointPanel(float x, float y, float w, float rh, Rect r)
		{
			List<CoursePoint> pts = CourseData.Points;
			CoursePoint q = pts[selPoint];
			float bh = 34 * u, gap = 6 * u, lw = w * 0.3f;
			Ui.Text(new Rect(x, y, w * 0.6f, 30 * u), "Course point " + (selPoint + 1) + " of " + pts.Count, 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			Ui.Fit(new Rect(x + w * 0.6f, y, w * 0.4f, 30 * u), "bar " + (Math.Floor(q.Beat / 4) + 1), 15 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 36 * u;
			string say = "The rider runs in a straight line from point to point, reaching each one on its beat. Drag a point on the map to move it across the ground, or on the height view to raise or lower it.";
			if (FastPoints().Contains(selPoint)) say += " The course jumps or runs much faster than usual into this point.";
			y += Mathf.Min(Ui.Para(new Rect(x, y, w, 90 * u), say, 16 * u, Theme.PanelText), 90 * u) + 8 * u;
			double v;
			Label(new Rect(x, y, lw, bh), "Beat", true);
			double lo = selPoint > 0 ? pts[selPoint - 1].Beat : -1e6, hi = selPoint + 1 < pts.Count ? pts[selPoint + 1].Beat : 1e6;
			if (!CourseData.Extend) { lo = -1e6; hi = 1e6; }                     // (an import's points as the game has them: in any order)
			if (Number(new Rect(x + lw, y, w - lw, bh), "pb", q.Beat, 0.25, lo, hi, "0.####", out v)) PointEdit(c => c.Beat = v);
			y += bh + gap;
			double[] nv;
			if (Vec3Row(new Rect(x, y, w, bh), "Where (x, y, z)", "pw", new[] { q.X, q.Y, q.Z }, out nv, lw)) PointEdit(c => { c.X = nv[0]; c.Y = nv[1]; c.Z = nv[2]; });
			y += bh + gap + 4 * u;
			float hw = (w - 4 * u) / 2;
			if (Button(new Rect(x, y, hw, bh), "Add a point after")) AddPointAfter(selPoint);
			if (Button(new Rect(x + hw + 4 * u, y, hw, bh), "Delete", false, pts.Count > 2)) DeletePoint(selPoint);
			y += bh + gap + 6 * u;
			Ui.Fit(new Rect(x, y, w, 24 * u), "Bend the rest of the course here (the camera turns with it):", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			y += 28 * u;
			float qw = (w - 3 * 4 * u) / 4;
			string[] bends = { "Left 45", "Left 15", "Right 15", "Right 45" };
			double[] by = { 45, 15, -15, -45 };
			for (int i = 0; i < 4; i++)
				if (Button(new Rect(x + i * (qw + 4 * u), y, qw, bh), bends[i], false, selPoint + 1 < pts.Count)) BendFrom(selPoint, by[i]);
			y += bh + gap;
			string[] lifts = { "Down 5", "Down 1", "Up 1", "Up 5" };
			double[] ly = { -5, -1, 1, 5 };
			for (int i = 0; i < 4; i++)
				if (Button(new Rect(x + i * (qw + 4 * u), y, qw, bh), lifts[i], false, selPoint + 1 < pts.Count)) LiftFrom(selPoint, ly[i]);
		}

		void PointEdit(Action<CoursePoint> f)
		{
			if (selPoint < 0 || selPoint >= CourseData.Points.Count) return;
			Changing();
			CoursePoint q = CourseData.Points[selPoint];
			f(q);
			q.Edited = true;
			CourseChanged();
			liveRail = RailOfPoints();
		}

		void AddPointAfter(int i)
		{
			List<CoursePoint> pts = CourseData.Points;
			CoursePoint a = pts[i], n;
			if (i + 1 < pts.Count) {
				CoursePoint b = pts[i + 1];
				n = new CoursePoint { Beat = Json.Tidy((a.Beat + b.Beat) / 2), X = Json.Tidy((a.X + b.X) / 2, 3), Y = Json.Tidy((a.Y + b.Y) / 2, 3), Z = Json.Tidy((a.Z + b.Z) / 2, 3), Edited = true };
			} else {
				CoursePoint z = i > 0 ? pts[i - 1] : a;
				double db = Math.Max(1, a.Beat - z.Beat), f = 4 / db;
				n = new CoursePoint { Beat = a.Beat + 4, X = a.X + (a.X - z.X) * f, Y = a.Y + (a.Y - z.Y) * f, Z = a.Z + (a.Z - z.Z) * f, Edited = true };
			}
			Changing();
			pts.Insert(i + 1, n);
			selPoint = i + 1;
			cursorBeat = n.Beat;
			CourseChanged();
			liveRail = RailOfPoints();
		}

		void DeletePoint(int i)
		{
			List<CoursePoint> pts = CourseData.Points;
			if (pts.Count <= 2) { Say("A course needs two points at least.", true); return; }
			Changing();
			pts.RemoveAt(i);
			selPoint = Math.Min(i, pts.Count - 1);
			CourseChanged();
			liveRail = RailOfPoints();
		}

		/// <summary>The course after point i turned by `deg` about it (left +), and the camera keys from its beat on with
		/// it (this difficulty's camera).</summary>
		void BendFrom(int i, double deg)
		{
			List<CoursePoint> pts = CourseData.Points;
			CoursePoint pv = pts[i];
			double[] pivot = { pv.X, pv.Y, pv.Z };
			Changing();
			for (int k = i + 1; k < pts.Count; k++) {
				double[] v = CamMath.Add(pivot, CamMath.RotY(new[] { pts[k].X - pv.X, pts[k].Y - pv.Y, pts[k].Z - pv.Z }, deg));
				pts[k].X = Json.Tidy(v[0], 4);
				pts[k].Z = Json.Tidy(v[2], 4);
				pts[k].Edited = true;
			}
			int turned = 0;
			if (KeysCamera)
				foreach (CamKey k in KeyList)
					if (k.Beat >= pv.Beat - 1e-9) { CamMath.Turn(k, deg, pivot); turned++; }
			CourseChanged();
			if (turned > 0) CameraChanged();
			liveRail = RailOfPoints();
			Say("The course bends " + (deg > 0 ? "left " : "right ") + Math.Abs(deg) + " degrees at point " + (i + 1) + (turned > 0 ? ", and " + turned + " camera keys turned with it." : ".") + OtherCameras());
		}

		/// <summary>The course after point i raised by dy, and the world points of the camera keys from its beat on with it.</summary>
		void LiftFrom(int i, double dy)
		{
			List<CoursePoint> pts = CourseData.Points;
			Changing();
			for (int k = i + 1; k < pts.Count; k++) { pts[k].Y = Json.Tidy(pts[k].Y + dy, 4); pts[k].Edited = true; }
			int moved = 0;
			if (KeysCamera)
				foreach (CamKey k in KeyList) {
					if (k.Beat < pts[i].Beat - 1e-9 || (!CamMath.UsesTarget(k.Place) && !CamMath.UsesEye(k.Place))) continue;
					if (CamMath.UsesTarget(k.Place)) k.Target = new[] { k.Target[0], k.Target[1] + dy, k.Target[2] };
					if (CamMath.UsesEye(k.Place)) k.Eye = new[] { k.Eye[0], k.Eye[1] + dy, k.Eye[2] };
					k.Edited = true;
					moved++;
				}
			CourseChanged();
			if (moved > 0) CameraChanged();
			liveRail = RailOfPoints();
			Say("The course from point " + (i + 1) + " on is " + Math.Abs(dy) + (dy > 0 ? " higher." : " lower.") + OtherCameras());
		}

		/// <summary>A note when other difficulties have cameras of their own on this course (they are not turned).</summary>
		string OtherCameras()
		{
			string own = "";
			for (int d = 0; d < 4; d++) if (d != diff && p.OwnFiles(d).Contains("camera") && !p.OwnFiles(d).Contains("course")) own += (own.Length > 0 ? ", " : "") + DiffName(d);
			return own.Length > 0 ? " (" + own + " has a camera of its own: open it to fix its view.)" : "";
		}

		/// <summary>The course's segments made into points: the course the build makes of them, each point to move.</summary>
		void SegmentsToPoints()
		{
			RailPoint[] r = pvRail;
			if (r.Length < 2 || !CourseAsBuilt) { Say("The course is still being built. Try again in a moment.", true); return; }
			Changing();
			CourseModel c = CourseData.Clone();
			c.Points = new List<CoursePoint>(r.Length);
			c.Extend = false;
			foreach (RailPoint q in r) c.Points.Add(new CoursePoint { Beat = BeatFor(q.TimeMs), X = F(q.X), Y = F(q.Y), Z = F(q.Z), Edited = true });
			c.Segments.Clear();
			p.Course = c;
			selSeg = -1;
			CourseChanged();
			Say("The course is " + c.Points.Count + " points now: the same course, each point yours to move.");
		}
	}
}
