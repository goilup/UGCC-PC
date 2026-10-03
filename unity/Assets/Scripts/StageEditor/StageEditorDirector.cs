// StageEditorDirector.cs -- the COURSE & CAMERA tab's director view: the
// preview seen from a camera of the editor's own, round the rider at the cursor
// (drag: round, right-drag: across, wheel: nearer or further), with the game
// camera's path over the next bars drawn as a line, each camera key's view as a
// small frame where it starts (the selected key's lit, the camera at the cursor
// white), and the course's points as handles to drag (Shift: up and down).  The
// director's view becomes a key with the buttons over it: a Stop or a Tripod
// standing where the director's camera is, a Follow keeping this angle on the
// rider, or the selected key set to it.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		bool director;
		bool pvTall;                            // COURSE & CAMERA's preview in the game's 9:16 frame (else 1:1)
		AspectMode pvFrame = AspectMode.Square; // the preview's framing as last drawn (the 3D scene's too)
		float pvTanW = 1, pvTanH = 1;
		double dirYaw = 215, dirPitch = 32, dirDist = 90;
		Vector3 dirPan;
		enum DirDrag { None, Orbit, Pan, Point }
		DirDrag dirDrag;
		Vector2 dirFrom;
		bool dirPointUp;

		/// <summary>The director's camera at ms: round the rider there (and the pan), with the game camera's lens.</summary>
		CoreCamera DirectorCamera(int ms)
		{
			CoreCamera c = GameCamera(ms);
			Vector3 piv = RailAt(ms) + dirPan;
			double y = dirYaw * CamMath.D2R, e = dirPitch * CamMath.D2R;
			Vector3 eye = piv + (float)dirDist * new Vector3((float)(Math.Cos(e) * Math.Sin(y)), (float)Math.Sin(e), (float)(Math.Cos(e) * Math.Cos(y)));
			c.EyeX = eye.x; c.EyeY = eye.y; c.EyeZ = eye.z;
			c.TargetX = piv.x; c.TargetY = piv.y; c.TargetZ = piv.z;
			c.UpX = 0; c.UpY = 1; c.UpZ = 0;
			c.Persp = 1;
			if (c.FovyDeg <= 0) { c.FovyDeg = ViewFraming.ArcadeFovyDeg; c.FrameAspect = ViewFraming.ArcadeAspect; }
			c.NearZ = Mathf.Max(0.5f, (float)dirDist * 0.01f);
			c.FarZ = Mathf.Max(c.FarZ, 6000f + (float)dirDist * 4f);
			return c;
		}

		/// <summary>The tabs over the preview: the game's camera or the director's, the frame, the game's own camera.</summary>
		void ViewTabs(Rect r)
		{
			float gap = 4 * u, x = r.x;
			bool cmp = CanCompareCached;
			float w0 = r.width * (cmp ? 0.3f : 0.4f), w1 = r.width * (cmp ? 0.26f : 0.36f), w2 = r.width * (cmp ? 0.16f : 0.24f) - 2 * gap;
			if (Tab(new Rect(x, r.y, w0, r.height), "GAME CAMERA", !director)) { director = false; dirDrag = DirDrag.None; }
			x += w0 + gap;
			if (Tab(new Rect(x, r.y, w1, r.height), "DIRECTOR", director)) {
				if (!director) Say("The director's view: drag to look round, right-drag to move across, the wheel to come nearer. Camera from here makes a key of it.");
				director = true;
				fly = Fly.None;
			}
			x += w1 + gap;
			if (Button(new Rect(x, r.y, w2, r.height), pvTall ? "9:16" : "1:1", false)) { pvTall = !pvTall; Say(pvTall ? "The preview shows the game's 9:16 frame." : "The preview shows the middle of the frame (1:1)."); }
			x += w2 + gap;
			if (cmp && Button(new Rect(x, r.y, r.xMax - x, r.height), "The game's", compareOn)) ToggleCompare();
		}

		object compareKeyOf;
		bool compareCan;

		bool CanCompareCached
		{
			get {
				Game g = game();
				object key = (object)p ?? (object)"";
				if (!ReferenceEquals(compareKeyOf, key) || compareGame != g) { compareKeyOf = key; compareGame = g; compareCan = CanCompare; }
				return compareCan;
			}
		}
		Game compareGame;

		/// <summary>The director's buttons over the preview: its view made a key at the cursor (or the selected key).</summary>
		void DirectorBar(Rect r)
		{
			float h = 34 * u, gap = 4 * u, y = r.y + 36 * u;
			Rect row = new Rect(r.x + gap, y, r.width - 2 * gap, h);
			if (!KeysCamera) {
				if (Button(row, "Make the shots into keys to place keys from here")) ShotsToKeys();
				return;
			}
			string[] names = { "Stop here", "Tripod here", "Follow from here", "Set the key" };
			int[] places = { CamKey.Fixed, CamKey.Tripod, CamKey.Follow, -1 };
			float bw = (row.width - 3 * gap) / 4;
			for (int i = 0; i < 4; i++)
				if (Button(new Rect(row.x + i * (bw + gap), row.y, bw, h), names[i], false, places[i] >= 0 || (selKey >= 0 && selKey < KeyList.Count && KeyList[selKey].Place != CamKey.Hold))) CameraFromHere(places[i]);
		}

		/// <summary>A key of `place` at the cursor seeing what the director sees (-1: the selected key set to it, the
		/// cursor moved to where it starts).</summary>
		void CameraFromHere(int place)
		{
			List<CamKey> ks = KeyList;
			if (place < 0) {
				if (selKey < 0) return;
				CamKey k = ks[selKey];
				cursorBeat = k.Beat;
				double[] e1, t1;
				DirectorView(KeyMs(k.Beat), out e1, out t1);
				KeyEdit(q => CamMath.SetPose(q, Geom, KeyMs(q.Beat), e1, t1));
				Say("Key " + (selKey + 1) + " sees what the director sees at its beat.");
				return;
			}
			double b = Math.Round(cursorBeat * 96) / 96;
			int ms = KeyMs(b), at = KeyAt(b);
			double[] eye, target;
			DirectorView(ms, out eye, out target);
			Changing();
			CamKey n;
			if (at >= 0 && Math.Abs(ks[at].Beat - b) < 1e-6) n = ks[at];
			else {
				n = new CamKey { Beat = b, Blend = CamKey.Cut };
				ks.Insert(at + 1, n);
				at++;
			}
			n.Place = place;
			n.Edited = true;
			CamMath.SetPose(n, Geom, ms, eye, target);
			selKey = at;
			CameraChanged();
			Say("A " + CamKey.PlaceLabels[place] + " key at beat " + StageProject.Fmt(b) + ", seeing what the director sees. GAME CAMERA shows it as the game will.");
		}

		/// <summary>The director's eye and target at ms as a key's (the song's distance multiplier taken off, so the game
		/// shows what the director shows).</summary>
		void DirectorView(int ms, out double[] eye, out double[] target)
		{
			CoreCamera d = DirectorCamera(ms);
			target = new double[] { d.TargetX, d.TargetY, d.TargetZ };
			double[] e = { d.EyeX, d.EyeY, d.EyeZ };
			eye = CamMath.Add(target, CamMath.Scale(CamMath.Sub(e, target), 1.0 / CamScale));
		}

		// ---- what the director sees ----------------------------------------------------------------------------

		/// <summary>Under the notes: the whole course, thin.</summary>
		void DirectorUnder(Rect r)
		{
			RailPoint[] rail = LiveRail;
			int step = Math.Max(1, rail.Length / 3000);
			Vector2 a = Vector2.zero;
			bool ha = false;
			for (int i = 0; i < rail.Length; i += step) {
				Vector2 s;
				bool ok = Project(new Vector3(rail[i].X, rail[i].Y, rail[i].Z), out s);
				if (ok && ha) ClippedLine(a, s, Theme.A(Theme.RailAhead, 0.35f), 1.5f * u);
				a = s;
				ha = ok;
			}
		}

		/// <summary>Over the notes: the game camera's path and its keys' frames, the course's points.</summary>
		void DirectorOver(Rect r, double ms)
		{
			if (LiveRail.Length == 0) return;
			double beat = p.BeatAt(ms), beatMs = 60000.0 / p.BpmAt(beat);
			double t0 = ms - 4 * beatMs, t1 = ms + 16 * beatMs, step = beatMs / 4;
			int n = (int)((t1 - t0) / step) + 1;
			int[] times = new int[n];
			for (int i = 0; i < n; i++) times[i] = (int)Math.Max(0, t0 + i * step);
			CoreCamera[] cams = Chart.Eval(ShownKeys(), LiveRail, CamScale, times);
			List<CamKey> ks = KeysCamera ? KeyList : null;
			Vector2 prev = Vector2.zero;
			bool hp = false;
			for (int i = 0; i < n; i++) {
				Vector3 eye = new Vector3(cams[i].EyeX, cams[i].EyeY, cams[i].EyeZ);
				Vector2 s;
				bool ok = Project(eye, out s);
				Color col = Color.white;
				if (ks != null) { int k = KeyAt(p.BeatAt(times[i])); if (k >= 0) col = KindColor(ks[k].Place); }
				if (ok && hp) ClippedLine(prev, s, Theme.A(col, times[i] < ms ? 0.45f : 0.9f), 2.5f * u);
				if (ok && i % 4 == 0) {
					Vector2 q;
					if (Project(new Vector3(cams[i].TargetX, cams[i].TargetY, cams[i].TargetZ), out q)) ClippedLine(s, q, Theme.A(col, 0.12f), 1f * u);
				}
				prev = s;
				hp = ok;
			}
			// each key's view where it starts, and the camera at the cursor
			if (ks != null) {
				for (int i = 0; i < ks.Count; i++) {
					int km = KeyMs(ks[i].Beat);
					if (km < t0 - 8 * beatMs || km > t1) continue;
					CoreCamera c = Chart.Eval(ShownKeys(), LiveRail, CamScale, new[] { km })[0];
					Frustum(c, i == selKey ? Theme.Accent : Theme.A(KindColor(ks[i].Place), 0.85f), i == selKey ? 2.5f * u : 1.5f * u, 6f);
				}
			}
			Frustum(GameCamera((int)ms), Color.white, 2.5f * u, 8f);
			if (PointsCourse) DirectorPoints(r);
		}

		/// <summary>A camera's view as a small pyramid from its eye (the 9:16 frame `depth` units ahead).</summary>
		void Frustum(CoreCamera c, Color col, float t, float depth)
		{
			Vector3 eye = new Vector3(c.EyeX, c.EyeY, c.EyeZ), tg = new Vector3(c.TargetX, c.TargetY, c.TargetZ);
			Vector3 f = (tg - eye).normalized;
			if (f.sqrMagnitude < 1e-6) return;
			Vector3 right = Vector3.Cross(f, new Vector3(c.UpX, c.UpY, c.UpZ)).normalized, up = Vector3.Cross(right, f);
			float th = Mathf.Tan((c.FovyDeg > 0 ? c.FovyDeg : 75f) * 0.5f * Mathf.Deg2Rad), tw = th * ViewFraming.ArcadeAspect;
			Vector3 mid = eye + f * depth;
			Vector3[] k = { mid + (right * tw + up * th) * depth, mid + (-right * tw + up * th) * depth, mid + (-right * tw - up * th) * depth, mid + (right * tw - up * th) * depth };
			Vector2 se;
			bool okE = Project(eye, out se);
			Vector2[] s = new Vector2[4];
			bool[] ok = new bool[4];
			for (int i = 0; i < 4; i++) ok[i] = Project(k[i], out s[i]);
			for (int i = 0; i < 4; i++) {
				if (okE && ok[i]) ClippedLine(se, s[i], col, t);
				if (ok[i] && ok[(i + 1) % 4]) ClippedLine(s[i], s[(i + 1) % 4], col, t);
			}
			// its top edge marked (which way is up)
			if (ok[0] && ok[1]) ClippedLine(s[0], s[1], col, t * 2f);
		}

		void DirectorPoints(Rect r)
		{
			List<CoursePoint> pts = CourseData.Points;
			List<int> fast = FastPoints();
			int step = Math.Max(1, pts.Count / 1500);
			for (int i = 0; i < pts.Count; i++) {
				if (i % step != 0 && i != selPoint) continue;
				Vector2 s;
				if (!Project(new Vector3((float)pts[i].X, (float)pts[i].Y, (float)pts[i].Z), out s) || !r.Contains(s)) continue;
				float hs = i == selPoint ? 6 * u : 3 * u;
				Ui.Fill(new Rect(s.x - hs, s.y - hs, 2 * hs, 2 * hs), i == selPoint ? Theme.Accent : fast.Contains(i) ? Theme.Error : Theme.A(Color.white, 0.7f));
			}
		}

		// ---- the director's mouse ------------------------------------------------------------------------------

		void DirectorMouse(Rect r, Ev e)
		{
			bool inside = r.Contains(e.mousePosition);
			if (dirDrag != DirDrag.None) {
				if (e.type == EventType.MouseDrag) {
					Vector2 d = e.mousePosition - dirFrom;
					dirFrom = e.mousePosition;
					if (dirDrag == DirDrag.Orbit) {
						dirYaw -= d.x * 0.4;
						dirPitch = Math.Max(-85, Math.Min(85, dirPitch + d.y * 0.4));
					} else if (dirDrag == DirDrag.Pan) {
						CoreCamera c = DirectorCamera((int)p.MsAt(cursorBeat));
						Vector3 f = new Vector3(c.TargetX - c.EyeX, c.TargetY - c.EyeY, c.TargetZ - c.EyeZ).normalized;
						Vector3 right = Vector3.Cross(f, Vector3.up).normalized, up = Vector3.Cross(right, f);
						float s = (float)(dirDist * 2 * pvTanH / Mathf.Max(100f, pvRect.height));
						dirPan += (-right * d.x + up * d.y) * s;
					} else DragPointInView(e.mousePosition);
					e.Use();
				} else if (e.type == EventType.MouseUp) {
					if (dirDrag == DirDrag.Point) CourseChanged();
					dirDrag = DirDrag.None;
					e.Use();
				}
				return;
			}
			if (!inside) return;
			if (e.type == EventType.MouseDown && (e.button == 0 || e.button == 1)) {
				dirFrom = e.mousePosition;
				if (e.button == 0 && PointsCourse) {
					List<CoursePoint> pts = CourseData.Points;
					int best = PointNear(e.mousePosition, i => { Vector2 s; return Project(new Vector3((float)pts[i].X, (float)pts[i].Y, (float)pts[i].Z), out s) ? s : new Vector2(-1e6f, -1e6f); });
					if (best >= 0) {
						PickPoint(best);
						Changing();
						dirDrag = DirDrag.Point;
						dirPointUp = e.shift;
						e.Use();
						return;
					}
				}
				dirDrag = e.button == 0 ? DirDrag.Orbit : DirDrag.Pan;
				e.Use();
			} else if (e.type == EventType.ScrollWheel) {
				dirDist = Math.Max(5, Math.Min(4000, dirDist * (e.delta.y > 0 ? 1.12 : 1 / 1.12)));
				e.Use();
			}
		}

		/// <summary>The chosen course point moved under the mouse: across the ground at its height (Shift when the drag
		/// started: up and down).</summary>
		void DragPointInView(Vector2 m)
		{
			List<CoursePoint> pts = CourseData.Points;
			if (selPoint < 0 || selPoint >= pts.Count) return;
			CoursePoint q = pts[selPoint];
			CoreCamera c = DirectorCamera((int)p.MsAt(cursorBeat));
			Vector3 eye = new Vector3(c.EyeX, c.EyeY, c.EyeZ), f = new Vector3(c.TargetX, c.TargetY, c.TargetZ) - eye;
			f.Normalize();
			Vector3 right = Vector3.Cross(f, Vector3.up).normalized, up = Vector3.Cross(right, f);
			float nx = (m.x - pvRect.x) / pvRect.width * 2f - 1f, ny = 1f - (m.y - pvRect.y) / pvRect.height * 2f;
			Vector3 ray = (f + right * nx * pvTanW + up * ny * pvTanH).normalized;
			Vector3 at = new Vector3((float)q.X, (float)q.Y, (float)q.Z);
			if (!dirPointUp) {
				if (Mathf.Abs(ray.y) < 1e-4f) return;
				float t = (at.y - eye.y) / ray.y;
				if (t <= 0) return;
				Vector3 hit = eye + ray * t;
				q.X = Math.Round(hit.x, 2);
				q.Z = Math.Round(hit.z, 2);
			} else {
				// the plane through the point facing the camera across the ground
				Vector3 nrm = new Vector3(f.x, 0, f.z);
				if (nrm.sqrMagnitude < 1e-6f) return;
				nrm.Normalize();
				float den = Vector3.Dot(ray, nrm);
				if (Mathf.Abs(den) < 1e-4f) return;
				float t = Vector3.Dot(at - eye, nrm) / den;
				if (t <= 0) return;
				q.Y = Math.Round((eye + ray * t).y, 2);
			}
			q.Edited = true;
			CourseTouched();
		}
	}
}
