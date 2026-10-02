// BeatDetect.cs -- the Song tab's "Find the tempo": the music's tempo (a whole
// BPM, the games' format) and where its first downbeat is.
//
// The music is mixed to mono and decimated to ~11 kHz; an onset curve at 100
// frames a second is the spectral flux (the rise of each frequency's log
// magnitude, frame to frame) less its local mean.  Every whole BPM from 60 to
// 240 is scored by a comb along that curve at its best phase, weighted toward
// the games' common tempos so that half and double tempo do not win on a
// tie; the downbeat is the phase of the four that sums the most onset.  The
// author checks it against the metronome and nudges it -- this is a start.
using System;

namespace Ugcc
{
	public static class BeatDetect
	{
		public struct Result
		{
			public int Bpm;
			public double OffsetMs;     // the first downbeat (beat 0) in the music
			public float Confidence;    // the winner's score over the runner-up's (1 = a tie)
		}

		const int FrameRate = 100;      // onset frames a second

		public static Result Find(float[] mono, int rate)
		{
			Result r = new Result { Bpm = 120, OffsetMs = 0, Confidence = 0 };
			if (mono == null || rate <= 0 || mono.Length < rate * 4) return r;
			int sr;
			float[] x = Decimate(mono, rate, out sr);
			float[] low;
			float[] onset = Onsets(x, sr, out low);
			if (onset.Length < FrameRate * 3) return r;

			double best = -1, second = -1;
			int bestBpm = 120;
			double bestPhase = 0;
			for (int bpm = 60; bpm <= 240; bpm++) {
				double period = FrameRate * 60.0 / bpm, phase;
				double s = Comb(onset, period, out phase) * Prior(bpm);
				if (s > best) { second = best; best = s; bestBpm = bpm; bestPhase = phase; }
				else if (s > second && Math.Abs(bpm - bestBpm) > 2) second = s;
			}
			double per = FrameRate * 60.0 / bestBpm;
			// where the beats fall, to the millisecond: the attacks near each beat of the grid
			double phaseMs = Refine(x, sr, bestPhase * 1000.0 / FrameRate, 60000.0 / bestBpm);
			// beat 1 of the bar: the beat whose low end (kick, bass) is strongest over the song -- the
			// snare's backbeat is louder across the spectrum, so the whole flux would pick 2 or 4; when no
			// beat stands out, the first beat of the music
			double[] sums = new double[4];
			for (int k = 0; k < 4; k++)
				for (double t = bestPhase + k * per; t < low.Length; t += 4 * per) sums[k] += At(low, t);
			int down = 0;
			for (int k = 1; k < 4; k++) if (sums[k] > sums[down]) down = k;
			double rest = 0;
			for (int k = 0; k < 4; k++) if (k != down) rest = Math.Max(rest, sums[k]);
			if (sums[down] < rest * 1.15) down = 0;
			double beatMs = 60000.0 / bestBpm, first = phaseMs + down * beatMs;
			first -= Math.Floor(first / (4 * beatMs)) * 4 * beatMs;      // the earliest such beat in the music
			if (down == 0) first -= Math.Floor(first / beatMs) * beatMs;
			r.Bpm = bestBpm;
			r.OffsetMs = first;
			r.Confidence = second > 0 ? (float)(best / second) : 1f;
			return r;
		}

		/// <summary>The music mixed down to ~11 kHz by averaging.</summary>
		static float[] Decimate(float[] mono, int rate, out int sr)
		{
			int dec = Math.Max(1, rate / 11025);
			int n = mono.Length / dec;
			sr = rate / dec;
			float[] x = new float[n];
			for (int i = 0; i < n; i++) {
				float s = 0f;
				for (int k = 0; k < dec; k++) s += mono[i * dec + k];
				x[i] = s / dec;
			}
			return x;
		}

		/// <summary>The music's onset curve, 100 frames a second (frame f is the time f / 100 s), and the same of its
		/// low end (under 200 Hz): the attacks the auto-chart puts notes on (ChartHelp).</summary>
		public static float[] OnsetCurve(float[] mono, int rate, out float[] low)
		{
			low = new float[0];
			if (mono == null || rate <= 0 || mono.Length < rate) return new float[0];
			int sr;
			return Onsets(Decimate(mono, rate, out sr), sr, out low);
		}

		/// <summary>Tempos near the games' own (100 to 200) a little ahead of their halves and doubles.</summary>
		static double Prior(int bpm)
		{
			double o = Math.Log(bpm / 150.0, 2.0);
			return Math.Exp(-0.5 * (o / 0.8) * (o / 0.8));
		}

		static float At(float[] a, double t)
		{
			int i = (int)t;
			if (i < 0 || i + 1 >= a.Length) return 0f;
			float f = (float)(t - i);
			return a[i] * (1f - f) + a[i + 1] * f;
		}

		/// <summary>The mean onset on a comb of `period` frames at its best phase (in 1/4 frame steps).</summary>
		static double Comb(float[] o, double period, out double bestPhase)
		{
			double best = -1;
			bestPhase = 0;
			for (double ph = 0; ph < period; ph += 0.25) {
				double sum = 0;
				int c = 0;
				for (double t = ph; t < o.Length - 1; t += period) { sum += At(o, t); c++; }
				if (c > 0 && sum / c > best) { best = sum / c; bestPhase = ph; }
			}
			return best;
		}

