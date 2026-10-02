// ChartHelp.cs -- the stage editor's help with the charts (step E6 of
// docs/chart-editor.md): a starting chart made from the music, and an easier
// chart derived from a harder one.  Both are starting points in the shipped
// charts' manner, to be played and corrected by hand.
//
//   From the music   the attacks (BeatDetect's onset curve) are scored on the
//                    beat grid, weighted by where they fall in the bar; each
//                    8-bar stretch gets notes by how loud it is, the strongest
//                    first, never closer than the difficulty allows.  Then the
//                    kinds: a HOLD where the sound carries on to the next note,
//                    a CRITICAL into each section, SLIDEs on the brightest attacks
//                    (left and right in turn, up into a bar), a DUAL SLIDE or two
//                    on EXTRA, and AD-LIBs in the gaps (one in twenty notes; FULL
//                    CHAIN needs one).
//   Derived          the harder chart's notes, the strongest kept first (the bar's
//                    first beat, then its half, its beats, the half beats ...,
//                    CRITICALs and sustains before plain notes), none closer than
//                    the easier difficulty allows nor inside a kept sustain; the
//                    two-hand and fast kinds made simpler (a DUAL SLIDE one arrow,
//                    a SCRATCH or BEAT a HOLD, on EASY most SLIDEs and CRITICALs
//                    plain HITs and the sustains at most four beats).
using System;
using System.Collections.Generic;

namespace Ugcc
{
	public static class ChartHelp
	{
		const double FrameMs = 10.0;                                   // BeatDetect's onset frames
		static readonly double[] Density = { 0.42, 0.75, 1.15, 1.7 };    // notes a beat in the loudest stretch
		static readonly double[] MinGap = { 1.0, 0.5, 0.25, 0.25 };     // beats from one note to the next
		static readonly double[] Step = { 1.0, 0.5, 0.25, 0.25 };       // the grid searched
		static readonly double[] SlideShare = { 0.1, 0.18, 0.26, 0.32 };

		/// <summary>Where a beat falls in the bar: 1 the bar's first beat, then its third, the other beats, the half
		/// beats, the quarters, the rest.</summary>
		public static double Weight(double beat)
		{
			double b = beat - Math.Floor(beat / 4) * 4;
			if (Near(b, 0)) return 1.0;
			if (Near(b, 2)) return 0.85;
			if (Near(b - Math.Round(b), 0)) return 0.7;
			if (Near(b * 2 - Math.Round(b * 2), 0)) return 0.5;
			if (Near(b * 4 - Math.Round(b * 4), 0)) return 0.35;
			return 0.2;
		}

		static bool Near(double a, double b) { return Math.Abs(a - b) < 1e-6; }

		static float Peak(float[] a, double frame, int reach)
		{
			int c = (int)Math.Round(frame);
			float m = 0f;
			for (int i = Math.Max(0, c - reach); i <= Math.Min(a.Length - 1, c + reach); i++) m = Math.Max(m, a[i]);
			return m;
		}

		static float Mean(float[] a, double f0, double f1)
		{
			int i0 = Math.Max(0, (int)f0), i1 = Math.Min(a.Length, (int)f1);
			if (i1 <= i0) return 0f;
			double s = 0;
			for (int i = i0; i < i1; i++) s += a[i];
			return (float)(s / (i1 - i0));
		}

		/// <summary>The music's loudness (RMS) every 10 ms.</summary>
		static float[] Envelope(float[] mono, int rate)
		{
			int hop = Math.Max(1, rate / 100), n = mono.Length / hop;
			float[] e = new float[n];
			for (int f = 0; f < n; f++) {
				double s = 0;
				for (int k = 0; k < hop; k++) { float v = mono[f * hop + k]; s += v * v; }
				e[f] = (float)Math.Sqrt(s / hop);
			}
			return e;
		}

		sealed class Cand
		{
			public double Beat;
			public float Strength, Bright, Score;
			public bool Picked;
		}

