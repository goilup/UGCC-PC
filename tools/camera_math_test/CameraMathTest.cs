// CameraMathTest.cs -- CamMath (the stage editor's camera math) against the core's camera on a game's charts.
//   camera_math_test <game folder>
using System;
using System.IO;
using Ugcc;
using Ugcc.Core;

static class CameraMathTest
{
	static int keys, bad;
	static double worstPose, worstSet, worstPlace, worstTerms, worstMirror, worstTurn;

	static CamKey Key(CameraKey c)
	{
		return new CamKey {
			Place = c.Place, Blend = c.Blend, Ortho = c.Persp == 0, Dist = c.Dist, Yaw = c.YawDeg, Elev = c.ElevDeg, Roll = c.E6,
			Offset = new double[] { c.Off0, c.Off1, c.Off2 }, Target = new double[] { c.E0, c.E1, c.E2 }, Eye = new double[] { c.E3, c.E4, c.E5 }
		};
	}

	static double Far(double[] a, double[] b) { return CamMath.Length(CamMath.Sub(a, b)); }

	static void Note(ref double w, double d, string what)
	{
		if (d > w) { w = d; }
		if (d > 1e-3 && bad++ < 12) Console.WriteLine("  " + what + ": off by " + d.ToString("0.######"));
	}

	static int Main(string[] args)
	{
		string why = Native.Check();
		if (why != null) { Console.WriteLine(why); return 1; }
		int charts = 0;
		using (Game g = Game.Open(args[0])) {
			foreach (Song s in g.Songs) {
				for (int slot = 0; slot < SongInfo.Slots; slot++) {
					if (!s.Info.HasChart(slot)) continue;
					Chart c;
					try { c = g.LoadChart(s, slot); } catch (Exception) { continue; }
					using (c) { One(c, s.Short + "/" + slot); }
					charts++;
				}
			}
		}
		Console.WriteLine(string.Format("{0} charts, {1} keys: a key's view at its time {2:0.######} at worst; a key set to a view {3:0.######}; " +
			"a key changed to another place keeping its view {4:0.######}; around/up/aim {5:0.######}; mirrored twice {6:0.######}; a bend {7:0.######}",
			charts, keys, worstPose, worstSet, worstPlace, worstTerms, worstMirror, worstTurn));
		Console.WriteLine(bad == 0 ? "the editor's camera math is the core's" : bad + " differ");
		return bad == 0 ? 0 : 1;
	}

	static void One(Chart c, string name)
	{
		float scale;
		CameraKey[] ck = c.CameraKeys(out scale);
		RailPoint[] rp = c.Rail();
		if (ck.Length == 0 || rp.Length == 0) return;
		int[] ms = new int[rp.Length];
		double[][] pp = new double[rp.Length][];
		for (int i = 0; i < rp.Length; i++) { ms[i] = rp[i].TimeMs; pp[i] = new double[] { rp[i].X, rp[i].Y, rp[i].Z }; }
		RailGeom rail = new RailGeom(ms, pp);
		int[] times = new int[ck.Length];
		for (int i = 0; i < ck.Length; i++) times[i] = ck[i].TimeMs;
		Camera[] core = Chart.Eval(ck, rp, 1f, times);
		for (int i = 0; i < ck.Length; i++) {
			// a key's own time: no blend runs there, unless the next key is at the same time (it rules) or it is a hold
			if (ck[i].Place == CamKey.Hold || ck[i].Place > 6 || (i + 1 < ck.Length && ck[i + 1].TimeMs == ck[i].TimeMs)) continue;
			if (i > 0 && ck[i - 1].TimeMs == ck[i].TimeMs) continue;
			CamKey k = Key(ck[i]);
			double t = ck[i].TimeMs;
			double[] eye, target;
			CamMath.PoseAt(k, rail, t, null, out eye, out target);
			double[] ce = { core[i].EyeX, core[i].EyeY, core[i].EyeZ }, ct = { core[i].TargetX, core[i].TargetY, core[i].TargetZ };
			string at = name + " key " + i + " (" + CamKey.Places[k.Place] + ")";
			keys++;
			double scaleOf = Math.Max(1.0, CamMath.Length(CamMath.Sub(ce, ct)));
			Note(ref worstPose, (Far(eye, ce) + Far(target, ct)) / scaleOf, at + " pose");
			// set to the view it has: the same view
			CamKey s = k.Clone();
			CamMath.SetPose(s, rail, t, eye, target);
			double[] e2, t2;
			CamMath.PoseAt(s, rail, t, null, out e2, out t2);
			Note(ref worstSet, (Far(e2, eye) + Far(t2, target)) / scaleOf, at + " set to its view");
			// another place, the same view
			for (int pl = 0; pl < 7; pl++) {
				if (pl == CamKey.Hold) continue;
				CamKey q = k.Clone();
				q.Place = pl;
				CamMath.SetPose(q, rail, t, eye, target);
				CamMath.PoseAt(q, rail, t, null, out e2, out t2);
				Note(ref worstPlace, (Far(e2, eye) + Far(t2, target)) / scaleOf, at + " as " + CamKey.Places[pl]);
			}
			if (CamMath.UsesAngles(k.Place)) {
				double h = CamMath.Heading(rail, t), around, up, ah, ri, au;
				CamMath.AroundUp(k, h, out around, out up);
				CamMath.Aim(k, h, out ah, out ri, out au);
				CamKey q = k.Clone();
				q.Yaw += 77; q.Elev = 180 - q.Elev; q.Offset = new double[] { 1, 2, 3 };
				CamMath.SetAroundUp(q, h, around, up);
				CamMath.SetAim(q, h, ah, ri, au);
				CamMath.PoseAt(q, rail, t, null, out e2, out t2);
				Note(ref worstTerms, (Far(e2, eye) + Far(t2, target)) / scaleOf, at + " in the rider's terms");
			}
			CamKey m = k.Clone();
			CamMath.Mirror(m, rail, t);
			CamMath.Mirror(m, rail, t);
			CamMath.PoseAt(m, rail, t, null, out e2, out t2);
			Note(ref worstMirror, (Far(e2, eye) + Far(t2, target)) / scaleOf, at + " mirrored twice");
			// a bend of everything round a point: the view turns with it
			double[] pivot = { 3, 0, -7 };
			CamKey b = k.Clone();
			CamMath.Turn(b, 33, pivot);
			int[] ms2 = (int[])ms.Clone();
			double[][] pp2 = new double[pp.Length][];
			for (int j = 0; j < pp.Length; j++) pp2[j] = CamMath.Add(pivot, CamMath.RotY(CamMath.Sub(pp[j], pivot), 33));
			RailGeom bent = new RailGeom(ms2, pp2);
			CamMath.PoseAt(b, bent, t, null, out e2, out t2);
			double[] eb = CamMath.Add(pivot, CamMath.RotY(CamMath.Sub(eye, pivot), 33)), tb = CamMath.Add(pivot, CamMath.RotY(CamMath.Sub(target, pivot), 33));
			Note(ref worstTurn, (Far(e2, eb) + Far(t2, tb)) / scaleOf, at + " bent");
		}
	}
}