		/// <summary>The grid's phase (ms) moved onto the music's attacks: around each beat of the grid, where a 4 ms
		/// energy envelope rises fastest; the median of those shifts.</summary>
		static double Refine(float[] x, int sr, double phaseMs, double beatMs)
		{
			int hop = Math.Max(1, sr / 1000), win = Math.Max(2, sr / 250);
			int n = (x.Length - win) / hop;
			if (n <= 0) return phaseMs;
			float[] env = new float[n];
			for (int i = 0; i < n; i++) {
				double e = 0;
				for (int k = 0; k < win; k++) { float v = x[i * hop + k]; e += v * v; }
				env[i] = (float)Math.Sqrt(e / win);
			}
			System.Collections.Generic.List<double> shifts = new System.Collections.Generic.List<double>();
			double msPer = hop * 1000.0 / sr, winMs = win * 1000.0 / sr;
			int reach = (int)(45 / msPer);
			for (double tb = phaseMs; tb / msPer < n - reach - 1; tb += beatMs) {
				int c = (int)Math.Round(tb / msPer), best = -1;
				float rise = 0f, top = 0f;
				for (int t = Math.Max(1, c - reach); t <= Math.Min(n - 1, c + reach); t++) {
					float d = env[t] - env[t - 1];
					if (d > rise) { rise = d; best = t; }
					if (env[t] > top) top = env[t];
				}
				// a clear attack only; it is at the end of the window whose energy rose (the window starts at index t)
				if (best > 0 && rise > 0.15f * top) shifts.Add(best * msPer + winMs - tb);
			}
			if (shifts.Count < 8) return phaseMs;
			shifts.Sort();
			return phaseMs + shifts[shifts.Count / 2];
		}

		/// <summary>The onset curve: spectral flux of 512-sample frames, one every 1/100 s, less its local mean;
		/// `low` the same of the bins under 200 Hz.</summary>
		static float[] Onsets(float[] x, int sr, out float[] low)
		{
			const int N = 512;
			double hop = sr / (double)FrameRate;
			int frames = (int)((x.Length - N) / hop);
			low = new float[0];
			if (frames <= 0) return new float[0];
			float[] win = new float[N];
			for (int i = 0; i < N; i++) win[i] = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * i / N);
			float[] re = new float[N], im = new float[N], prev = new float[N / 2], mag = new float[N / 2];
			float[] flux = new float[frames], lowFlux = new float[frames];
			int lowBins = Math.Max(2, (int)(200.0 * N / sr));
			for (int f = 0; f < frames; f++) {
				int at = (int)(f * hop);
				for (int i = 0; i < N; i++) { re[i] = x[at + i] * win[i]; im[i] = 0f; }
				Fft(re, im);
				float sum = 0f, lsum = 0f;
				for (int k = 1; k < N / 2; k++) {
					mag[k] = (float)Math.Log(1.0 + 100.0 * Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
					float d = mag[k] - prev[k];
					if (d > 0) { sum += d; if (k <= lowBins) lsum += d; }
				}
				flux[f] = f > 0 ? sum : 0f;
				lowFlux[f] = f > 0 ? lsum : 0f;
				Array.Copy(mag, prev, mag.Length);
			}
			// less the mean over half a second either side; the frame's time is its window's middle
			float[] o = new float[frames];
			int w = FrameRate / 2;
			double acc = 0;
			int lo = 0, hi = 0;
			for (int f = 0; f < frames; f++) {
				while (hi < frames && hi <= f + w) acc += flux[hi++];
				while (lo < f - w) acc -= flux[lo++];
				float m = (float)(acc / (hi - lo));
				o[f] = Math.Max(0f, flux[f] - m);
			}
			// shift by half a window so frame f is the time f / 100 s
			int shift = (int)Math.Round(N * 0.5 / hop);
			float[] s = new float[frames + shift];
			Array.Copy(o, 0, s, shift, frames);
			low = new float[frames + shift];
			Array.Copy(lowFlux, 0, low, shift, frames);
			return s;
		}

		/// <summary>In-place radix-2 FFT (length a power of two).</summary>
		static void Fft(float[] re, float[] im)
		{
			int n = re.Length;
			for (int i = 1, j = 0; i < n; i++) {
				int bit = n >> 1;
				for (; (j & bit) != 0; bit >>= 1) j ^= bit;
				j ^= bit;
				if (i < j) {
					float t = re[i]; re[i] = re[j]; re[j] = t;
					t = im[i]; im[i] = im[j]; im[j] = t;
				}
			}
			for (int len = 2; len <= n; len <<= 1) {
				double ang = -2 * Math.PI / len;
				float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
				for (int i = 0; i < n; i += len) {
					float cr = 1f, ci = 0f;
					for (int k = 0; k < len / 2; k++) {
						int a = i + k, b = i + k + len / 2;
						float tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
						re[b] = re[a] - tr; im[b] = im[a] - ti;
						re[a] += tr; im[a] += ti;
						float nr = cr * wr - ci * wi;
						ci = cr * wi + ci * wr;
						cr = nr;
					}
				}
			}
		}
	}
}
