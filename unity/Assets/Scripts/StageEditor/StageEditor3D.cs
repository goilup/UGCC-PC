// StageEditor3D.cs -- the stage editor's preview in 3D: the build's scene
// (the game's own models, the background, the fog, the screen effects) drawn
// by the play's StageRenderer at the cursor, through the chart's camera in
// the 1:1 view, into a texture the preview shows under its course and notes;
// and the scene's budget over the whole song (what is drawn at once).
using System;
using UnityEngine;
using Ugcc.Core;
using CoreCamera = Ugcc.Core.Camera;
using UCamera = UnityEngine.Camera;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		UCamera pvCam;
		RenderTexture pvRT;
		Stage pvStage;
		Chart pvStageChart;                   // the chart pvStage was loaded with (it keeps a pointer to it): kept while the stage is
		StageRenderer pvStageR;
		string pvStageKey;
		Rect pvLastRect;
		bool pvWanted;

		/// <summary>The scene's budget over the song (docs/chart-editor.md 5): the most drawn at once in the
		/// 9:16 frame, sampled every quarter second.</summary>
		public struct Budget
		{
			public int Models, Objects, Keys, MaxDrawn, MaxTris, MaxSegments;
			public double WorstBeat;
			public bool Valid;
		}
		Budget budget;

		void Setup3D(GameObject host)
		{
			pvCam = new GameObject("Stage editor preview").AddComponent<UCamera>();
			pvCam.transform.SetParent(host.transform);
			pvCam.clearFlags = CameraClearFlags.SolidColor;
			pvCam.backgroundColor = Color.black;
			pvCam.cullingMask = 0;                                   // the stage is command buffers
			pvCam.enabled = false;
		}

		/// <summary>The scene's sources as they were built: the stage, the course and the tempo.</summary>
		string SceneKey()
		{
			string stage = p.StageEdited && p.Stage != null ? p.Stage.ToJson() : p.StageText ?? "";
			string course = p.CourseEdited && p.Course != null ? p.Course.ToJson() : p.CourseText ?? "";
			return stage + "|" + course + "|" + p.Offset + "|" + string.Join(",", p.TempoBpm.ConvertAll(x => x.ToString()).ToArray()) + "|" + diff;
		}

		/// <summary>After a build: the scene loaded again when what it is made of changed.</summary>
		void Load3D()
		{
			Game g = game();
			string key = SceneKey();
			if (g == null || pvChart == null) { Free3D(); return; }
			if (key == pvStageKey && pvStageR != null) return;
			Free3D();
			pvStageKey = key;
			try {
				pvStage = Stage.Load(g, pvChart);
				pvStageChart = pvChart;
				if (pvStage != null) pvStageR = new StageRenderer(pvCam, pvStage, null);
			} catch (Exception e) {
				buildError = "the scene: " + e.Message;
			}
			MeasureBudget();
		}

		void Free3D()
		{
			if (pvStageR != null) { pvStageR.Dispose(); pvStageR = null; }
			if (pvStage != null) { pvStage.Dispose(); pvStage = null; }
			if (pvStageChart != null && pvStageChart != pvChart) pvStageChart.Dispose();
			pvStageChart = null;
			pvStageKey = null;
			budget = new Budget();
		}

		/// <summary>Once a frame (GameMain's LateUpdate): the scene at the cursor into the preview's texture.</summary>
		public void LateRender()
		{
			if (pvCam == null) return;
			bool want = pvWanted && pvStageR != null && pvChart != null && p != null;
			pvWanted = false;
			if (!want) { pvCam.enabled = false; return; }
			int w = Mathf.Max(8, (int)pvLastRect.width), h = Mathf.Max(8, (int)pvLastRect.height);
			if (pvRT == null || pvRT.width != w || pvRT.height != h) {
				if (pvRT != null) { pvCam.targetTexture = null; pvRT.Release(); UnityEngine.Object.Destroy(pvRT); }
				pvRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "stage editor preview", antiAliasing = 4 };
				pvCam.targetTexture = pvRT;
			}
			int ms = (int)p.MsAt(audio.Playing ? playBeat : cursorBeat);
			CoreCamera cc = ViewCamera(ms);
			Matrix4x4 view = ViewFraming.View(cc);
			Rect vp;
			float tw, th;
			ViewFraming.Frame(pvFrame, w, h, cc.FovyDeg, out vp, out tw, out th);
			pvCam.rect = new Rect(0, 0, 1, 1);
			pvCam.worldToCameraMatrix = view;
			pvCam.projectionMatrix = ViewFraming.Projection(cc, tw, th);
			StageEnv env = pvStage.Env(ms);
			ScreenFx.View fv = new ScreenFx.View { W = w, H = h, TMs = ms, BeatMs = env.BeatMs, BeatPhase = env.BeatPhase, FlipX = 1f, FlipY = 1f, RailDir = Vector2.zero };
			pvStageR.Draw(ms, env, fv, view);
			pvCam.enabled = true;
		}

		/// <summary>(Preview) the 3D scene under the course and notes; false when there is none to show.</summary>
		bool Draw3D(Rect r)
		{
			pvLastRect = r;
			pvWanted = true;
			if (pvRT == null || pvStageR == null) return false;
			if (UnityEngine.Event.current.type == EventType.Repaint) GUI.DrawTexture(r, pvRT, ScaleMode.StretchToFill, false);
			return true;
		}

		/// <summary>What the scene draws at once over the song, in the game's 9:16 frame: objects whose bounds are in
		/// front of the camera and inside the frame (the far plane at 1,000), with their triangles and line segments.</summary>
		void MeasureBudget()
		{
			budget = new Budget();
			if (pvStage == null || pvChart == null) return;
			int n = Math.Max(1, pvStage.Info.ObjectCount), models = pvStage.Info.ModelCount;
			int[] tris = new int[Math.Max(1, models)], segs = new int[Math.Max(1, models)];
			Vector3[] center = new Vector3[Math.Max(1, models)];
			float[] radius = new float[Math.Max(1, models)];
			for (int i = 0; i < models; i++) {
				ModelInfo mi;
				if (!pvStage.Model(i, out mi) || mi.Ok == 0) continue;
				tris[i] = mi.TriIndexCount / 3;
				segs[i] = mi.LineIndexCount / 2;
				Vector3 a = new Vector3(mi.MinX, mi.MinY, mi.MinZ), b = new Vector3(mi.MaxX, mi.MaxY, mi.MaxZ);
				center[i] = (a + b) * 0.5f;
				radius[i] = (b - a).magnitude * 0.5f;
			}
			StageItem[] items = new StageItem[n];
			int end = Math.Max(pvChart.Info.EndMs, pvChart.Info.RailEndMs);
			// the game's camera over the song (the song's distance multiplier on it, as the game has it)
			int[] times = new int[end / 250 + 1];
			for (int i = 0; i < times.Length; i++) times[i] = i * 250;
			CoreCamera[] cams = pvRail.Length > 0 ? Chart.Eval(pvKeys, pvRail, CamScale, times) : null;
			for (int ti = 0; ti < times.Length; ti++) {
				int t = times[ti];
				CoreCamera cc = cams != null ? cams[ti] : pvChart.CameraAt(t);
				Rect vp;
				float tw, th;
				ViewFraming.Frame(AspectMode.Arcade, 900, 1600, cc.FovyDeg, out vp, out tw, out th);
				Matrix4x4 vpm = ViewFraming.Projection(cc, tw, th) * ViewFraming.View(cc), view = ViewFraming.View(cc);
				int k = pvStage.Eval(t, items), drawn = 0, tr = 0, sg = 0;
				for (int i = 0; i < k; i++) {
					StageItem it = items[i];
					if (it.Model < 0 || it.Model >= models) continue;
					Matrix4x4 m = new Matrix4x4();
					m.m00 = it.M00; m.m01 = it.M01; m.m02 = it.M02; m.m03 = it.M03;
					m.m10 = it.M10; m.m11 = it.M11; m.m12 = it.M12; m.m13 = it.M13;
					m.m20 = it.M20; m.m21 = it.M21; m.m22 = it.M22; m.m23 = it.M23;
					m.m30 = 0; m.m31 = 0; m.m32 = 0; m.m33 = 1;
					Vector3 c = m.MultiplyPoint3x4(center[it.Model]);
					float sc = Mathf.Max(m.GetColumn(0).magnitude, Mathf.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude)), rr = radius[it.Model] * sc;
					float depth = -view.MultiplyPoint3x4(c).z;
					if (depth + rr < cc.NearZ || depth - rr > 1000f) continue;
					Vector4 q = vpm * new Vector4(c.x, c.y, c.z, 1f);
					if (q.w > 0.01f) {
						float slack = rr / Mathf.Max(0.01f, depth) / Mathf.Min(tw, th) + 0.05f;
						if (Mathf.Abs(q.x / q.w) > 1f + slack || Mathf.Abs(q.y / q.w) > 1f + slack) continue;
					}
					drawn++;
					if (it.Wire == 0) tr += tris[it.Model];
					sg += segs[it.Model];
				}
				if (drawn > budget.MaxDrawn) { budget.MaxDrawn = drawn; budget.WorstBeat = p.BeatAt(t); }
				budget.MaxTris = Math.Max(budget.MaxTris, tr);
				budget.MaxSegments = Math.Max(budget.MaxSegments, sg);
			}
			budget.Models = models;
			budget.Objects = pvStage.Info.ObjectCount;
			budget.Valid = true;
		}

		void Dispose3D()
		{
			Free3D();
			if (pvRT != null) { pvRT.Release(); UnityEngine.Object.Destroy(pvRT); }
			if (pvCam != null) UnityEngine.Object.Destroy(pvCam.gameObject);
		}
	}
}