		/// <summary>A chart of difficulty `diff` (0 EASY .. 3 EXTRA) for the music (mono at `rate`) on the project's beat
		/// grid, up to `endBeat`; `sections` (may be empty) get a CRITICAL each.  The same seed makes the same chart.</summary>
		public static List<EdNote> FromMusic(float[] mono, int rate, StageProject p, int diff, List<Section> sections, double endBeat, int seed)
		{
			List<EdNote> notes = new List<EdNote>();
			float[] low;
			float[] on = BeatDetect.OnsetCurve(mono, rate, out low);
			if (on.Length < 300) return notes;
			float[] env = Envelope(mono, rate);
			diff = Math.Max(0, Math.Min(3, diff));
			Random rng = new Random(seed * 7919 + diff);
			double songMs = Math.Min(on.Length, env.Length) * FrameMs;
			double first = Math.Ceiling(p.BeatAt(1500.0) * 4) / 4;                 // a moment to get ready
			double last = Math.Min(endBeat, p.BeatAt(songMs - 1500.0));
			double step = Step[diff];

			// every grid point: its attack (the onset curve's peak within 30 ms), how bright it is, where it falls in the bar
			List<Cand> grid = new List<Cand>();
			for (double b = Math.Ceiling(first / step) * step; b <= last + 1e-9; b += step) {
				double fr = p.MsAt(b) / FrameMs;
				float s = Peak(on, fr, 3), l = low.Length > 0 ? Peak(low, fr, 3) : 0f;
				grid.Add(new Cand { Beat = b, Strength = s, Bright = s > 1e-6f ? Math.Max(0f, s - l) / s : 0f });
			}
			if (grid.Count == 0) return notes;
			List<float> sorted = grid.ConvertAll(c => c.Strength);
			sorted.Sort();
			float top = Math.Max(1e-6f, sorted[(int)(sorted.Count * 0.95)]);
			foreach (Cand c in grid) c.Score = (float)(Math.Min(1.0, c.Strength / top) * Weight(c.Beat));

			// each 8-bar stretch: notes by its loudness, the strongest first, the gaps kept
			double gap = MinGap[diff];
			List<float> stretchLoud = new List<float>();
			List<double> stretchFrom = new List<double>();
			for (double a = first; a < last; a += 32) {
				stretchFrom.Add(a);
				stretchLoud.Add(Mean(env, p.MsAt(a) / FrameMs, p.MsAt(Math.Min(a + 32, last)) / FrameMs));
			}
			float lmax = 1e-6f, lmin = float.MaxValue;
			foreach (float v in stretchLoud) { lmax = Math.Max(lmax, v); lmin = Math.Min(lmin, v); }
			SortedSet<long> taken = new SortedSet<long>();
			Func<double, long> key = b => (long)Math.Round(b * 48);
			Func<double, bool> free = b => {
				long k = key(b), g = key(gap) - 1;
				return taken.GetViewBetween(k - g, k + g).Count == 0;
			};
			for (int si = 0; si < stretchFrom.Count; si++) {
				double a = stretchFrom[si], z = Math.Min(a + 32, last + 1e-9);
				float loud = lmax - lmin > 1e-6f ? (stretchLoud[si] - lmin) / (lmax - lmin) : 1f;
				int want = (int)Math.Round((z - a) * Density[diff] * (0.45 + 0.75 * loud));
				List<Cand> here = grid.FindAll(c => c.Beat >= a - 1e-9 && c.Beat < z);
				here.Sort((x, y) => y.Score.CompareTo(x.Score));
				int got = 0;
				foreach (Cand c in here) {
					if (got >= want || c.Score < 0.12f) break;
					if (!free(c.Beat)) continue;
					c.Picked = true;
					taken.Add(key(c.Beat));
					got++;
				}
			}
			foreach (Cand c in grid) if (c.Picked) notes.Add(new EdNote { Beat = c.Beat, Type = EdType.Hit });
			if (notes.Count == 0) return notes;

			// HOLDs: the sound carries on, without new attacks, to the next note
			double holdGap = diff <= 1 ? 2.0 : 1.5, holdBack = diff == 0 ? 1.0 : 0.5;
			int holds = 0, maxHolds = Math.Max(1, notes.Count / 8);
			for (int i = 0; i + 1 < notes.Count && holds < maxHolds; i++) {
				EdNote n = notes[i];
				double g = notes[i + 1].Beat - n.Beat;
				if (g < holdGap) continue;
				double f0 = p.MsAt(n.Beat) / FrameMs, f1 = p.MsAt(notes[i + 1].Beat - holdBack) / FrameMs;
				float at = Peak(env, f0 + 5, 5), carry = Mean(env, f0 + 10, f1), attacks = Mean(on, f0 + 10, f1);
				if (at <= 1e-6f || carry < 0.6f * at || attacks > 0.35f * top) continue;
				double len = Math.Floor((g - holdBack) * 2) / 2;
				if (len < 1) continue;
				n.Type = EdType.Hold;
				n.Length = Math.Min(4, len);
				holds++;
			}

			// a CRITICAL into each section (NORMAL and up), and on the strongest bar starts (HARD and up)
			if (diff >= 1) {
				List<double> starts = new List<double>();
				foreach (Section s in sections) starts.Add(s.Beat);
				foreach (double sb in starts) {
					EdNote n = notes.Find(q => q.Beat >= sb - 1e-6 && q.Beat < sb + 1 && q.Type == EdType.Hit);
					if (n != null) n.Type = EdType.Critical;
				}
				if (diff >= 2) {
					List<Cand> strong = grid.FindAll(c => c.Picked && Weight(c.Beat) >= 1.0);
					strong.Sort((x, y) => y.Score.CompareTo(x.Score));
					double lastCrit = double.NegativeInfinity;
					int crit = 0, maxCrit = Math.Max(1, notes.Count / 30);
					foreach (Cand c in strong) {
						if (crit >= maxCrit) break;
						EdNote n = notes.Find(q => Near(q.Beat, c.Beat));
						if (n == null || n.Type != EdType.Hit || Math.Abs(c.Beat - lastCrit) < 8) continue;
						n.Type = EdType.Critical;
						lastCrit = c.Beat;
						crit++;
					}
				}
			}

			// SLIDEs on the brightest attacks: left and right in turn, up into a bar every so often
			int slides = (int)Math.Round(notes.Count * SlideShare[diff]);
			List<EdNote> hits = notes.FindAll(q => q.Type == EdType.Hit);
			hits.Sort((x, y) => {
				Cand a = grid.Find(c => Near(c.Beat, x.Beat)), b = grid.Find(c => Near(c.Beat, y.Beat));
				return (b != null ? b.Bright : 0f).CompareTo(a != null ? a.Bright : 0f);
			});
			HashSet<EdNote> slide = new HashSet<EdNote>();
			for (int i = 0; i < hits.Count && slide.Count < slides; i++) slide.Add(hits[i]);
			bool right = rng.Next(2) == 0;
			foreach (EdNote n in notes) {
				if (!slide.Contains(n)) continue;
				n.Type = EdType.Slide;
				double inBar = n.Beat - Math.Floor(n.Beat / 4) * 4;
				if (Near(inBar, 0) && rng.NextDouble() < 0.3) n.Dir = 0f;
				else if (diff >= 2 && rng.NextDouble() < 0.2) n.Dir = right ? 45f : 315f;
				else n.Dir = right ? 90f : 270f;
				right = !right;
			}
			if (diff == 3)
				foreach (Section s in sections) {
					EdNote n = notes.Find(q => q.Beat >= s.Beat - 1e-6 && q.Beat < s.Beat + 2 && q.Type == EdType.Slide);
					if (n != null) { n.Dual = true; n.Dir = 270f; n.Dir2 = 90f; }
				}

			// AD-LIBs in the gaps (one in twenty notes, the corpus' share; one a stretch at least): half a beat clear of
			// every note and outside every hold
			for (int si = 0; si < stretchFrom.Count; si++) {
				double a = stretchFrom[si], z = Math.Min(a + 32, last);
				int inStretch = notes.FindAll(q => q.Beat >= a && q.Beat < z).Count, want = Math.Max(1, (int)Math.Round(inStretch / 20.0));
				List<Cand> spare = grid.FindAll(c => !c.Picked && c.Beat >= a && c.Beat < z && c.Score > 0.2f);
				spare.Sort((x, y) => y.Score.CompareTo(x.Score));
				int added = 0;
				foreach (Cand c in spare) {
					if (added >= want) break;
					bool clear = notes.TrueForAll(q => Math.Abs(q.Beat - c.Beat) >= 0.5 - 1e-9 && !(q.Sustained && c.Beat > q.Beat && c.Beat < q.EndBeat + 0.5));
					if (!clear) continue;
					notes.Add(new EdNote { Beat = c.Beat, Type = EdType.Hit, Adlib = true });
					added++;
				}
			}
			StageProject.SortNotes(notes);
			return notes;
		}

