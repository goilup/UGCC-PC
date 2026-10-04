// StageEditorCamera.cs -- the COURSE & CAMERA tab's camera as keys, the games'
// own way of making a camera (an import's keys, or shots made into keys).  The
// CAMERA lane shows each key from its beat to the next, coloured by its kind and
// named for the preset it looks like, fading into the next key where it glides or
// swings there.  The inspector says what the selected key does in words, with
// simple controls in the rider's terms and every number on its second page.
// Dragging in the preview flies the selected key: drag to go round the rider,
// the wheel to come nearer or go further, right-drag to change where it looks
// (Esc while dragging puts it back).  To learn from a game's stage: , and . step
// key by key, L loops the selected key's shot, and an import's camera is shown
// beside the game's own and put back from it.  What the preview shows is the
// core's own camera (ugcc_camera_eval) of the keys as they are edited, with the
// song's distance multiplier: what the game will show.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		int selKey = -1;
		CamKey keyClip;                         // Ctrl+C: a key's view, for Ctrl+V
		double keyClipHeading;                  // the course's heading where it was copied (a paste turns it to the new place)
		int keyPage;                            // the inspector's controls: 0 simple, 1 presets, 2 every number

		// the preview's camera and course: the build's, and the edits made since it
		CameraKey[] pvKeys = new CameraKey[0];  // the built chart's keys (shots made into keys by the build)
		RailPoint[] liveRail;                   // the course as edited since the last build (null: the build's)
		CameraKey[] liveKeys;                   // the keys as edited (made again after each change)
		CameraModel liveKeysOf;
		int editStamp, liveKeysStamp = -1;
		RailGeom pvGeom;
		RailPoint[] pvGeomOf;

		// comparing with the game's own camera (an import's)
		bool compareOn;
		Chart official;                         // the game's own chart of this difficulty
		int officialDiff = -1;
		CameraModel officialCam;                // the game's own camera of this difficulty as an import makes it (null: none)
		string officialWhy = "";

		float CamScale { get { double s = p.Info.Num("camera_scale", 1.0); return s > 0 ? (float)s : 1f; } }
		RailPoint[] LiveRail { get { return liveRail ?? pvRail; } }

		/// <summary>The course the camera follows (as edited), for the camera's math.</summary>
		RailGeom Geom
		{
			get {
				RailPoint[] r = LiveRail;
				if (pvGeom == null || pvGeomOf != r) {
					int[] ms = new int[r.Length];
					double[][] pp = new double[r.Length][];
					for (int i = 0; i < r.Length; i++) { ms[i] = r[i].TimeMs; pp[i] = new double[] { r[i].X, r[i].Y, r[i].Z }; }
					pvGeom = new RailGeom(ms, pp);
					pvGeomOf = r;
				}
				return pvGeom;
			}
		}

		/// <summary>The millisecond the build puts a beat at (stagebuild.c ms_of; the song's start at the most).</summary>
		int KeyMs(double beat)
		{
			double m = Math.Floor(p.MsAt(beat) + 0.5);
			return m < 0 ? 0 : m > int.MaxValue ? int.MaxValue : (int)m;
		}

		/// <summary>A beat for a time that the build puts back at that time, as short as it can be written.</summary>
		double BeatFor(int ms)
		{
			double b = p.BeatAt(ms);
			for (int places = 2; places <= 9; places++) {
				double r = Math.Round(b, places);
				if (KeyMs(r) == ms) return r;
			}
			return b;
		}

		static CameraKey ToCore(CamKey k, int ms)
		{
			return new CameraKey {
				TimeMs = ms, Place = (byte)Math.Max(0, Math.Min(6, k.Place)), Blend = (byte)Math.Max(0, Math.Min(2, k.Blend)), Persp = (byte)(k.Ortho ? 0 : 1),
				Dist = (float)k.Dist, YawDeg = (float)k.Yaw, ElevDeg = (float)k.Elev, Off0 = (float)k.Offset[0], Off1 = (float)k.Offset[1], Off2 = (float)k.Offset[2],
				E0 = (float)k.Target[0], E1 = (float)k.Target[1], E2 = (float)k.Target[2], E3 = (float)k.Eye[0], E4 = (float)k.Eye[1], E5 = (float)k.Eye[2], E6 = (float)k.Roll
			};
		}

		/// <summary>A float as the double of its shortest decimal (what the files write): the same float to the core.</summary>
		static double F(float f)
		{
			if (f == 0 || float.IsNaN(f) || float.IsInfinity(f)) return f;            // (a -0 kept: the cast keeps its sign)
			double d;
			if (double.TryParse(f.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && (float)d == f) return d;
			return f;
		}

		static CamKey FromCore(CameraKey c, double beat)
		{
			return new CamKey {
				Beat = beat, Place = c.Place <= 6 ? c.Place : 0, Blend = c.Blend <= 2 ? c.Blend : 0, Ortho = c.Persp == 0,
				Dist = F(c.Dist), Yaw = F(c.YawDeg), Elev = F(c.ElevDeg), Roll = F(c.E6), Offset = new double[] { F(c.Off0), F(c.Off1), F(c.Off2) },
				Target = new double[] { F(c.E0), F(c.E1), F(c.E2) }, Eye = new double[] { F(c.E3), F(c.E4), F(c.E5) }, Edited = true
			};
		}

		/// <summary>The keys the preview shows: the camera's own while it is keys (each edit seen at once), else the
		/// build's (the shots made into keys).</summary>
		CameraKey[] ShownKeys()
		{
			if (!KeysCamera) return pvKeys;
			if (liveKeys == null || liveKeysOf != p.Camera || liveKeysStamp != editStamp) {
				List<CamKey> ks = p.Camera.Keys;
				List<CameraKey> v = new List<CameraKey>(ks.Count + 1);
				foreach (CamKey k in ks) v.Add(ToCore(k, KeyMs(k.Beat)));
				// as the build: the first key's view from the start, cut to the key itself (stagebuild.c build_camera)
				if (v.Count > 0 && v[0].TimeMs > 0) { CameraKey z = v[0]; z.TimeMs = 0; z.Blend = 0; v.Insert(0, z); }
				liveKeys = v.ToArray();
				liveKeysOf = p.Camera;
				liveKeysStamp = editStamp;
			}
			return liveKeys;
		}

		/// <summary>The game's camera at ms for the chart as it is edited (the song's distance multiplier on it), or the
		/// game's own chart's while comparing.</summary>
		CoreCamera GameCamera(int ms)
		{
			if (page == Page.Course && compareOn && (officialDiff == diff || LoadOfficial())) return official.CameraAt(ms);
			RailPoint[] rail = LiveRail;
			if (rail.Length == 0) return pvChart != null ? pvChart.CameraAt(ms) : new CoreCamera();
			return Chart.Eval(ShownKeys(), rail, CamScale, new[] { ms })[0];
		}

		/// <summary>The camera the preview looks through: the director's (COURSE &amp; CAMERA) or the game's.</summary>
		CoreCamera ViewCamera(int ms) { return page == Page.Course && director ? DirectorCamera(ms) : GameCamera(ms); }

		/// <summary>The view the camera has at a time as edited: its eye and what it looks at (no distance multiplier).</summary>
		void ViewAt(int ms, out double[] eye, out double[] target)
		{
			CoreCamera c = LiveRail.Length > 0 ? Chart.Eval(ShownKeys(), LiveRail, 1f, new[] { ms })[0] : new CoreCamera();
			eye = new double[] { c.EyeX, c.EyeY, c.EyeZ };
			target = new double[] { c.TargetX, c.TargetY, c.TargetZ };
		}

		List<CamKey> KeyList { get { return CameraData.Keys; } }

		/// <summary>The key in force at a beat (the last at or before it), or -1.</summary>
		int KeyAt(double beat)
		{
			List<CamKey> ks = KeyList;
			int at = -1;
			for (int i = 0; i < ks.Count; i++) { if (ks[i].Beat <= beat + 1e-9) at = i; else break; }
			return at;
		}

		/// <summary>Key i's eye and target where it starts (a hold: the view it keeps).</summary>
		void KeyPose(int i, out double[] eye, out double[] target)
		{
			CamKey k = KeyList[i];
			if (k.Place == CamKey.Hold) { ViewAt(KeyMs(k.Beat), out eye, out target); return; }
			CamMath.PoseAt(k, Geom, KeyMs(k.Beat), null, out eye, out target);
		}

		/// <summary>After an edit made live (flying a key): seen at once, built once it is done.</summary>
		void CameraTouched()
		{
			editStamp++;
			p.CameraEdited = true;
			dirty = true;
		}

		// ---- the lane ------------------------------------------------------------------------------------

		static Color KindColor(int place)
		{
			switch (place) {
			case CamKey.Follow: return new Color(0.3f, 0.6f, 1f);
			case CamKey.Fixed: return new Color(1f, 0.55f, 0.2f);
			case CamKey.Hold: return new Color(0.55f, 0.55f, 0.62f);
			case CamKey.Tripod: return new Color(0.75f, 0.45f, 1f);
			default: return new Color(0.3f, 0.82f, 0.45f);
			}
		}

		/// <summary>A key's name on the lane: its kind, and the preset it looks like.</summary>
		string KeyLabel(CamKey k)
		{
			string like = CamMath.Like(k, Geom, KeyMs(k.Beat));
			if (k.Place == CamKey.Follow) return like.Length > 0 ? like : "Follow";
			return CamKey.PlaceLabels[k.Place] + (like.Length > 0 ? ": " + like : "");
		}

		/// <summary>Whether key i is not the game's own (comparing).</summary>
		bool KeyChanged(CamKey k)
		{
			if (officialCam == null || officialCam.Keys == null) return false;
			CamKey o = officialCam.Keys.Find(x => Math.Abs(x.Beat - k.Beat) < 1e-6);
			return o == null || !o.SameView(k);
		}

		void KeyLane(Rect r, float hy, float lh)
		{
			List<CamKey> ks = KeyList;
			double endB = MusicEndBeat;
			for (int i = 0; i < ks.Count; i++) {
				CamKey k = ks[i];
				double end = i + 1 < ks.Count ? ks[i + 1].Beat : Math.Max(k.Beat + 4, endB);
				float a = BeatX(k.Beat), b = BeatX(end);
				if (b < r.x || a > r.xMax) continue;
				float ca = Mathf.Max(r.x, a), cb = Mathf.Min(r.xMax, b);
				Rect blk = new Rect(ca, hy - lh * 0.5f, Mathf.Max(1f, cb - ca), lh);
				Color col = KindColor(k.Place);
				float al = i == selKey ? 0.95f : 0.62f;
				if (k.Blend != CamKey.Cut && i + 1 < ks.Count) Ui.HGrad(blk, Theme.A(col, al), Theme.A(KindColor(ks[i + 1].Place), al * 0.8f));
				else Ui.Fill(blk, Theme.A(col, al));
				if (a >= r.x) Ui.Fill(new Rect(a, blk.y, 2 * u, lh), Theme.A(Color.white, 0.9f));
				if (k.Blend == CamKey.Params && blk.width > 8 * u) Ui.Line(new Vector2(blk.x, blk.yMax - 3 * u), new Vector2(blk.xMax, blk.y + 3 * u), Theme.A(Color.white, 0.35f), 1.5f * u);
				if (i == selKey) Ui.Frame(blk, Color.white, 2f * u);
				if (compareOn && KeyChanged(k) && a >= r.x) { Ui.Disc(new Vector2(a + 8 * u, blk.y + 1 * u), 6f * u, Color.white, 14); Ui.Disc(new Vector2(a + 8 * u, blk.y + 1 * u), 4.5f * u, Theme.Accent, 14); }
				if (blk.width > 34 * u) { string lab = KeyLabel(k); LaneText(new Rect(blk.x + 6 * u, blk.y, blk.width - 10 * u, lh), lab, lab.Split(',')[0], lab.Split(',')[0].Replace(" side", "")); }
			}
		}

		/// <summary>A block's name on a lane: the first of `names` that fits (at four fifths of its size at the least), else none.</summary>
		void LaneText(Rect r, params string[] names)
		{
			foreach (string s in names)
				if (Ui.TextWidth(s, 13 * u, true) * 0.8f <= r.width) { Ui.Fit(r, s, 13 * u, Color.white, TextAnchor.MiddleLeft, true); return; }
		}

		/// <summary>A click on the camera lane of keys: the key under it chosen (the cursor to where it starts), its
		/// start dragged, or (right-click) it deleted.</summary>
		void KeyLaneDown(Ev e, double b)
		{
			List<CamKey> ks = KeyList;
			int i = KeyAt(b);
			if (i < 0) i = ks.Count > 0 ? 0 : -1;
			if (i < 0) return;
			selSeg = selShot = selPoint = -1;
			if (e.button == 1) { DeleteKey(i); return; }
			// a key's start within 8 pixels: drag it (not the first: the camera starts with it)
			for (int k = 1; k < ks.Count; k++)
				if (Mathf.Abs(BeatX(ks[k].Beat) - e.mousePosition.x) < 8 * u) { i = k; laneDrag = LaneDrag.Key; laneDragIndex = k; Changing(); break; }
			selKey = i;
			cursorBeat = ks[i].Beat;
		}

		void KeyLaneDrag(double b)
		{
			List<CamKey> ks = KeyList;
			int i = laneDragIndex;
			if (i <= 0 || i >= ks.Count) return;
			double step = Ev.current.shift ? 1.0 / 96 : 0.25;
			b = Math.Round(b / step) * step;
			double lo = ks[i - 1].Beat + 1.0 / 96, hi = i + 1 < ks.Count ? ks[i + 1].Beat - 1.0 / 96 : 1e9;
			b = Math.Max(lo, Math.Min(hi, b));
			if (b == ks[i].Beat) return;
			ks[i].Beat = b;
			ks[i].Edited = true;
			cursorBeat = b;
			CameraChanged();
		}

		// ---- the inspector -------------------------------------------------------------------------------

		static readonly string[] KindHelp = {
			"Follow: rides along behind, beside or over the rider.",
			"Stop: halts where the rider is at this beat; the rider runs on out of view.",
			"Hold: keeps the view the camera has as this key starts.",
			"Tripod: stands still and turns to watch the rider go by.",
			"Free: looks from one point in the world at another.",
			"Free eye: watches the rider from a point in the world.",
			"Free target: rides along but looks at a point in the world."
		};

		void KeyPanel(float x, float y, float w, float rh, Rect r)
		{
			List<CamKey> ks = KeyList;
			CamKey k = ks[selKey];
			CamKey next = selKey + 1 < ks.Count ? ks[selKey + 1] : null;
			RailGeom g = Geom;
			int ms = KeyMs(k.Beat);
			double h = CamMath.Heading(g, ms);
			float bh = 32 * u, gap = 6 * u;
			Ui.Text(new Rect(x, y, w * 0.6f, 30 * u), "Camera key " + (selKey + 1) + " of " + ks.Count, 22 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			Ui.Fit(new Rect(x + w * 0.6f, y, w * 0.4f, 30 * u), "beat " + StageProject.Fmt(k.Beat) + ", bar " + (Math.Floor(k.Beat / 4) + 1), 15 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
			y += 36 * u;
			string say = CamMath.Sentence(k, next, g, ms, next != null ? KeyMs(next.Beat) : 0);
			string like = CamMath.Like(k, g, ms);
			if (like.Length > 0) say += " It looks like the " + like.Replace(", ", " preset, but ").Replace(" closer", " closer in").Replace(" further", " further out") + (like.Contains(",") ? "." : " preset.");
			if (selKey == 0 && k.Place == CamKey.Hold) say += " (The first key can't hold: the game follows the rider there.)";
			if (compareOn && officialCam != null) say += KeyChanged(k) ? " Changed from the game's camera." : " The same as the game's camera.";
			float ph = Ui.Para(new Rect(x, y, w, 88 * u), say, 16 * u, Theme.PanelText);
			y += Mathf.Min(ph, 88 * u) + 8 * u;

			// its kind (the view kept), and how it moves into the next key
			float kw = (w - 3 * 4 * u) / 4;
			for (int i = 0; i < CamKey.Places.Length; i++) {
				Rect br = new Rect(x + (i % 4) * (kw + 4 * u), y + (i / 4) * (bh + 4 * u), kw, bh);
				if (Button(br, CamKey.PlaceLabels[i], k.Place == i)) SetKind(selKey, i);
			}
			y += 2 * (bh + 4 * u) + gap;
			Label(new Rect(x, y, w * 0.34f, bh), "Into the next key", true);
			float mw = (w * 0.66f - 2 * 4 * u) / 3;
			for (int i = 0; i < 3; i++)
				if (Button(new Rect(x + w * 0.34f + i * (mw + 4 * u), y, mw, bh), CamKey.BlendLabels[i], k.Blend == i, next != null)) KeyEdit(q => q.Blend = i);
			y += bh + gap + 2 * u;

			// the controls: simple, the presets, or every number
			string[] pages = { "SIMPLE", "PRESETS", "EVERY NUMBER" };
			float tw = (w - 2 * 4 * u) / 3;
			for (int i = 0; i < 3; i++)
				if (Tab(new Rect(x + i * (tw + 4 * u), y, tw, bh), pages[i], keyPage == i)) { keyPage = i; GUIUtility.keyboardControl = 0; }
			y += bh + gap + 2 * u;
			float actionsY = r.yMax - 2 * (bh + gap) - 8 * u;
			if (keyPage == 2) KeyNumbers(k, x, y, w, actionsY);
			else if (keyPage == 1) KeyPresets(x, y, w, actionsY);
			else KeySimple(k, h, x, y, w, actionsY);

			// what to do with it
			float aw = (w - 2 * 4 * u) / 3;
			y = actionsY;
			if (Button(new Rect(x, y, aw, bh), "Key at the cursor", false, Math.Abs(cursorBeat - k.Beat) > 1e-6)) KeyHere(-1);
			if (Button(new Rect(x + aw + 4 * u, y, aw, bh), "Mirror")) { int ms2 = ms; KeyEdit(q => CamMath.Mirror(q, Geom, ms2)); Say("Key " + (selKey + 1) + " mirrored: the rider's left is its right now."); }
			if (Button(new Rect(x + 2 * (aw + 4 * u), y, aw, bh), "Delete", false, ks.Count > 1)) DeleteKey(selKey);
			y += bh + gap;
			if (Button(new Rect(x, y, aw, bh), "Copy")) CopyKey();
			if (Button(new Rect(x + aw + 4 * u, y, aw, bh), "Paste", false, keyClip != null)) PasteKey();
			if (compareOn && officialCam != null) {
				if (Button(new Rect(x + 2 * (aw + 4 * u), y, aw, bh), "The game's", false, KeyChanged(k))) PutBackKey(selKey);
			} else if (Button(new Rect(x + 2 * (aw + 4 * u), y, aw, bh), LoopingKey ? "Stop looping" : "Loop it", LoopingKey, audio.Clip != null)) ToggleLoop();
		}

		void KeySimple(CamKey k, double h, float x, float y, float w, float yMax)
		{
			float rh = 36 * u, lw = w * 0.46f, gap = 6 * u;
			double v;
			if (k.Place == CamKey.Hold) {
				Ui.Para(new Rect(x, y, w, yMax - y), KindHelp[CamKey.Hold] + " It has no numbers of its own: choose another kind to set a view here.", 16 * u, Theme.PanelLabel);
				return;
			}
			if (CamMath.UsesAngles(k.Place)) {
				double around, up;
				CamMath.AroundUp(k, h, out around, out up);
				Label(new Rect(x, y, lw, rh), "Distance", true);
				if (Number(new Rect(x + lw, y, w - lw, rh), "kd", k.Dist, 2, 0, 2000, "0.#", out v)) KeyEdit(q => q.Dist = v);
				y += rh + gap;
				Label(new Rect(x, y, lw, rh), "Round the rider (90: right)", true);
				if (Number(new Rect(x + lw, y, w - lw, rh), "ka", Math.Round(around, 1), 15, -360, 360, "0.#", out v)) KeyEdit(q => CamMath.SetAroundUp(q, h, CamMath.Wrap(v), up));
				y += rh + gap;
				Label(new Rect(x, y, lw, rh), "Height (degrees)", true);
				if (Number(new Rect(x + lw, y, w - lw, rh), "ku", Math.Round(up, 1), 5, -89, 89, "0.#", out v)) KeyEdit(q => CamMath.SetAroundUp(q, h, around, v));
				y += rh + gap;
			}
			if (CamMath.UsesEye(k.Place)) {
				double[] nv;
				if (Vec3Row(new Rect(x, y, w, rh), "Stands at", "ke", k.Eye, out nv)) KeyEdit(q => q.Eye = nv);
				y += rh + gap;
			}
			if (CamMath.UsesTarget(k.Place)) {
				double[] nv;
				if (Vec3Row(new Rect(x, y, w, rh), "Looks at", "kt", k.Target, out nv)) KeyEdit(q => q.Target = nv);
				y += rh + gap;
			} else {
				double ahead, right, up;
				CamMath.Aim(k, h, out ahead, out right, out up);
				float fw = (w - lw - 2 * 4 * u) / 2;
				Label(new Rect(x, y, lw, rh), "Looks ahead, above", true);
				if (NumField(new Rect(x + lw, y, fw, rh), "kah", Math.Round(ahead, 2), "0.##", out v)) KeyEdit(q => CamMath.SetAim(q, h, v, right, up));
				if (NumField(new Rect(x + lw + fw + 8 * u, y, fw, rh), "kau", Math.Round(up, 2), "0.##", out v)) KeyEdit(q => CamMath.SetAim(q, h, ahead, right, v));
				y += rh + gap;
			}
			if (y + rh <= yMax) {
				Label(new Rect(x, y, lw, rh), "Tilt (degrees)", true);
				if (Number(new Rect(x + lw, y, w - lw, rh), "kr", k.Roll, 5, -3600, 3600, "0.#", out v)) KeyEdit(q => q.Roll = v);
			}
		}

		/// <summary>The presets: the selected key set to one (a Follow key, keeping its beat and how it moves on).</summary>
		void KeyPresets(float x, float y, float w, float yMax)
		{
			float bh = Mathf.Min(36 * u, (yMax - y - 4 * 6 * u - 30 * u) / 5), gap = 6 * u, bw = (w - 4 * u) / 2;
			Ui.Fit(new Rect(x, y, w, 24 * u), "Make this key one of the presets, turned with the course:", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			y += 30 * u;
			for (int i = 0; i < CamKey.PresetNames.Length; i++)
				if (Button(new Rect(x + (i % 2) * (bw + 4 * u), y + (i / 2) * (bh + gap), bw, bh), CamKey.PresetLabels[i])) PresetHere(i, true);
		}

		void KeyNumbers(CamKey k, float x, float y, float w, float yMax)
		{
			float rh = 34 * u, lw = w * 0.3f, gap = 6 * u, fw = (w - lw - 2 * 4 * u) / 3;
			double v;
			List<CamKey> ks = KeyList;
			Label(new Rect(x, y, lw, rh), "Beat", true);
			double lo = selKey > 0 ? ks[selKey - 1].Beat + 1.0 / 96 : -1e6, hi = selKey + 1 < ks.Count ? ks[selKey + 1].Beat - 1.0 / 96 : 1e6;
			if (Number(new Rect(x + lw, y, w - lw, rh), "kb", k.Beat, 0.25, lo, hi, "0.####", out v)) { KeyEdit(q => q.Beat = v); cursorBeat = v; }
			y += rh + gap;
			Label(new Rect(x, y, lw, rh), "Dist, yaw, elev", true);
			if (NumField(new Rect(x + lw, y, fw, rh), "nd", k.Dist, "0.####", out v)) KeyEdit(q => q.Dist = v);
			if (NumField(new Rect(x + lw + fw + 4 * u, y, fw, rh), "ny", k.Yaw, "0.####", out v)) KeyEdit(q => q.Yaw = v);
			if (NumField(new Rect(x + lw + 2 * (fw + 4 * u), y, fw, rh), "ne", k.Elev, "0.####", out v)) KeyEdit(q => q.Elev = v);
			y += rh + gap;
			double[] nv;
			if (Vec3Row(new Rect(x, y, w, rh), "Offset", "no", k.Offset, out nv, lw)) KeyEdit(q => q.Offset = nv);
			y += rh + gap;
			if (Vec3Row(new Rect(x, y, w, rh), "Target", "nt", k.Target, out nv, lw)) KeyEdit(q => q.Target = nv);
			y += rh + gap;
			if (Vec3Row(new Rect(x, y, w, rh), "Eye", "nE", k.Eye, out nv, lw)) KeyEdit(q => q.Eye = nv);
			y += rh + gap;
			if (y + rh > yMax) return;
			Label(new Rect(x, y, lw, rh), "Roll", true);
			if (NumField(new Rect(x + lw, y, fw, rh), "nr", k.Roll, "0.####", out v)) KeyEdit(q => q.Roll = v);
			if (Button(new Rect(x + lw + fw + 4 * u, y, 2 * fw + 4 * u, rh), "Orthographic", k.Ortho)) KeyEdit(q => q.Ortho = !q.Ortho);
		}

		/// <summary>A label and three number fields; true and the new vector when one changes.</summary>
		bool Vec3Row(Rect r, string label, string id, double[] cur, out double[] nv, float lw = -1)
		{
			if (lw < 0) lw = r.width * 0.46f;
			float fw = (r.width - lw - 2 * 4 * u) / 3;
			nv = (double[])cur.Clone();
			Label(new Rect(r.x, r.y, lw, r.height), label, true);
			bool changed = false;
			for (int i = 0; i < 3; i++) {
				double v;
				if (NumField(new Rect(r.x + lw + i * (fw + 4 * u), r.y, fw, r.height), id + i, Math.Round(cur[i], 4), "0.####", out v)) { nv[i] = v; changed = true; }
			}
			return changed;
		}

		/// <summary>A number field without buttons; true and the new value when it changes.</summary>
		bool NumField(Rect r, string id, double value, string fmt, out double result)
		{
			result = value;
			bool focused = GUI.GetNameOfFocusedControl() == id;
			string shown;
			if (!focused || !numText.TryGetValue(id, out shown)) shown = double.IsNaN(value) ? "NaN" : value.ToString(fmt, CultureInfo.InvariantCulture);
			string typed = Field(r, shown, id);
			if (GUI.GetNameOfFocusedControl() != id) { numText.Remove(id); return false; }
			numText[id] = typed;
			double v;
			if (typed == shown || !double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsNaN(v) || double.IsInfinity(v) || v == value) return false;
			result = v;
			return true;
		}

		// ---- changing keys -------------------------------------------------------------------------------

		/// <summary>One change to the selected key, undoable.</summary>
		void KeyEdit(Action<CamKey> f)
		{
			if (selKey < 0 || selKey >= KeyList.Count) return;
			Changing();
			CamKey k = KeyList[selKey];
			f(k);
			k.Edited = true;
			CameraChanged();
		}

		/// <summary>Key i made another kind, showing what it showed (a hold: the view before it).</summary>
		void SetKind(int i, int place)
		{
			CamKey k = KeyList[i];
			if (k.Place == place) return;
			double[] eye, target;
			KeyPose(i, out eye, out target);
			Changing();
			k.Place = place;
			k.Edited = true;
			if (place != CamKey.Hold) CamMath.SetPose(k, Geom, KeyMs(k.Beat), eye, target);
			CameraChanged();
			Say(KindHelp[place] + (place == CamKey.Hold ? "" : " The view is kept."));
		}

		/// <summary>A key at the cursor showing what the camera shows there now (of the kind in force, or `place`).</summary>
		void KeyHere(int place)
		{
			double b = Math.Round(cursorBeat * 96) / 96;
			List<CamKey> ks = KeyList;
			if (ks.Exists(q => Math.Abs(q.Beat - b) < 1e-6)) { Say("There's a key on that beat already.", true); return; }
			int at = KeyAt(b), ms = KeyMs(b);
			double[] eye, target;
			ViewAt(ms, out eye, out target);
			CamKey n = at >= 0 ? ks[at].Clone() : new CamKey();
			n.Beat = b;
			n.Src = null;
			n.Edited = true;
			if (place >= 0) n.Place = place;
			if (n.Place != CamKey.Hold) CamMath.SetPose(n, Geom, ms, eye, target);
			Changing();
			ks.Insert(at + 1, n);
			selKey = at + 1;
			CameraChanged();
			Say("A key at beat " + StageProject.Fmt(b) + ", showing what the camera shows there. Change it, and the camera moves to it from the key before.");
		}

		/// <summary>A preset's key at the cursor (or the selected key set to it, keeping its beat and its move).</summary>
		void PresetHere(int preset, bool onSelected)
		{
			List<CamKey> ks = KeyList;
			if (onSelected && selKey >= 0 && selKey < ks.Count) {
				CamKey k = ks[selKey];
				CamKey q = CamMath.PresetKey(preset, Geom, k.Beat, KeyMs(k.Beat));
				KeyEdit(x => { x.Place = CamKey.Follow; x.Dist = q.Dist; x.Yaw = q.Yaw; x.Elev = q.Elev; x.Offset = q.Offset; x.Roll = 0; x.Ortho = false; });
				return;
			}
			double b = Math.Round(cursorBeat * 96) / 96;
			int at = KeyAt(b);
			if (at >= 0 && Math.Abs(ks[at].Beat - b) < 1e-6) { selKey = at; PresetHere(preset, true); return; }
			CamKey n = CamMath.PresetKey(preset, Geom, b, KeyMs(b));
			Changing();
			ks.Insert(at + 1, n);
			selKey = at + 1;
			CameraChanged();
			Say("A " + CamKey.PresetLabels[preset] + " key at beat " + StageProject.Fmt(b) + ".");
		}

		void DeleteKey(int i)
		{
			List<CamKey> ks = KeyList;
			if (i < 0 || i >= ks.Count) return;
			if (ks.Count <= 1) { Say("The camera needs at least one key.", true); return; }
			Changing();
			ks.RemoveAt(i);
			selKey = Math.Min(i, ks.Count - 1);
			if (selKey == i && i > 0) selKey = i - 1;
			CameraChanged();
		}

		void CopyKey()
		{
			if (selKey < 0) return;
			CamKey k = KeyList[selKey];
			keyClip = k.Clone();
			keyClipHeading = CamMath.Heading(Geom, KeyMs(k.Beat));
			Say("Key " + (selKey + 1) + " copied. Paste puts its view on another key (turned with the course).");
		}

		/// <summary>The copied view onto the selected key, turned by how the course's heading differs between them.</summary>
		void PasteKey()
		{
			if (keyClip == null || selKey < 0) return;
			CamKey c = keyClip;
			double turn = CamMath.Heading(Geom, KeyMs(KeyList[selKey].Beat)) - keyClipHeading;
			KeyEdit(k => {
				k.CopyView(c);
				if (CamMath.UsesAngles(k.Place) || k.Place == CamKey.FreeEye) { k.Yaw += turn; k.Offset = CamMath.RotY(k.Offset, turn); }
			});
		}

		/// <summary>A camera stop of keys: a Stop key at the cursor (the view kept), held until a beat before the end,
		/// then gliding back into the camera that ran there before.</summary>
		void KeyStop(double beats)
		{
			double b = Math.Round(cursorBeat * 4) / 4, e = b + beats, back = Math.Min(1, beats / 2);
			List<CamKey> ks = KeyList;
			int atE = KeyAt(e - 1e-6);
			CamKey resume = atE >= 0 ? ks[atE].Clone() : null;
			int msB = KeyMs(b);
			double[] eye, target;
			ViewAt(msB, out eye, out target);
			Changing();
			ks.RemoveAll(q => q.Beat > b - 1e-6 && q.Beat < e - 1e-6);
			CamKey stop = new CamKey { Beat = b, Place = CamKey.Fixed, Blend = CamKey.Cut, Edited = true };
			CamKey from = KeyList.FindLast(q => q.Beat < b);
			if (from != null) { stop.Dist = from.Dist; stop.Yaw = from.Yaw; stop.Elev = from.Elev; stop.Roll = from.Roll; }
			CamMath.SetPose(stop, Geom, msB, eye, target);
			CamKey hold = new CamKey { Beat = e - back, Place = CamKey.Hold, Blend = CamKey.Poses, Edited = true };
			ks.Add(stop);
			ks.Add(hold);
			if (resume != null && !ks.Exists(q => Math.Abs(q.Beat - e) < 1e-6)) {
				resume.Beat = e;
				resume.Src = null;
				resume.Edited = true;
				if (resume.Place == CamKey.Hold) resume.Place = CamKey.Follow;
				ks.Add(resume);
			}
			ks.Sort((p1, p2) => p1.Beat.CompareTo(p2.Beat));
			selKey = ks.IndexOf(stop);
			CameraChanged();
			Say(string.Format("The camera stops at beat {0} while the course runs on, then glides back from beat {1}.", StageProject.Fmt(b), StageProject.Fmt(e - back)));
		}

		readonly string[] builtCourse = new string[4], builtCamera = new string[4];

		/// <summary>Whether the preview's camera / course is the one this difficulty has now (built since its last change).</summary>
		bool CameraAsBuilt { get { if (pvChart == null || pvDiff != diff) return false; string b = builtCamera[diff]; return b == null || (p.Camera != null && p.Camera.ToJson() == b); } }
		bool CourseAsBuilt { get { if (pvChart == null || pvDiff != diff) return false; string b = builtCourse[diff]; return b == null || (p.Course != null && p.Course.ToJson() == b); } }

		/// <summary>The shots as keys: the build's own keys of them (the same camera), each one to change.</summary>
		void ShotsToKeys()
		{
			if (pvKeys.Length == 0 || !CameraAsBuilt) { Say("The camera is still being built. Try again in a moment.", true); return; }
			Changing();
			CameraModel m = new CameraModel { Raw = p.Camera != null ? p.Camera.Raw : null, Keys = new List<CamKey>() };
			foreach (CameraKey c in pvKeys) m.Keys.Add(FromCore(c, BeatFor(c.TimeMs)));
			p.Camera = m;
			selShot = -1;
			selKey = -1;
			CameraChanged();
			Say("The camera is " + m.Keys.Count + " keys now: the same views as the shots, each one yours to change.");
		}

		// ---- the game's own camera ------------------------------------------------------------------------

		/// <summary>The game's song this project was imported from, in the game open now (null: none).</summary>
		Song ImportedSong(out int style)
		{
			style = 0;
			JObj imp = p.Info.Obj("imported");
			Game g = game();
			if (imp == null) { officialWhy = "This project wasn't imported from a game."; return null; }
			if (g == null || !g.HasData) { officialWhy = "Choose the game it came from on the title screen to compare."; return null; }
			if ((imp.Str("game", "") == "wwp") != (g.Info.Kind == GameKind.WaiWaiParty)) { officialWhy = "It came from another game than the one open."; return null; }
			style = imp.Str("style", "standard") == "active" ? 1 : 0;
			int id = (int)imp.Num("song", -1);
			string sh = imp.Str("short", "");
			foreach (Song s in g.Songs) if (!s.IsCustom && s.Info.Id == id && s.Short == sh) return s;
			officialWhy = "The game open has no song " + sh + ".";
			return null;
		}

		bool CanCompare { get { int st; return p != null && p.Info.Obj("imported") != null && ImportedSong(out st) != null; } }

		/// <summary>The game's own chart of this difficulty (to look through its camera), and its camera as an import
		/// makes it (to put keys back from).</summary>
		bool LoadOfficial()
		{
			if (official != null && officialDiff == diff) return true;
			FreeOfficial();
			int style;
			Song s = ImportedSong(out style);
			if (s == null) { compareOn = false; return false; }
			int slot = style * 4 + diff;
			if (!s.Info.HasChart(slot)) { officialWhy = "The game has no " + DiffName(diff) + " chart of this song."; compareOn = false; return false; }
			try {
				official = game().LoadChart(s, slot);
				officialDiff = diff;
				BuildReport r = BuildReport.Import(game(), s.Index, style, Path.Combine(DataDir, "official"), "song", true);
				if (r.Ok) {
					string f = Path.Combine(r.Folder, StageProject.PartFile("camera", diff));
					if (!File.Exists(f)) f = Path.Combine(r.Folder, StageProject.PartFile("camera", 4));
					if (File.Exists(f)) officialCam = CameraModel.Parse(File.ReadAllText(f));
				}
				return true;
			} catch (Exception e) {
				officialWhy = "Couldn't read the game's chart: " + e.Message;
				FreeOfficial();
				compareOn = false;
				return false;
			}
		}

		void FreeOfficial()
		{
			if (official != null) official.Dispose();
			official = null;
			officialDiff = -1;
			officialCam = null;
		}

		void ToggleCompare()
		{
			if (compareOn) { compareOn = false; Say("Showing your camera."); return; }
			compareOn = true;
			if (!LoadOfficial()) { Say(officialWhy, true); return; }
			Say("Showing the game's own camera. Keys you've changed have a dot on the lane; The game's on a key puts it back.");
		}

		void PutBackKey(int i)
		{
			CamKey k = KeyList[i];
			CamKey o = officialCam != null && officialCam.Keys != null ? officialCam.Keys.Find(x => Math.Abs(x.Beat - k.Beat) < 1e-6) : null;
			if (o == null) { Say("The game's camera has no key at beat " + StageProject.Fmt(k.Beat) + ".", true); return; }
			Changing();
			KeyList[i] = o.Clone();
			CameraChanged();
			Say("Key " + (i + 1) + " is the game's again.");
		}

		void PutBackCamera()
		{
			if (officialCam == null) return;
			Changing();
			p.Camera = officialCam.Clone();
			selKey = -1;
			CameraChanged();
			Say("The camera is the game's own again.");
		}

		// ---- flying a key in the preview ---------------------------------------------------------------------

		enum Fly { None, Orbit, Aim }
		Fly fly;
		Vector2 flyFrom;
		CamKey flyWas;
		int flyKey;
		double wheelAt = -10;
		int wheelKey = -1;

		/// <summary>The mouse in the preview: flying the selected key (or the director's own camera).</summary>
		void PreviewMouse(Rect r)
		{
			Ev e = Ev.current;
			if (director) { DirectorMouse(r, e); return; }
			bool inside = r.Contains(e.mousePosition);
			if (fly != Fly.None) {
				if (e.type == EventType.MouseDrag) {
					Vector2 d = e.mousePosition - flyFrom;
					flyFrom = e.mousePosition;
					FlyBy(flyKey, fly, d, r);
					e.Use();
				} else if (e.type == EventType.MouseUp) {
					fly = Fly.None;
					CameraChanged();
					e.Use();
				}
				return;
			}
			if (!inside || !KeysCamera || selKey < 0 || selKey >= KeyList.Count) return;
			CamKey k = KeyList[selKey];
			if (e.type == EventType.MouseDown && (e.button == 0 || e.button == 1)) {
				if (k.Place == CamKey.Hold) { Say("A hold keeps the view before it. Make it another kind to set a view here.", true); e.Use(); return; }
				if (audio.Playing) StopPlayback(true);
				cursorBeat = k.Beat;                         // the view is set where the key starts
				Changing();
				flyWas = k.Clone();
				flyKey = selKey;
				fly = e.button == 0 ? Fly.Orbit : Fly.Aim;
				flyFrom = e.mousePosition;
				e.Use();
			} else if (e.type == EventType.ScrollWheel && k.Place != CamKey.Hold) {
				double now = Time.realtimeSinceStartupAsDouble;
				if (wheelKey != selKey || now - wheelAt > 0.8) Changing();     // a turn of the wheel is one undo
				wheelAt = now;
				wheelKey = selKey;
				cursorBeat = k.Beat;
				double[] eye, target;
				KeyPose(selKey, out eye, out target);
				double f = e.delta.y > 0 ? 1.08 : 1 / 1.08;
				eye = CamMath.Add(target, CamMath.Scale(CamMath.Sub(eye, target), f));
				CamMath.SetPose(k, Geom, KeyMs(k.Beat), eye, target);
				CameraChanged();
				e.Use();
			}
		}

		/// <summary>Key i flown by a mouse move: round what it looks at, or (Aim) both moved across the view.</summary>
		void FlyBy(int i, Fly how, Vector2 d, Rect r)
		{
			if (i < 0 || i >= KeyList.Count) return;
			CamKey k = KeyList[i];
			double[] eye, target;
			KeyPose(i, out eye, out target);
			if (how == Fly.Orbit) eye = CamMath.Orbit(eye, target, d.x * 0.35, d.y * 0.35);
			else {
				double[] f = CamMath.Sub(target, eye);
				double dist = CamMath.Length(f);
				if (dist < 1e-6) return;
				Vector3 fv = new Vector3((float)f[0], (float)f[1], (float)f[2]).normalized;
				Vector3 right = Vector3.Cross(fv, Vector3.up).normalized, up = Vector3.Cross(right, fv);
				if (right.sqrMagnitude < 1e-6) { right = Vector3.right; up = Vector3.forward; }
				float s = (float)(dist * 1.3 / Mathf.Max(100f, r.height));
				Vector3 m = (-right * d.x + up * d.y) * s;                    // the world dragged with the mouse
				double[] mv = { m.x, m.y, m.z };
				eye = CamMath.Add(eye, mv);
				target = CamMath.Add(target, mv);
			}
			CamMath.SetPose(k, Geom, KeyMs(k.Beat), eye, target);
			CameraTouched();
		}

		void CancelFly()
		{
			if (fly == Fly.None) return;
			fly = Fly.None;
			if (flyKey >= 0 && flyKey < KeyList.Count && flyWas != null) KeyList[flyKey] = flyWas;
			if (undo.Count > 0) undo.RemoveAt(undo.Count - 1);
			CameraTouched();
			Say("Put back as it was.");
		}

		// ---- stepping and looping ------------------------------------------------------------------------------

		void StepKey(int by)
		{
			List<CamKey> ks = KeyList;
			if (ks.Count == 0) return;
			int i = selKey >= 0 ? selKey + by : KeyAt(cursorBeat) + (by > 0 ? 1 : 0);
			i = Math.Max(0, Math.Min(ks.Count - 1, i));
			selKey = i;
			selSeg = selShot = selPoint = -1;
			cursorBeat = ks[i].Beat;
			ShowCursor();
		}

		/// <summary>The selected key's shot, from a beat before it to the next key (the transport's loop).</summary>
		void KeySpan(out double from, out double to)
		{
			List<CamKey> ks = KeyList;
			from = Math.Max(SongStartBeat, ks[selKey].Beat - 1);
			to = selKey + 1 < ks.Count ? ks[selKey + 1].Beat : MusicEndBeat;
		}

		/// <summary>Whether the loop is on round the selected key's shot.</summary>
		bool LoopingKey
		{
			get {
				if (!loopOn || !HasLoop || selKey < 0 || selKey >= KeyList.Count) return false;
				double a, b;
				KeySpan(out a, out b);
				return Math.Abs(loopFrom - a) < 1e-6 && Math.Abs(loopTo - b) < 1e-6;
			}
		}

		/// <summary>L on a camera key: the loop round its shot, on (or off again).</summary>
		void ToggleLoop()
		{
			if (selKey < 0) selKey = Math.Max(0, KeyAt(cursorBeat));
			if (LoopingKey) { loopOn = false; Say("Not looping."); return; }
			double a, b;
			KeySpan(out a, out b);
			LoopSpan(a, b);
			Say("Looping key " + (selKey + 1) + "'s shot (L again stops).");
		}

		/// <summary>Each frame on COURSE &amp; CAMERA: while playing, the inspector shows the key in view (not while a
		/// loop goes round).</summary>
		void CourseUpdate()
		{
			if (!KeysCamera || !audio.Playing || fly != Fly.None || loopOn) return;
			if (selKey >= 0) { int i = KeyAt(playBeat); if (i >= 0) selKey = i; }
		}

		/// <summary>The keys of COURSE &amp; CAMERA for the camera's keys; true when one was used.</summary>
		bool CameraKeyKeys(Ev e)
		{
			bool ctrl = e.control || e.command;
			switch (e.keyCode) {
			case KeyCode.Escape:
				if (fly != Fly.None) { CancelFly(); e.Use(); return true; }
				return false;
			case KeyCode.Comma: if (!KeysCamera) return false; StepKey(-1); e.Use(); return true;
			case KeyCode.Period: if (!KeysCamera) return false; StepKey(1); e.Use(); return true;
			case KeyCode.L: if (!KeysCamera || ctrl) return false; ToggleLoop(); e.Use(); return true;
			case KeyCode.C: if (!ctrl || !KeysCamera || selKey < 0) return false; CopyKey(); e.Use(); return true;
			case KeyCode.V: if (!ctrl || !KeysCamera || selKey < 0) return false; PasteKey(); e.Use(); return true;
			case KeyCode.K: if (!KeysCamera || ctrl) return false; KeyHere(-1); e.Use(); return true;
			case KeyCode.Delete:
				if (!KeysCamera || selKey < 0) return false;
				DeleteKey(selKey);
				e.Use();
				return true;
			}
			return false;
		}
	}
}
