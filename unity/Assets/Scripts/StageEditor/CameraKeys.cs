// CameraKeys.cs -- the camera as the games' own keys and the course as points,
// as the stage editor edits them (docs/stage-project.md, camera.json "keys",
// course.json "points"; docs/stage-editor.md, COURSE & CAMERA).  A key read from
// a file is written back as it was until it is changed (an import's keys come
// back byte for byte); a changed one is written whole.  The camera math is the
// core's (render_project.c): the eye offset of a key is
// dist * (cos elev sin yaw, sin elev, cos elev cos yaw) in world terms (yaw 0
// along +z, the course's heading turning negative to the right), elev 90 above,
// 180 level behind.  Plain C# (the resave check compiles it outside Unity).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Ugcc
{
	/// <summary>A camera key (camera.json "keys"): from its beat to the next key's.</summary>
	public sealed class CamKey
	{
		public static readonly string[] Places = { "follow", "fixed", "hold", "tripod", "free", "free_eye", "free_target" };
		public static readonly string[] PlaceLabels = { "Follow", "Stop", "Hold", "Tripod", "Free", "Free eye", "Free target" };
		public static readonly string[] Blends = { "cut", "poses", "params" };
		public static readonly string[] BlendLabels = { "Cut", "Glide", "Swing" };
		public const int Follow = 0, Fixed = 1, Hold = 2, Tripod = 3, Free = 4, FreeEye = 5, FreeTarget = 6;
		public const int Cut = 0, Poses = 1, Params = 2;

		public double Beat;
		public int Place, Blend;
		public bool Ortho;
		public double Dist = 20, Yaw, Elev = 120, Roll;
		public double[] Offset = { 0, 0, 4 }, Target = { 0, 0, 0 }, Eye = { 0, 0, 0 };
		public JObj Src;                    // as read: written back as it was while Edited is false
		public bool Edited;

		public CamKey Clone()
		{
			CamKey k = (CamKey)MemberwiseClone();
			k.Offset = (double[])Offset.Clone();
			k.Target = (double[])Target.Clone();
			k.Eye = (double[])Eye.Clone();
			return k;
		}

		/// <summary>The same camera as `o` (its numbers), keeping this key's beat.</summary>
		public void CopyView(CamKey o)
		{
			Place = o.Place; Blend = o.Blend; Ortho = o.Ortho; Dist = o.Dist; Yaw = o.Yaw; Elev = o.Elev; Roll = o.Roll;
			Offset = (double[])o.Offset.Clone(); Target = (double[])o.Target.Clone(); Eye = (double[])o.Eye.Clone();
			Edited = true;
		}

		// ---- the presets (project.c k_presets): dist, yaw (from behind), elev, offset z ----------------

		public static readonly string[] PresetNames = { "follow", "near", "far", "high", "low", "top", "behind", "side_right", "side_left", "front" };
		public static readonly string[] PresetLabels = { "Follow", "Near", "Far", "High", "Low", "Top", "Behind", "Right side", "Left side", "Front" };
		public static readonly double[,] Presets = {
			{ 20, 0, 120, 4 }, { 14, 0, 125, 4 }, { 32, 0, 120, 4 }, { 24, 0, 100, 4 }, { 16, 0, 160, 4 },
			{ 30, 0, 90, 4 }, { 20, 0, 175, 4 }, { 20, 90, 145, 4 }, { 20, -90, 145, 4 }, { 22, 180, 140, 4 }
		};

		// ---- reading and writing -----------------------------------------------------------------------

		/// <summary>A number of a key or point as the files have it: a number, or "f32:hhhhhhhh" (a float the
		/// decimal form cannot hold: NaN, infinities).</summary>
		public static double Val(object v, double def)
		{
			if (v is double) return (double)v;
			string s = v as string;
			uint bits;
			if (s != null && s.StartsWith("f32:", StringComparison.Ordinal) &&
			    uint.TryParse(s.Substring(4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bits))
				return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
			return def;
		}

		/// <summary>A number for the files: itself, or "f32:..." when it is not a finite one.</summary>
		public static object Out(double v)
		{
			if (!double.IsNaN(v) && !double.IsInfinity(v)) return v;
			return "f32:" + BitConverter.ToUInt32(BitConverter.GetBytes((float)v), 0).ToString("x8");
		}

		static double[] Vec(JObj o, string k, double[] def)
		{
			List<object> a = o.Arr(k);
			if (a == null || a.Count != 3) return (double[])def.Clone();
			return new[] { Val(a[0], 0), Val(a[1], 0), Val(a[2], 0) };
		}

		static int Index(object v, string[] names, int def)
		{
			if (v is double) { int i = (int)(double)v; return i >= 0 && i < names.Length ? i : def; }
			string s = v as string;
			if (s == null) return def;
			s = s.Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
			for (int i = 0; i < names.Length; i++) if (names[i].Replace("_", "") == s) return i;
			return def;
		}

		/// <summary>A key of camera.json, with the values the build takes for what it leaves out.</summary>
		public static CamKey Read(JObj e)
		{
			CamKey k = new CamKey { Src = e };
			int pr = 0;
			if (e.Has("preset")) { pr = Index(e["preset"], PresetNames, 0); }
			k.Beat = e.Num("beat", 0);
			k.Dist = Val(e["dist"], Presets[pr, 0]);
			k.Yaw = Val(e["yaw"], Presets[pr, 1]);
			k.Elev = Val(e["elev"], Presets[pr, 2]);
			k.Offset = Vec(e, "offset", new double[] { 0, 0, Presets[pr, 3] });
			k.Roll = Val(e["roll"], 0);
			k.Ortho = e.Bool("ortho", false);
			k.Place = e.Has("place") ? Index(e["place"], Places, 0) : 0;
			k.Blend = e.Has("blend") ? Index(e["blend"], Blends, 0) : 0;
			k.Target = Vec(e, "target", new double[] { 0, 0, 0 });
			k.Eye = Vec(e, "eye", new double[] { 0, 0, 0 });
			return k;
		}

		static List<object> V3(double[] v) { return new List<object> { Out(v[0]), Out(v[1]), Out(v[2]) }; }

		/// <summary>Not +0 (as the import has it: a -0 is kept, the games' data has it where a sign matters).</summary>
		static bool NZ(double v) { return BitConverter.DoubleToInt64Bits(v) != 0; }

		/// <summary>The key for camera.json: as it was read while unchanged, else written whole.</summary>
		public JObj Write()
		{
			if (!Edited && Src != null) return Src;
			JObj o = new JObj();
			o["beat"] = Json.Tidy(Beat);
			o["place"] = Places[Math.Max(0, Math.Min(6, Place))];
			o["blend"] = Blends[Math.Max(0, Math.Min(2, Blend))];
			o["dist"] = Out(Dist);
			o["yaw"] = Out(Yaw);
			o["elev"] = Out(Elev);
			o["offset"] = V3(Offset);
			if (NZ(Roll)) o["roll"] = Out(Roll);
			if (Ortho) o["ortho"] = true;
			if (Place == Free || Place == FreeTarget || NZ(Target[0]) || NZ(Target[1]) || NZ(Target[2])) o["target"] = V3(Target);
			if (Place == Free || Place == FreeEye || NZ(Eye[0]) || NZ(Eye[1]) || NZ(Eye[2])) o["eye"] = V3(Eye);
			if (Src != null) Json.CopyRest(o, Src, "beat", "preset", "place", "blend", "dist", "yaw", "elev", "offset", "roll", "ortho", "target", "eye");
			return o;
		}

		/// <summary>Whether the two are the same camera (their numbers, the beat aside).</summary>
		public bool SameView(CamKey o)
		{
			return Place == o.Place && Blend == o.Blend && Ortho == o.Ortho && Same(Dist, o.Dist) && Same(Yaw, o.Yaw) && Same(Elev, o.Elev) &&
			       Same(Roll, o.Roll) && Same3(Offset, o.Offset) && Same3(Target, o.Target) && Same3(Eye, o.Eye);
		}

		static bool Same(double a, double b) { return a == b || (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) < 1e-6; }
		static bool Same3(double[] a, double[] b) { return Same(a[0], b[0]) && Same(a[1], b[1]) && Same(a[2], b[2]); }
	}

	/// <summary>A point of a course given as points (course.json "points": [beat, x, y, z]).</summary>
	public sealed class CoursePoint
	{
		public double Beat, X, Y, Z;
		public List<object> Src;            // as read: written back as it was while Edited is false
		public bool Edited;

		public CoursePoint Clone() { return (CoursePoint)MemberwiseClone(); }

		public static CoursePoint Read(object o)
		{
			List<object> a = o as List<object>;
			if (a == null || a.Count < 4) return null;
			return new CoursePoint { Beat = CamKey.Val(a[0], 0), X = CamKey.Val(a[1], 0), Y = CamKey.Val(a[2], 0), Z = CamKey.Val(a[3], 0), Src = a };
		}

		public object Write()
		{
			if (!Edited && Src != null) return Src;
			return new List<object> { Json.Tidy(Beat), CamKey.Out(X), CamKey.Out(Y), CamKey.Out(Z) };
		}
	}

	/// <summary>The camera's math, as the core does it (render_project.c), for the editor's own use: where a key
	/// puts the camera, the key that puts it somewhere, and the words for it.</summary>
	public static class CamMath
	{
		public const double D2R = Math.PI / 180.0, R2D = 180.0 / Math.PI;

		/// <summary>The eye's offset from the target of a distance, yaw and elevation (render_cam_polar).</summary>
		public static double[] Polar(double dist, double yaw, double elev)
		{
			double y = yaw * D2R, e = elev * D2R;
			return new[] { dist * Math.Cos(e) * Math.Sin(y), dist * Math.Sin(e), dist * Math.Cos(e) * Math.Cos(y) };
		}

		/// <summary>The distance, yaw and elevation of an offset, on the branch nearest `elevNear` (both (y, e) and
		/// (y + 180, 180 - e) give it) and with the yaw turned by whole turns to lie nearest `yawNear`.</summary>
		public static void FromPolar(double[] d, double yawNear, double elevNear, out double dist, out double yaw, out double elev)
		{
			dist = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
			if (dist < 1e-9) { yaw = yawNear; elev = elevNear; return; }
			double e1 = Math.Asin(Math.Max(-1, Math.Min(1, d[1] / dist))) * R2D, y1 = Math.Atan2(d[0], d[2]) * R2D;
			double e2 = 180 - e1, y2 = y1 + 180;
			if (Math.Abs(d[0]) < 1e-9 && Math.Abs(d[2]) < 1e-9) { y1 = y2 = yawNear; }   // straight above or below: any yaw
			bool second = Math.Abs(Wrap(e2 - elevNear)) < Math.Abs(Wrap(e1 - elevNear));
			yaw = second ? y2 : y1;
			elev = second ? e2 : e1;
			yaw += 360 * Math.Round((yawNear - yaw) / 360);
		}

		/// <summary>An angle within (-180, 180].</summary>
		public static double Wrap(double a)
		{
			a %= 360;
			if (a > 180) a -= 360;
			if (a <= -180) a += 360;
			return a;
		}

		/// <summary>The course's heading at a time (degrees about +Y, 0 along +z), as the build turns a shot with it
		/// (stagebuild.c rail_heading): the direction of the course's piece there, else of the nearest piece that goes
		/// somewhere across the ground; turned by whole turns to lie within half a turn of `near`.</summary>
		public static double Heading(RailGeom rail, double ms, double near = 0)
		{
			int n = rail.Count;
			double yaw = near;
			if (n < 2) return yaw;
			int lo = 0, hi = n;
			while (lo < hi) { int mid = (lo + hi) >> 1; if (rail.Ms[mid] <= ms) lo = mid + 1; else hi = mid; }
			int i = lo > 0 ? lo - 1 : 0;
			if (i + 1 >= n) i = n - 2;
			for (int k = 0; k < n; k++) {
				int j = (k & 1) != 0 ? i + (k + 1) / 2 : i - k / 2;
				if ((k & 1) != 0 ? j + 1 >= n : i < k / 2) continue;
				double dx = rail.P[j + 1][0] - rail.P[j][0], dz = rail.P[j + 1][2] - rail.P[j][2];
				if (dx * dx + dz * dz < 1e-8) continue;
				yaw = Math.Atan2(dx, dz) * R2D;
				break;
			}
			while (yaw - near > 180) yaw -= 360;
			while (yaw - near < -180) yaw += 360;
			return yaw;
		}

		public static double[] Add(double[] a, double[] b) { return new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] }; }
		public static double[] Sub(double[] a, double[] b) { return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
		public static double[] Scale(double[] a, double s) { return new[] { a[0] * s, a[1] * s, a[2] * s }; }
		public static double Length(double[] a) { return Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]); }

		/// <summary>Whether a key of this place uses its world target / its world eye.</summary>
		public static bool UsesTarget(int place) { return place == CamKey.Free || place == CamKey.FreeTarget; }
		public static bool UsesEye(int place) { return place == CamKey.Free || place == CamKey.FreeEye; }
		/// <summary>Whether a key of this place uses its distance, yaw and elevation.</summary>
		public static bool UsesAngles(int place) { return place == CamKey.Follow || place == CamKey.Fixed || place == CamKey.Tripod || place == CamKey.FreeTarget; }

		// ---- in the rider's terms ----------------------------------------------------------------------

		/// <summary>Where a key's eye is round the rider at heading h: `around` 0 behind, 90 on its right, -90 on its
		/// left, 180 in front; `up` degrees above level.</summary>
		public static void AroundUp(CamKey k, double h, out double around, out double up)
		{
			double ce = Math.Cos(k.Elev * D2R), se = Math.Sin(k.Elev * D2R);
			up = Math.Atan2(se, Math.Abs(ce)) * R2D;
			around = Wrap(k.Yaw - h + (ce < 0 ? 0 : 180));
		}

		/// <summary>Key k's yaw and elevation set to put its eye `around` and `up` (as AroundUp) at heading h, on the
		/// branch nearest its own numbers.</summary>
		public static void SetAroundUp(CamKey k, double h, double around, double up)
		{
			double phi = (h + 180 + around) * D2R, e = Math.Max(-90, Math.Min(90, up)) * D2R;
			double[] v = { Math.Cos(e) * Math.Sin(phi), Math.Sin(e), Math.Cos(e) * Math.Cos(phi) };
			double dist, yaw, elev;
			FromPolar(v, k.Yaw, k.Elev, out dist, out yaw, out elev);
			k.Yaw = yaw;
			k.Elev = elev;
			k.Edited = true;
		}

		/// <summary>The point a key looks at, from the rider at heading h: ahead of it, to its right, above it.</summary>
		public static void Aim(CamKey k, double h, out double ahead, out double right, out double up)
		{
			double s = Math.Sin(h * D2R), c = Math.Cos(h * D2R);
			ahead = k.Offset[0] * s + k.Offset[2] * c;
			right = -k.Offset[0] * c + k.Offset[2] * s;
			up = k.Offset[1];
		}

		public static void SetAim(CamKey k, double h, double ahead, double right, double up)
		{
			double s = Math.Sin(h * D2R), c = Math.Cos(h * D2R);
			k.Offset = new[] { ahead * s - right * c, up, ahead * c + right * s };
			k.Edited = true;
		}

		// ---- moving a view -----------------------------------------------------------------------------

		/// <summary>The eye turned round the target: `dAround` degrees about the vertical, `dUp` degrees up over it
		/// (kept short of straight above and below).</summary>
		public static double[] Orbit(double[] eye, double[] target, double dAround, double dUp)
		{
			double[] d = Sub(eye, target);
			double dist = Length(d), hz = Math.Sqrt(d[0] * d[0] + d[2] * d[2]);
			if (dist < 1e-6) return (double[])eye.Clone();
			double az = (hz > 1e-9 ? Math.Atan2(d[0], d[2]) * R2D : 0) + dAround, el = Math.Atan2(d[1], hz) * R2D + dUp;
			el = Math.Max(-89, Math.Min(89, el));
			double a = az * D2R, e = el * D2R;
			return new[] { target[0] + dist * Math.Cos(e) * Math.Sin(a), target[1] + dist * Math.Sin(e), target[2] + dist * Math.Cos(e) * Math.Cos(a) };
		}

		/// <summary>A vector turned by `deg` about +Y (a heading h becomes h + deg).</summary>
		public static double[] RotY(double[] v, double deg)
		{
			double a = deg * D2R, c = Math.Cos(a), s = Math.Sin(a);
			return new[] { v[0] * c + v[2] * s, v[1], -v[0] * s + v[2] * c };
		}

		/// <summary>Key k turned with the course by `deg` about +Y round `pivot` (a bend of the course there): it shows
		/// the turned course as it showed the course before.</summary>
		public static void Turn(CamKey k, double deg, double[] pivot)
		{
			k.Yaw += deg;
			k.Offset = RotY(k.Offset, deg);
			if (UsesTarget(k.Place)) k.Target = Add(pivot, RotY(Sub(k.Target, pivot), deg));
			if (UsesEye(k.Place)) k.Eye = Add(pivot, RotY(Sub(k.Eye, pivot), deg));
			k.Edited = true;
		}

		/// <summary>Key k's view mirrored left for right about the course at its time (the rider's right becomes its left).</summary>
		public static void Mirror(CamKey k, RailGeom rail, double ms)
		{
			double h = Heading(rail, ms), s = Math.Sin(h * D2R), c = Math.Cos(h * D2R);
			double[] r = rail.At(ms);
			k.Yaw = 2 * h - k.Yaw;
			k.Offset = MirrorVec(k.Offset, s, c);
			if (UsesTarget(k.Place)) k.Target = Add(r, MirrorVec(Sub(k.Target, r), s, c));
			if (UsesEye(k.Place)) k.Eye = Add(r, MirrorVec(Sub(k.Eye, r), s, c));
			k.Roll = -k.Roll;
			k.Edited = true;
		}

		static double[] MirrorVec(double[] v, double s, double c)
		{
			double rr = -v[0] * c + v[2] * s;                       // along the rider's right (-c, 0, s)
			return new[] { v[0] + 2 * rr * c, v[1], v[2] - 2 * rr * s };
		}

		/// <summary>The eye and target a key gives at its own time `ms` (no blend runs there; a hold copies the key
		/// before, which this cannot see: it is given that key's view, `before`).</summary>
		public static void PoseAt(CamKey k, RailGeom rail, double ms, CamKey before, out double[] eye, out double[] target)
		{
			if (k.Place == CamKey.Hold && before != null) { PoseAt(before, rail, ms, null, out eye, out target); return; }
			double[] r = rail.At(ms), p = Polar(k.Dist, k.Yaw, k.Elev);
			switch (k.Place) {
			case CamKey.Free: target = (double[])k.Target.Clone(); eye = (double[])k.Eye.Clone(); return;
			case CamKey.FreeEye: target = Add(r, k.Offset); eye = (double[])k.Eye.Clone(); return;
			case CamKey.FreeTarget: target = (double[])k.Target.Clone(); eye = Add(r, p); return;
			case CamKey.Tripod: target = Add(r, k.Offset); eye = Add(r, p); return;
			default: target = Add(r, k.Offset); eye = Add(target, p); return;
			}
		}

		/// <summary>Key k's numbers set so that at its own time `ms` it shows this eye and target, in its own place
		/// (the inverse of PoseAt; a hold is left as it is).</summary>
		public static void SetPose(CamKey k, RailGeom rail, double ms, double[] eye, double[] target)
		{
			double[] r = rail.At(ms), d;
			double dist, yaw, elev;
			switch (k.Place) {
			case CamKey.Hold: return;
			case CamKey.Free: k.Target = (double[])target.Clone(); k.Eye = (double[])eye.Clone(); k.Edited = true; return;
			case CamKey.FreeEye: k.Offset = Sub(target, r); k.Eye = (double[])eye.Clone(); k.Edited = true; return;
			case CamKey.FreeTarget: k.Target = (double[])target.Clone(); d = Sub(eye, r); break;
			case CamKey.Tripod: k.Offset = Sub(target, r); d = Sub(eye, r); break;
			default: k.Offset = Sub(target, r); d = Sub(eye, target); break;
			}
			FromPolar(d, k.Yaw, k.Elev, out dist, out yaw, out elev);
			k.Dist = dist;
			k.Yaw = yaw;
			k.Elev = elev;
			k.Edited = true;
		}

		/// <summary>A preset's key at a time: its numbers turned with the course's heading there (as a shot is).</summary>
		public static CamKey PresetKey(int preset, RailGeom rail, double beat, double ms)
		{
			double h = Heading(rail, ms), c = Math.Cos(h * D2R), s = Math.Sin(h * D2R), oz = CamKey.Presets[preset, 3];
			return new CamKey {
				Beat = beat, Place = CamKey.Follow, Blend = CamKey.Cut, Dist = CamKey.Presets[preset, 0], Yaw = h + CamKey.Presets[preset, 1],
				Elev = CamKey.Presets[preset, 2], Offset = new[] { oz * s, 0, oz * c }, Edited = true
			};
		}

		/// <summary>The preset a key looks most like at its time (-1: none is near), and its distance over the
		/// preset's.</summary>
		public static int NearestPreset(CamKey k, RailGeom rail, double ms, out double ratio)
		{
			ratio = 1;
			if (k.Place != CamKey.Follow && k.Place != CamKey.Fixed && k.Place != CamKey.Tripod) return -1;
			// in the rider's terms, on the presets' branch (elevation past 90, the yaw from behind) whichever way the key has it
			double around, up, h = Heading(rail, ms);
			AroundUp(k, h, out around, out up);
			double elev = 180 - up, best = double.MaxValue;
			int bi = -1;
			for (int i = 0; i < CamKey.PresetNames.Length; i++) {
				double dy = Wrap(around - CamKey.Presets[i, 1]) / 45, de = (elev - CamKey.Presets[i, 2]) / 20, dd = Math.Log(Math.Max(1e-3, k.Dist) / CamKey.Presets[i, 0]) / 0.5;
				if (CamKey.Presets[i, 2] <= 90 && Math.Abs(elev - 90) < 12) dy = 0;     // from straight above: any way round
				double sc = dy * dy + de * de + dd * dd;
				if (sc < best) { best = sc; bi = i; }
			}
			if (bi < 0 || best > 2.5) return -1;
			ratio = k.Dist / CamKey.Presets[bi, 0];
			return bi;
		}

		/// <summary>The preset a key looks like, in a word or three ("High", "High, closer"); "" when none is near.</summary>
		public static string Like(CamKey k, RailGeom rail, double ms)
		{
			double ratio;
			int i = NearestPreset(k, rail, ms, out ratio);
			if (i < 0) return "";
			return CamKey.PresetLabels[i] + (ratio < 0.8 ? ", closer" : ratio > 1.25 ? ", further" : "");
		}

		static string Deg(double a) { double r = Math.Round(a); return r.ToString(CultureInfo.InvariantCulture) + (Math.Abs(r) == 1 ? " degree" : " degrees"); }
		static string Units(double d) { return Math.Round(d, d < 10 ? 1 : 0).ToString(CultureInfo.InvariantCulture); }

		/// <summary>Where a key's camera sits, in words: "20 units away, 60 degrees above, behind the rider".</summary>
		public static string Where(CamKey k, RailGeom rail, double ms)
		{
			// the eye lies along the yaw's direction from the target while cos(elev) > 0, against it beyond 90
			double ce = Math.Cos(k.Elev * D2R), se = Math.Sin(k.Elev * D2R), up = Math.Atan2(se, Math.Abs(ce)) * R2D;
			double dir = Wrap(k.Yaw - Heading(rail, ms) + (ce < 0 ? 180 : 0));     // 0 ahead of the rider, 180 behind, -90 its right
			double a = Math.Abs(dir);
			string side = a > 160 ? "behind" : a < 20 ? "in front" : a >= 70 && a <= 110 ? (dir < 0 ? "on the right" : "on the left")
			            : (a > 110 ? "behind, to the " : "in front, to the ") + (dir < 0 ? "right" : "left");
			string height;
			if (up >= 87) { height = "straight above"; side = ""; }
			else if (up <= -87) { height = "straight below"; side = ""; }
			else if (Math.Abs(up) < 3) height = "level";
			else height = Deg(Math.Abs(up)) + (up > 0 ? " above" : " below");
			return Units(k.Dist) + " units away, " + height + (side.Length > 0 ? ", " + side : "");
		}

		/// <summary>A key in a sentence: what the camera does from its beat, and how it moves into the next key.</summary>
		public static string Sentence(CamKey k, CamKey next, RailGeom rail, double ms, double nextMs)
		{
			StringBuilder b = new StringBuilder();
			switch (k.Place) {
			case CamKey.Follow: b.Append("Follows the rider from ").Append(Where(k, rail, ms)).Append('.'); break;
			case CamKey.Fixed: b.Append("Stops where the rider is at this beat and keeps that view (").Append(Where(k, rail, ms)).Append(") while the course runs on."); break;
			case CamKey.Tripod: b.Append("Stays where it is at this beat (").Append(Where(k, rail, ms)).Append(") and turns to watch the rider."); break;
			case CamKey.Hold: b.Append("Keeps the previous key's view, frozen."); break;
			case CamKey.Free: b.Append("Looks from a fixed point in the world at another fixed point."); break;
			case CamKey.FreeEye: b.Append("Watches the rider from a fixed point in the world."); break;
			default: b.Append("Moves with the rider but looks at a fixed point in the world."); break;
			}
			if (k.Ortho) b.Append(" Flat (orthographic) view.");
			if (Math.Abs(k.Roll) >= 1) b.Append(" Tilted ").Append(Deg(Math.Abs(k.Roll))).Append('.');
			if (next == null) b.Append(" It lasts to the end.");
			else {
				double beats = Math.Max(0, next.Beat - k.Beat);
				string len = Units(beats) + (Math.Abs(beats - 1) < 1e-9 ? " beat" : " beats");
				b.Append(k.Blend == CamKey.Cut ? " Then it cuts to the next key, " + len + " later."
				        : k.Blend == CamKey.Params ? " Then it swings into the next key over " + len + ", turning around the rider."
				        : " Then it glides straight into the next key over " + len + ".");
				if (k.Blend == CamKey.Params && next.Place != k.Place) b.Append(" (The next key is of another kind, so the view jumps where it starts. Glide moves smoothly.)");
			}
			return b.ToString();
		}
	}

	/// <summary>A course as the camera sees it: points (ms, x, y, z) in time order, followed in a straight line between
	/// them and held at both ends (render_cam_rail_at).</summary>
	public sealed class RailGeom
	{
		public readonly int[] Ms;
		public readonly double[][] P;

		public RailGeom(int[] ms, double[][] p) { Ms = ms; P = p; }

		public int Count { get { return Ms.Length; } }

		public double[] At(double ms)
		{
			int n = Ms.Length;
			if (n == 0) return new double[] { 0, 0, 0 };
			int lo = 0, hi = n;
			while (lo < hi) { int mid = (lo + hi) >> 1; if (Ms[mid] <= ms) lo = mid + 1; else hi = mid; }
			int i = lo - 1;
			if (i < 0) return (double[])P[0].Clone();
			if (i >= n - 1) return (double[])P[n - 1].Clone();
			double f = Ms[i + 1] > Ms[i] ? Math.Max(0, Math.Min(1, (ms - Ms[i]) / (Ms[i + 1] - Ms[i]))) : 0;
			return new[] { P[i][0] + (P[i + 1][0] - P[i][0]) * f, P[i][1] + (P[i + 1][1] - P[i][1]) * f, P[i][2] + (P[i + 1][2] - P[i][2]) * f };
		}
	}
}
