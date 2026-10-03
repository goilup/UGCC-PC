// BindingsTest.cs -- unity/Assets/Scripts/Core/UgccCore.cs against the real
// ugcc_core.dll, outside Unity: the struct sizes, a chart's data, and an
// autoplay through the C# bindings at 540 fps. Built and run by run.ps1.
//   run.ps1 <chart.wch | chart.dat> [difficulty]
//   run.ps1 <game folder>            (the first song: its music, jacket and hardest chart)
using System;
using System.IO;
using Ugcc.Core;

static class BindingsTest
{
	static int Main(string[] args)
	{
		string bad = Native.Check();
		if (bad != null) { Console.WriteLine("LAYOUT MISMATCH: " + bad); return 1; }
		Console.WriteLine("ugcc_core API " + Native.ugcc_api_version() + ": every struct matches");
		if (args.Length < 1) return 0;
		if (Directory.Exists(args[0])) {
			using (Game g = Game.Open(args[0])) {
				Console.WriteLine(g.KindName + " at " + g.Root + ": " + g.Songs.Length + " songs");
				Song s = g.Songs[0];
				int d = 3;
				while (d > 0 && !s.Info.HasChart(d)) d--;
				Console.WriteLine(string.Format("song 0: {0} / {1}, bpm {2}, {3}, levels {4} {5} {6} {7}", s.Title, s.Artist, s.Bpm,
					s.Duration, s.Info.Level(0), s.Info.Level(1), s.Info.Level(2), s.Info.Level(3)));
				using (AudioDecoder a = new AudioDecoder(s.MusicPath)) {
					float[] buf = new float[4096 * a.Info.Channels];
					int got = a.Read(buf, 4096);
					Console.WriteLine(string.Format("music: {0} Hz, {1} ch, {2:F1} s; read {3} frames", a.Info.Rate, a.Info.Channels,
						a.Info.Frames / (double)a.Info.Rate, got));
				}
				int w, h;
				byte[] px = ImageDecoder.Load(s.JacketPath, true, out w, out h);
				Console.WriteLine("jacket: " + (px != null ? w + " x " + h : "none"));
				using (Chart c = g.LoadChart(s, d)) return Autoplay(c, d);
			}
		}
		using (Chart c = Chart.Load(args[0])) return Autoplay(c, args.Length > 1 ? int.Parse(args[1]) : 2);
	}

	static int Autoplay(Chart c, int diff)
	{
		Note[] notes = c.Notes();
		RailPoint[] rail = c.Rail();
		Console.WriteLine(c.Info.Stem + ": " + notes.Length + " notes, " + rail.Length + " rail points, end " +
			c.Info.EndMs + " ms, " + c.Info.CamKeyCount + " camera keys, source version " + c.Info.SrcVersion);
		Camera cam = c.CameraAt(notes[0].TimeMs);
		Console.WriteLine(string.Format("first note {0} ms type {1} at ({2:F2}, {3:F2}, {4:F2}); camera eye ({5:F1}, {6:F1}, {7:F1}) fovy {8}",
			notes[0].TimeMs, notes[0].Type, notes[0].X, notes[0].Y, notes[0].Z, cam.EyeX, cam.EyeY, cam.EyeZ, cam.FovyDeg));
		// the camera of the chart's own keys over its own rail (what the stage editor shows its edits with) is CameraAt's
		float scale;
		CameraKey[] keys = c.CameraKeys(out scale);
		int end = Math.Max(c.Info.EndMs, c.Info.RailEndMs) + 1000, steps = end / 7 + 1;
		int[] times = new int[steps];
		for (int i = 0; i < steps; i++) times[i] = i * 7 - 500;
		Camera[] ev0 = Chart.Eval(keys, rail, scale, times);
		int differ = 0;
		for (int i = 0; i < steps; i++) {
			Camera a = c.CameraAt(times[i]), b = ev0[i];
			if (a.EyeX != b.EyeX || a.EyeY != b.EyeY || a.EyeZ != b.EyeZ || a.TargetX != b.TargetX || a.TargetY != b.TargetY || a.TargetZ != b.TargetZ ||
			    a.UpX != b.UpX || a.UpY != b.UpY || a.UpZ != b.UpZ || a.Persp != b.Persp || a.FarZ != b.FarZ) differ++;
		}
		Console.WriteLine(string.Format("camera of {0} keys (scale {1}) evaluated at {2} times: {3}", keys.Length, scale, steps,
			differ == 0 ? "the same as the chart's own every time" : differ + " differ"));
		if (differ > 0) return 1;
		if (Native.ugcc_play_begin(c.Handle, diff, 1) == 0) { Console.WriteLine("play: " + Native.LastError); return 1; }
		Event[] ev = new Event[256];
		int events = 0, n;
		for (double t = -2000; t < c.Info.EndMs + 2000; t += 1000.0 / 540.0) {
			Native.ugcc_play_update((int)t, IntPtr.Zero);
			while ((n = Native.ugcc_play_events(ev, ev.Length)) > 0) events += n;
		}
		Result r;
		Native.ugcc_play_finish(c.Info.EndMs + 2000, out r);
		while ((n = Native.ugcc_play_events(ev, ev.Length)) > 0) events += n;
		Native.ugcc_play_end();
		Console.WriteLine(string.Format("autoplay at 540 fps through C#: total {0:F1}  GREAT {1} COOL {2} GOOD {3} MISS {4}  max chain {5}/{6}  events {7}{8}",
			r.Total, r.Great, r.Cool, r.Good, r.Miss, r.MaxChain, r.TheoMaxChain, events, r.Perfect != 0 ? "  PERFECT" : ""));
		return 0;
	}
}
