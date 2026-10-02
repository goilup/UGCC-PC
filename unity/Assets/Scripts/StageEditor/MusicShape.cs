// MusicShape.cs -- the COURSE & CAMERA tab's help from the music: the song's
// sections (where its loudness changes, on the 4-bar phrase grid), a course
// laid on them (straight and gentle where it is quiet, sweeping turns where
// it is loud, a climb into each drop), and a camera that follows the course
// with a change of shot at each section.  Starting points: everything they
// make is ordinary segments and shots, edited like any other.
using System;
using System.Collections.Generic;

namespace Ugcc
{
	public static class MusicShape
	{
		public enum Style { Gentle = 0, Lively = 1, Wild = 2 }

		/// <summary>The music's loudness per bar (beat 4k to 4k + 4) from the waveform's peaks, 0..1 over the song.</summary>
		static List<KeyValuePair<double, float>> BarEnergy(StageProject p, float[] peaks, int rate)
		{
			List<KeyValuePair<double, float>> bars = new List<KeyValuePair<double, float>>();
			if (peaks == null || peaks.Length == 0) return bars;
			double lenMs = peaks.Length * 1000.0 / rate;
			for (double b = Math.Ceiling(p.BeatAt(0) / 4) * 4; p.MsAt(b + 4) <= lenMs; b += 4) {
				int k0 = (int)(p.MsAt(b) / 1000.0 * rate), k1 = (int)(p.MsAt(b + 4) / 1000.0 * rate);
				double sum = 0;
				int n = 0;
				for (int k = Math.Max(0, k0); k < k1 && k < peaks.Length; k++) { sum += peaks[k]; n++; }
				bars.Add(new KeyValuePair<double, float>(b, n > 0 ? (float)(sum / n) : 0f));
			}
			if (bars.Count == 0) return bars;
			List<float> sorted = bars.ConvertAll(x => x.Value);
			sorted.Sort();
			float lo = sorted[sorted.Count / 10], hi = sorted[sorted.Count * 9 / 10];
			if (hi - lo < 1e-4f) hi = lo + 1e-4f;
			return bars.ConvertAll(x => new KeyValuePair<double, float>(x.Key, Math.Max(0f, Math.Min(1f, (x.Value - lo) / (hi - lo)))));
		}

		/// <summary>Sections: on the 4-bar grid, where the loudness of the next four bars differs most from the last
		/// four's (at least 8 bars apart), named by how loud they are.</summary>
		public static List<Section> FindSections(StageProject p, float[] peaks, int rate)
		{
			List<KeyValuePair<double, float>> bars = BarEnergy(p, peaks, rate);
			List<Section> secs = new List<Section>();
			if (bars.Count == 0) return secs;
			int n = bars.Count;
			Func<int, int, float> mean = (a, b) => {
				float s = 0f;
				int c = 0;
				for (int i = Math.Max(0, a); i < Math.Min(n, b); i++) { s += bars[i].Value; c++; }
				return c > 0 ? s / c : 0f;
			};
			List<KeyValuePair<int, float>> cand = new List<KeyValuePair<int, float>>();
			for (int j = 4; j < n - 2; j += 4) cand.Add(new KeyValuePair<int, float>(j, Math.Abs(mean(j, j + 4) - mean(j - 4, j))));
			cand.Sort((a, b) => b.Value.CompareTo(a.Value));
			List<int> cuts = new List<int> { 0 };
			foreach (KeyValuePair<int, float> c in cand) {
				if (c.Value < 0.18f) break;
				bool far = true;
				foreach (int k in cuts) if (Math.Abs(k - c.Key) < 8) far = false;
				if (far) cuts.Add(c.Key);
			}
			cuts.Sort();
			for (int i = 0; i < cuts.Count; i++) {
				int a = cuts[i], b = i + 1 < cuts.Count ? cuts[i + 1] : n;
				secs.Add(new Section { Beat = bars[a].Key, Energy = mean(a, b) });
			}
			// names: by loudness, the loudest the chorus
			float top = 0f;
			foreach (Section s in secs) top = Math.Max(top, s.Energy);
			for (int i = 0; i < secs.Count; i++) {
				Section s = secs[i];
				if (i == 0 && s.Energy < 0.5f && secs.Count > 1) s.Name = "intro";
				else if (i == secs.Count - 1 && s.Energy < 0.45f && secs.Count > 2) s.Name = "outro";
				else if (s.Energy >= top - 0.12f && s.Energy > 0.55f) s.Name = "chorus";
				else if (s.Energy < 0.3f) s.Name = "break";
				else s.Name = "verse";
			}
			return secs;
		}

		static double Quantize(double deg, double step) { return Math.Round(deg / step) * step; }

