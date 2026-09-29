// ViewFraming.cs -- the three screen modes (docs/PLAN.md 3) and the game
// camera's matrices.
//
// The engine's camera is the arcade's: a 75-degree vertical field over a 9:16
// portrait frame.  The modes keep that frame's WIDTH (the play field's
// horizontal extent) as the common measure:
//   Arcade (9:16)  the whole portrait frame, pillar-boxed
//   Square (1:1)   the frame's middle band: a square as wide as the frame
//   Free           the window's own shape: from the 1:1 view, wider windows
//                  see more to the sides (21:9, 32:9 ...) and taller ones
//                  more above and below (up to the full frame at 9:16)
// The matrices are the core's (render_project.c: a GL look-at and GL
// perspective / orthographic, blended by persp^3), built with the mode's own
// half-extents.  Unity takes GL-convention matrices on every platform.
using UnityEngine;
using CoreCamera = Ugcc.Core.Camera;

namespace Ugcc
{
	public static class ViewFraming
	{
		public const float ArcadeFovyDeg = 75f;
		public const float ArcadeAspect = 9f / 16f;

		/// <summary>The viewport (pixels, origin bottom-left) and the half-extent
		/// tangents (at unit depth) of `mode` in a w x h target, for a camera of
		/// vertical field `fovyDeg` over the 9:16 frame.</summary>
		public static void Frame(AspectMode mode, float w, float h, float fovyDeg, out Rect viewport, out float tanW, out float tanH)
		{
			float tanFrameH = Mathf.Tan(fovyDeg * 0.5f * Mathf.Deg2Rad);
			float tanFrameW = tanFrameH * ArcadeAspect;
			float a = w / h;
			float vw = w, vh = h;
			switch (mode) {
			case AspectMode.Arcade:
				if (a > ArcadeAspect) vw = h * ArcadeAspect; else vh = w / ArcadeAspect;
				tanW = tanFrameW;
				tanH = tanFrameH;
				break;
			case AspectMode.Square:
				vw = vh = Mathf.Min(w, h);
				tanW = tanH = tanFrameW;
				break;
			default:
				if (a >= 1f) { tanH = tanFrameW; tanW = tanFrameW * a; }
				else { tanW = tanFrameW; tanH = tanFrameW / a; }
				break;
			}
			vw = Mathf.Round(vw);
			vh = Mathf.Round(vh);
			viewport = new Rect(Mathf.Floor((w - vw) * 0.5f), Mathf.Floor((h - vh) * 0.5f), vw, vh);
		}

		/// <summary>The core's look-at (right-handed, camera looking down -Z).</summary>
		public static Matrix4x4 View(CoreCamera c)
		{
			Vector3 eye = new Vector3(c.EyeX, c.EyeY, c.EyeZ);
			Vector3 f = (new Vector3(c.TargetX, c.TargetY, c.TargetZ) - eye).normalized;
			Vector3 r = Vector3.Cross(f, new Vector3(c.UpX, c.UpY, c.UpZ)).normalized;
			Vector3 u = Vector3.Cross(r, f);
			Matrix4x4 m = Matrix4x4.identity;
			m.SetRow(0, new Vector4(r.x, r.y, r.z, -Vector3.Dot(r, eye)));
			m.SetRow(1, new Vector4(u.x, u.y, u.z, -Vector3.Dot(u, eye)));
			m.SetRow(2, new Vector4(-f.x, -f.y, -f.z, Vector3.Dot(f, eye)));
			m.SetRow(3, new Vector4(0f, 0f, 0f, 1f));
			return m;
		}

		/// <summary>The projection for the mode's half-extents, with the core's
		/// perspective / orthographic blend (persp^3, render_cam_mvp).</summary>
		public static Matrix4x4 Projection(CoreCamera c, float tanW, float tanH)
		{
			float n = c.NearZ, f = c.FarZ;
			Matrix4x4 q = Matrix4x4.zero;
			q[0, 0] = 1f / tanW;
			q[1, 1] = 1f / tanH;
			q[2, 2] = -(f + n) / (f - n);
			q[2, 3] = -2f * f * n / (f - n);
			q[3, 2] = -1f;
			if (c.Persp >= 1f) return q;
			float dist = Vector3.Distance(new Vector3(c.EyeX, c.EyeY, c.EyeZ), new Vector3(c.TargetX, c.TargetY, c.TargetZ));
			float hh = dist * tanH, hw = dist * tanW;
			Matrix4x4 o = Matrix4x4.zero;
			o[0, 0] = hw > 0f ? 1f / hw : 0f;
			o[1, 1] = hh > 0f ? 1f / hh : 0f;
			o[2, 2] = -2f / (f - n);
			o[2, 3] = -(f + n) / (f - n);
			o[3, 3] = 1f;
			if (c.Persp <= 0f) return o;
			float wgt = c.Persp * c.Persp * c.Persp;
			Matrix4x4 p = Matrix4x4.zero;
			for (int i = 0; i < 16; i++) p[i] = o[i] + (q[i] - o[i]) * wgt;
			return p;
		}

		public static string Name(AspectMode m)
		{
			return m == AspectMode.Arcade ? "9:16 (arcade)" : m == AspectMode.Square ? "1:1" : "Free (no border)";
		}
	}
}