		// ---- derived ---------------------------------------------------------------------------------

		static readonly double[] DeriveGap = { 1.0, 0.5, 0.25, 0.125 };

		static double Priority(EdNote n)
		{
			double kind = n.Type == EdType.Critical || n.Type == EdType.DualHold ? 0.3 : n.Sustained ? 0.2 : EdType.IsSlide(n.Type) ? 0.1 : 0.0;
			return Weight(n.Beat) + kind;
		}

		/// <summary>A chart of difficulty `to` made from `src` (a harder one).</summary>
		public static List<EdNote> Derive(List<EdNote> src, int to)
		{
			to = Math.Max(0, Math.Min(3, to));
			double gap = DeriveGap[to];
			List<EdNote> order = src.FindAll(n => !n.Adlib);
			order.Sort((a, b) => { int c = Priority(b).CompareTo(Priority(a)); return c != 0 ? c : a.Beat.CompareTo(b.Beat); });
			List<EdNote> kept = new List<EdNote>();
			foreach (EdNote s in order) {
				EdNote n = Simpler(s, to);
				bool ok = true;
				foreach (EdNote k in kept) {
					if (Math.Abs(k.Beat - n.Beat) < gap - 1e-9) { ok = false; break; }
					if (k.Sustained && n.Beat > k.Beat && n.Beat < k.EndBeat + Math.Max(gap, 0.25) - 1e-9) { ok = false; break; }
					if (n.Sustained && k.Beat > n.Beat && k.Beat < n.EndBeat + Math.Max(gap, 0.25) - 1e-9) { ok = false; break; }
				}
				if (ok) kept.Add(n);
			}
			// the AD-LIBs that still fit
			foreach (EdNote s in src) {
				if (!s.Adlib) continue;
				bool clear = kept.TrueForAll(q => Math.Abs(q.Beat - s.Beat) >= 0.5 - 1e-9 && !(q.Sustained && s.Beat > q.Beat && s.Beat < q.EndBeat + 0.5));
				if (clear) kept.Add(s.Clone());
			}
			StageProject.SortNotes(kept);
			return kept;
		}

		/// <summary>A note made as simple as difficulty `to` plays it.</summary>
		static EdNote Simpler(EdNote s, int to)
		{
			EdNote n = s.Clone();
			if (to <= 2 && n.Type == EdType.Multi) n.Type = EdType.Hit;
			if (to <= 1) {
				n.Dual = false;
				if (n.Type == EdType.Scratch || n.Type == EdType.Beat) n.Type = EdType.Hold;
			}
			if (to == 0) {
				if (n.Type == EdType.SlideHold || n.Type == EdType.DualHold) n.Type = EdType.Hold;
				if (n.Type == EdType.Critical && Weight(n.Beat) < 1.0) n.Type = EdType.Hit;
				if (n.Type == EdType.Slide && Weight(n.Beat) < 0.7) n.Type = EdType.Hit;
				if (n.Sustained) n.Length = Math.Min(4, n.Length);
			}
			return n;
		}
	}
}