		/// <summary>A course laid on the sections: segments from the music's start, in 2-bar steps (4 in a gentle
		/// quiet section), turning more where the music is louder and the style is wilder, steering back when it
		/// has turned far one way, and climbing into each drop.</summary>
		public static CourseModel ShapeCourse(StageProject p, List<Section> secs, Style style, int seed, double speed, double endBeat)
		{
			Random rng = new Random(seed);
			CourseModel c = new CourseModel { Speed = speed > 0 ? speed : 7 };
			double start = p.BeatAt(0), net = 0, pitch = 0;
			List<Section> s = secs.Count > 0 ? secs : new List<Section> { new Section { Beat = Math.Ceiling(start / 4) * 4, Energy = 0.5f } };
			double first = s[0].Beat;
			if (first > start + 0.5) c.Segments.Add(new Segment { Beats = first - start });
			double lead = first > start + 0.5 ? 0 : Math.Max(0, first - start);   // a sliver before the first beat: part of the first segment
			for (int i = 0; i < s.Count; i++) {
				double a = s[i].Beat, b = i + 1 < s.Count ? s[i + 1].Beat : Math.Max(a + 16, endBeat);   // the last: as far as the music goes
				float e = s[i].Energy;
				bool drop = i + 1 < s.Count && s[i + 1].Energy - e > 0.3f && style != Style.Gentle;   // the next section is a drop
				double chunk = style == Style.Gentle && e < 0.5f ? 16 : 8;
				double at = a;
				int sign = rng.Next(2) == 0 ? -1 : 1;
				bool spiralled = false;
				while (at < b - 1e-6) {
					double len = Math.Min(chunk, b - at);
					if (drop && b - at <= 8 && b - at > 4) len = b - at - 4;           // leave the last 4 beats for the climb
					if (drop && b - at <= 4 + 1e-6) {
						c.Segments.Add(new Segment { Beats = b - at, Climb = 20 });
						pitch += 20;
						at = b;
						break;
					}
					Segment g = new Segment { Beats = len };
					if (at == a && i > 0 && s[i - 1].Energy + 0.3f < e && pitch > 0) { g.Climb = -pitch; pitch = 0; }   // the drop: down again
					double pStraight = style == Style.Gentle ? 0.5 - 0.3 * e : style == Style.Lively ? 0.3 - 0.2 * e : 0.12;
					if (style == Style.Wild && !spiralled && at == a && e > 0.7f && len >= 8 && rng.NextDouble() < 0.5) {
						g.Beats = Math.Min(16, b - at);
						g.Turn = 360 * sign;
						g.Climb += 10;
						pitch += 10;
						spiralled = true;
					} else if (rng.NextDouble() >= pStraight) {
						double mag = style == Style.Gentle ? 20 + 40 * e : style == Style.Lively ? 30 + 90 * e : 45 + 135 * e;
						mag = Math.Max(15, Quantize(mag * (0.7 + 0.6 * rng.NextDouble()), 15));
						if (Math.Abs(net + sign * mag) > 150) sign = -sign;                // steer back before it curls round
						g.Turn = sign * mag;
						net += g.Turn;
						sign = -sign;                                                    // the next one the other way, mostly
						if (rng.NextDouble() < 0.25) sign = -sign;
					}
					if (style == Style.Wild && e > 0.6f && g.Climb == 0 && rng.NextDouble() < 0.25) {
						g.Climb = pitch > 0 ? -pitch : 15 + 15 * rng.Next(2);
						pitch += g.Climb;
					}

					if (lead > 0) { g.Beats += lead; lead = 0; }                      // (the sliver; it does not move the beats after)
					c.Segments.Add(g);
					at += g.Beats - (c.Segments.Count == 1 && first > start ? first - start : 0);
				}
				// level out at the end of a section that climbed, unless the next one is the drop
				if (pitch != 0 && !drop) {
					if (c.Segments.Count > 0) c.Segments[c.Segments.Count - 1].Climb -= pitch;
					pitch = 0;
				}
			}
			if (pitch != 0) c.Segments.Add(new Segment { Beats = 4, Climb = -pitch });
			return c;
		}

		/// <summary>A camera for the sections: a follow shot from the start, a change of shot at each section
		/// (closer where it is quiet, higher or wider where it is loud, a spin into a wild drop), a turn to the
		/// side halfway through a long loud section; each change blends over two beats.</summary>
		public static CameraModel AutoCamera(StageProject p, List<Section> secs, Style style)
		{
			CameraModel c = new CameraModel();
			double begin = Math.Min(0, Math.Floor(p.BeatAt(0)));
			if (secs.Count == 0) { c.Shots.Add(new Shot { Beat = begin, Kind = "follow" }); return c; }
			bool side = false;
			for (int i = 0; i < secs.Count; i++) {
				Section s = secs[i];
				double a = s.Beat, b = i + 1 < secs.Count ? secs[i + 1].Beat : a + 32;
				string kind = s.Energy < 0.35f ? "follow" : s.Energy < 0.7f ? (style == Style.Gentle ? "follow" : "near") : (style == Style.Gentle ? "far" : "high");
				bool spin = style == Style.Wild && s.Energy >= 0.7f && i > 0 && secs[i - 1].Energy + 0.3f < s.Energy;
				if (i == 0) Add(c, new Shot { Beat = Math.Min(begin, a), Kind = s.Energy < 0.4f ? "far" : kind });   // the first shot from the very start
				else if (spin) {
					Add(c, new Shot { Beat = a, Kind = "spin", Blend = 0 });
					Add(c, new Shot { Beat = a + 4, Kind = kind, Blend = 2 });
				} else Add(c, new Shot { Beat = a, Kind = kind, Blend = 2 });
				if (style != Style.Gentle && s.Energy >= 0.5f && b - a >= 32) {
					Add(c, new Shot { Beat = a + Math.Floor((b - a) / 8) * 4, Kind = side ? "side_left" : "side_right", Blend = 2 });
					Add(c, new Shot { Beat = a + Math.Floor((b - a) / 8) * 4 + 8, Kind = kind, Blend = 2 });
					side = !side;
				}
			}
			return c;
		}

		static void Add(CameraModel c, Shot s)
		{
			if (c.Shots.Count > 0 && s.Beat <= c.Shots[c.Shots.Count - 1].Beat + 1e-6) c.Shots.RemoveAt(c.Shots.Count - 1);
			c.Shots.Add(s);
		}
	}
}
