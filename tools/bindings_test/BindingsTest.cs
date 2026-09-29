// BindingsTest.cs -- unity/Assets/Scripts/Core/UgccCore.cs against the real
// ugcc_core.dll, outside Unity: the struct sizes, a chart's data, and an
// autoplay through the C# bindings at 540 fps. Built and run by run.ps1.
using System;
using Ugcc.Core;

static class BindingsTest
{
	static int Main(string[] args)
	{
		string bad = Native.Check();
		if (bad != null) { Console.WriteLine("LAYOUT MISMATCH: " + bad); return 1; }
		Console.WriteLine("ugcc_core API " + Native.ugcc_api_version() + ": every struct matches");
		if (args.Length < 1) return 0;
		int diff = args.Length > 1 ? int.Parse(args[1]) : 2;
		using (Chart c = Chart.Load(args[0])) {
			Note[] notes = c.Notes();
			RailPoint[] rail = c.Rail();
			Console.WriteLine(c.Info.Stem + ": " + notes.Length + " notes, " + rail.Length + " rail points, end " +
				c.Info.EndMs + " ms, " + c.Info.CamKeyCount + " camera keys");
			Camera cam = c.CameraAt(notes[0].TimeMs);
			Console.WriteLine(string.Format("first note {0} ms type {1} at ({2:F2}, {3:F2}, {4:F2}); camera eye ({5:F1}, {6:F1}, {7:F1}) fovy {8}",
				notes[0].TimeMs, notes[0].Type, notes[0].X, notes[0].Y, notes[0].Z, cam.EyeX, cam.EyeY, cam.EyeZ, cam.FovyDeg));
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
		}
		return 0;
	}
}
