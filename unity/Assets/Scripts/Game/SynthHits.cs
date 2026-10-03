// SynthHits.cs -- the skin's hit sounds.  The built-in skin's are
// synthesized here (sines, sweeps and noise), so free to ship, and modelled on
// the arcade's: its hit tracks double the marks like a drum part -- measured
// on Play merrily EXTRA's (bgm_b-001_Playmerrily_x_SHOT.wav): a kick-like
// thump for a HIT (body 60..95 Hz, -20 dB after ~220 ms), a deeper tom /
// snare for a CRITICAL (185..235 Hz), a tom for a DUAL SLIDE (~230 Hz), a
// quiet high tick for a SLIDE (~4.4 kHz, ~22 dB under a hit).  A skin can
// replace any of them with a WAV (sounds/<name>.wav, Skin.cs).
// As in the arcade, a chart's sounds are rendered into one track that plays
// with the music, muted by a miss until the next hit (HitSounds); an
// AD-LIB's sound is a one-shot, heard only when it is hit.
using System;
using System.IO;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public static class SynthHits
	{
		public enum Voice { Hit, Critical, Slide, DualSlide, Adlib, Beat, Hold, SlideHold, DualHold, Scratch, Count }

		/// <summary>The skin's file of each voice: sounds/<name>.wav (the last four loop over a run).</summary>
		public static readonly string[] FileNames = { "hit", "critical", "slide", "dual_slide", "adlib", "beat", "hold", "slide_hold", "dual_hold", "scratch" };

		const float LoopSeconds = 2f;               // the runs' voices: 2 s, every partial a whole number of cycles
		static float[][] voices;
		static int voiceRate;

		/// <summary>After a skin change: the voices are made again on the next use.</summary>
		public static void Reset() { voices = null; packVoices = null; packFor = null; taps = null; }

		/// <summary>A voice at `rate`: the skin's WAV when it has one, else the synthesized one.</summary>
		public static float[] Get(Voice v, int rate)
		{
			if (voices == null || voiceRate != rate) {
				voiceRate = rate;
				voices = new float[(int)Voice.Count][];
				for (int i = 0; i < (int)Voice.Count; i++) {
					float[] s = Skin.Current.Sound("sounds/" + FileNames[i] + ".wav", rate);
					if (s != null) {
						float g = Theme.SoundVolume;
						if (g != 1f) for (int k = 0; k < s.Length; k++) s[k] *= g;
					}
					voices[i] = s ?? Synth((Voice)i, rate);
				}
			}
			return voices[(int)v];
		}

		// a sound pack's voices (SoundPacks.cs): its WAV, else UGCC's built-in one
		static SoundPack packFor;
		static int packRate;
		static float[][] packVoices;

		/// <summary>A voice at `rate` from `pack` (null: the skin's, Get above).</summary>
		public static float[] Get(Voice v, int rate, SoundPack pack)
		{
			if (pack == null) return Get(v, rate);
			if (packFor != pack || packRate != rate || packVoices == null) {
				packFor = pack;
				packRate = rate;
				packVoices = new float[(int)Voice.Count][];
				for (int i = 0; i < (int)Voice.Count; i++) packVoices[i] = pack.Sound(FileNames[i] + ".wav", rate) ?? Synth((Voice)i, rate);
			}
			return packVoices[(int)v];
		}

		static float[][] taps;
		static int tapRate;

		/// <summary>A free tap's sound (a press that hits no mark) at `rate`: the skin's sounds/tap_left.wav or
		/// tap_right.wav, else UGCC's own (Tap).</summary>
		public static float[] SkinTap(int rate, bool right)
		{
			if (taps == null || tapRate != rate) {
				tapRate = rate;
				taps = new float[2][];
				for (int k = 0; k < 2; k++) {
					float[] s = Skin.Current.Sound(k == 1 ? "sounds/tap_right.wav" : "sounds/tap_left.wav", rate);
					if (s != null) {
						float g = Theme.SoundVolume;
						if (g != 1f) for (int i = 0; i < s.Length; i++) s[i] *= g;
					}
					taps[k] = s ?? Tap(rate, k == 1);
				}
			}
			return taps[right ? 1 : 0];
		}

		/// <summary>UGCC's free taps (a press that hits no mark), modelled on the arcade's (GC4MAX's Ver.3 Set,
		/// measured: full-level hits of 0.2 to 0.3 s, the right a knock about 1.1 kHz, the left a bright tick about
		/// 7 kHz) -- loud and short enough to keep time with between the marks.</summary>
		public static float[] Tap(int rate, bool right)
		{
			noiseState = right ? 0x7a11u : 0x7a12u;
			float[] o = new float[(int)((right ? 0.3f : 0.25f) * rate)];
			double p1 = 0, p2 = 0;
			float prev = 0f, prevHp = 0f;
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate;
				float n = Noise(), hp = n - prev;
				prev = n;
				if (right) {
					// a knock: ~1.3 kHz falling to 1 kHz, a 2.3 kHz overtone, a short burst of noise
					p1 += 2 * Math.PI * (1000f + 300f * Mathf.Exp(-t / 0.02f)) / rate;
					p2 += 2 * Math.PI * 2300f / rate;
					o[i] = (float)Math.Sin(p1) * Mathf.Exp(-t / 0.065f) * 0.6f + (float)Math.Sin(p2) * Mathf.Exp(-t / 0.022f) * 0.2f
					     + hp * Mathf.Exp(-t / 0.008f) * 0.2f;
				} else {
					// a bright tick: noise high-passed twice, a 6.8 kHz ping, a click at the start
					float h2 = hp - prevHp;
					prevHp = hp;
					p1 += 2 * Math.PI * 6800f / rate;
					o[i] = h2 * Mathf.Exp(-t / 0.03f) * 0.2f + (float)Math.Sin(p1) * Mathf.Exp(-t / 0.05f) * 0.35f + hp * Mathf.Exp(-t / 0.004f) * 0.15f;
				}
			}
			return o;
		}

		/// <summary>The built-in (synthesized) voices and free taps as WAVs, a skin's or a sound pack's starting point.</summary>
		public static void Export(string dir)
		{
			Directory.CreateDirectory(dir);
			const int rate = 48000;
			for (int i = 0; i < (int)Voice.Count; i++) Wav.Write(Path.Combine(dir, FileNames[i] + ".wav"), Synth((Voice)i, rate), rate);
			Wav.Write(Path.Combine(dir, "tap_left.wav"), Tap(rate, false), rate);
			Wav.Write(Path.Combine(dir, "tap_right.wav"), Tap(rate, true), rate);
		}

		// ---- the synthesized voices ---------------------------------------------------------------------

		static uint noiseState;
		static float Noise() { unchecked { noiseState = noiseState * 1664525u + 1013904223u; } return (noiseState >> 8) / 8388608f - 1f; }

		static float[] Synth(Voice v, int rate)
		{
			noiseState = 0x12345678u + (uint)v;         // the same sound every time it is made
			switch (v) {
			case Voice.Hit: return Kick(rate, 1f);
			case Voice.Critical: return Critical(rate);
			case Voice.Slide: return Tick(rate, 1f);
			case Voice.DualSlide: return Tom(rate);
			case Voice.Adlib: return Bell(rate);
			case Voice.Beat: return Tick(rate, 3f);     // a run's tick: the slide's, louder
			// the runs: a steady hiss with no pitch, so it sits under any song (the Wai Wai Party hold's is
			// band-limited noise, ~0.5..6 kHz, as flat as noise: no tone to clash with the music)
			case Voice.Hold: return Hiss(rate, 700f, 5000f, 0.045f);
			case Voice.SlideHold: return Hiss(rate, 1000f, 7000f, 0.04f);
			case Voice.DualHold: return Hiss(rate, 450f, 4000f, 0.05f);
			default: return ScratchLoop(rate);
			}
		}

		/// <summary>A thump: a sine falling from ~160 Hz to 52 Hz, a knock and a click on top.</summary>
		static float[] Kick(int rate, float g)
		{
			float[] o = new float[(int)(0.36f * rate)];
			double ph = 0;
			float hp = 0f, prev = 0f;
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate;
				float f = 52f + 110f * Mathf.Exp(-t / 0.018f);
				ph += 2 * Math.PI * f / rate;
				float body = (float)Math.Sin(ph) * Mathf.Exp(-t / 0.12f)
				           + Mathf.Sin(2f * Mathf.PI * 380f * t) * Mathf.Exp(-t / 0.02f) * 0.3f;     // the knock: the arcade's is brighter than a bare sine
				float n = Noise();
				hp = n - prev; prev = n;                                   // a crude high-pass: the click's edge
				float click = hp * Mathf.Exp(-t / 0.003f) * 0.45f;
				o[i] = g * 0.85f * (body + click);
			}
			return o;
		}

		/// <summary>A deeper hit for a critical: some thump, a 190 Hz tom and a snare's rattle.</summary>
		static float[] Critical(int rate)
		{
			float[] k = Kick(rate, 0.45f);
			float[] o = new float[(int)(0.4f * rate)];
			double p1 = 0, p2 = 0;
			float lp = 0f;
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate;
				p1 += 2 * Math.PI * (190f + 50f * Mathf.Exp(-t / 0.03f)) / rate;
				p2 += 2 * Math.PI * 330f / rate;
				float tom = (float)Math.Sin(p1) * Mathf.Exp(-t / 0.12f) * 0.75f + (float)Math.Sin(p2) * Mathf.Exp(-t / 0.05f) * 0.18f;
				float n = Noise();
				lp += 0.35f * (n - lp);                                    // takes the fizz off the rattle
				float snare = (n - lp) * Mathf.Exp(-t / 0.09f) * 0.6f;
				o[i] = (i < k.Length ? k[i] : 0f) + tom + snare;
			}
			return o;
		}

		/// <summary>A slide's quiet high tick: bright noise and a 4.4 kHz ping.</summary>
		static float[] Tick(int rate, float g)
		{
			float[] o = new float[(int)(0.3f * rate)];
			double p = 0;
			float prev = 0f;
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate;
				float n = Noise(), hp = n - prev;
				prev = n;
				p += 2 * Math.PI * (4400f - 600f * Mathf.Min(1f, t / 0.1f)) / rate;
				// quiet, as the arcade's (about -22 dB under a hit), ringing a little longer
				o[i] = g * (hp * Mathf.Exp(-t / 0.05f) * 0.08f + (float)Math.Sin(p) * Mathf.Exp(-t / 0.07f) * 0.05f);
			}
			return o;
		}

		/// <summary>A dual slide's tom: ~230 Hz falling, with some brightness.</summary>
		static float[] Tom(int rate)
		{
			float[] tick = Tick(rate, 0.6f);
			float[] o = new float[(int)(0.32f * rate)];
			double p = 0;
			float prev = 0f;
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate;
				p += 2 * Math.PI * (230f + 90f * Mathf.Exp(-t / 0.04f)) / rate;
				float n = Noise(), hp = n - prev;
				prev = n;
				o[i] = (float)Math.Sin(p) * Mathf.Exp(-t / 0.13f) * 0.75f + hp * Mathf.Exp(-t / 0.06f) * 0.18f + (i < tick.Length ? tick[i] : 0f);
			}
			return o;
		}

		/// <summary>An ad-lib's bell: three partials, the highest dying first.</summary>
		static float[] Bell(int rate)
		{
			float[] o = new float[(int)(0.45f * rate)];
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate;
				float a = Mathf.Min(1f, t / 0.002f);
				o[i] = a * 0.3f * (Mathf.Sin(2f * Mathf.PI * 2217f * t) * Mathf.Exp(-t / 0.16f)
				                   + 0.55f * Mathf.Sin(2f * Mathf.PI * 3326f * t) * Mathf.Exp(-t / 0.08f)
				                   + 0.3f * Mathf.Sin(2f * Mathf.PI * 4434f * t) * Mathf.Exp(-t / 0.045f));
			}
			return o;
		}

		/// <summary>A hold's voice (a loop): white noise through two high-passes at `lo` and two low-passes at
		/// `hi` (Hz), at `rms`.  The filters run round the buffer twice, so its end meets its start.</summary>
		static float[] Hiss(int rate, float lo, float hi, float rms)
		{
			float[] o = new float[(int)(LoopSeconds * rate)];
			for (int i = 0; i < o.Length; i++) o[i] = Noise();
			Biquad[] f = { Biquad.HighPass(lo, rate), Biquad.HighPass(lo, rate), Biquad.LowPass(hi, rate), Biquad.LowPass(hi, rate) };
			float[] y = new float[o.Length];
			for (int pass = 0; pass < 2; pass++)
				for (int i = 0; i < o.Length; i++) {
					float v = o[i];
					for (int k = 0; k < f.Length; k++) v = f[k].Step(v);
					y[i] = v;
				}
			double sum = 0;
			for (int i = 0; i < y.Length; i++) sum += y[i] * y[i];
			float g = rms / Mathf.Max(1e-6f, (float)Math.Sqrt(sum / y.Length));
			for (int i = 0; i < y.Length; i++) y[i] *= g;
			return y;
		}

		/// <summary>A second-order filter (RBJ's cookbook, Q = 0.707).</summary>
		sealed class Biquad
		{
			float b0, b1, b2, a1, a2, x1, x2, y1, y2;

			public static Biquad LowPass(float f, int rate) { return Make(f, rate, false); }
			public static Biquad HighPass(float f, int rate) { return Make(f, rate, true); }

			static Biquad Make(float f, int rate, bool high)
			{
				double w = 2 * Math.PI * f / rate, cs = Math.Cos(w), al = Math.Sin(w) / (2 * 0.7071), a0 = 1 + al;
				double m1 = high ? -(1 + cs) : 1 - cs, m0 = high ? (1 + cs) / 2 : (1 - cs) / 2;
				return new Biquad { b0 = (float)(m0 / a0), b1 = (float)(m1 / a0), b2 = (float)(m0 / a0), a1 = (float)(-2 * cs / a0), a2 = (float)((1 - al) / a0) };
			}

			public float Step(float x)
			{
				float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
				x2 = x1; x1 = x; y2 = y1; y1 = y;
				return y;
			}
		}

		/// <summary>A scratch's voice (a loop): bright noise swelling 16 times a second.</summary>
		static float[] ScratchLoop(int rate)
		{
			float[] o = new float[(int)(LoopSeconds * rate)];
			float prev = 0f;
			for (int i = 0; i < o.Length; i++) {
				float t = i / (float)rate, ph = (t * 16f) % 1f;
				float n = Noise(), hp = n - prev;
				prev = n;
				o[i] = hp * 0.2f * Mathf.Sin(Mathf.PI * ph);
			}
			return o;
		}

		// ---- a chart's track ------------------------------------------------------------------------

		/// <summary>The hit track of a chart: each mark's sound at its time (AD-LIBs left out: theirs
		/// is a one-shot), sustained marks with their voice looped over the run; `bpmAt` for the beat;
		/// the voices the skin's, or `pack`'s.</summary>
		public static AudioClip RenderTrack(Note[] notes, Note[] duals, int endMs, int rate, Func<int, int> bpmAt, SoundPack pack = null)
		{
			int len = Math.Max(rate, (int)((endMs + 2000L) * rate / 1000));
			float[] buf = new float[len];
			Func<Voice, float[]> V = v => Get(v, rate, pack);
			foreach (Note n in notes) {
				if (n.IsAdlib) continue;
				int at = (int)((long)n.TimeMs * rate / 1000);
				bool dual = n.Dual >= 0 && duals != null && n.Dual < duals.Length;
				switch (n.Type) {
				case NoteType.Hit: case NoteType.Multi: case 7: case 8: Mix(buf, at, V(Voice.Hit), 1f); break;
				case NoteType.Critical: Mix(buf, at, V(Voice.Critical), 1f); break;
				case NoteType.Slide: Mix(buf, at, V(dual ? Voice.DualSlide : Voice.Slide), 1f); break;
				case NoteType.Hold: Mix(buf, at, V(Voice.Hit), 1f); Loop(buf, n, rate, V(Voice.Hold)); break;
				case NoteType.DualHold: Mix(buf, at, V(Voice.Critical), 1f); Loop(buf, n, rate, V(Voice.DualHold)); break;
				case NoteType.SlideHold: Mix(buf, at, V(Voice.Slide), 1f); Loop(buf, n, rate, V(Voice.SlideHold)); break;
				case NoteType.Scratch: Mix(buf, at, V(Voice.Hit), 1f); Loop(buf, n, rate, V(Voice.Scratch)); break;
				case NoteType.Beat: Mix(buf, at, V(Voice.Hit), 1f); Beats(buf, n, rate, bpmAt, V(Voice.Beat)); break;
				}
			}
			// a soft limit, so dense passages do not clip
			for (int i = 0; i < buf.Length; i++) {
				float x = buf[i];
				buf[i] = x / (1f + Mathf.Abs(x) * 0.6f);
			}
			AudioClip c = AudioClip.Create("UGCC hit track", buf.Length, 1, rate, false);
			c.SetData(buf, 0);
			return c;
		}

		static void Mix(float[] buf, int at, float[] v, float g)
		{
			for (int i = 0; i < v.Length; i++) {
				int j = at + i;
				if (j < 0) continue;
				if (j >= buf.Length) break;
				buf[j] += v[i] * g;
			}
		}

		/// <summary>A run's voice: `loop` repeated from the run's start to its end, faded in over
		/// 30 ms and out over 120 ms after the end.</summary>
		static void Loop(float[] buf, Note n, int rate, float[] loop)
		{
			if (loop == null || loop.Length == 0) return;
			int a = (int)((long)n.TimeMs * rate / 1000), b = (int)((long)n.EndMs * rate / 1000);
			if (b <= a) return;
			int rel = (int)(0.12f * rate), fin = (int)(0.03f * rate);
			for (int j = a; j < b + rel && j < buf.Length; j++) {
				if (j < 0) continue;
				int k = j - a;
				float env = Mathf.Min(1f, k / (float)fin) * (j < b ? 1f : 1f - (j - b) / (float)rel);
				buf[j] += env * loop[k % loop.Length];
			}
		}

		/// <summary>A beat's voice: a tick on every quarter beat of the run.</summary>
		static void Beats(float[] buf, Note n, int rate, Func<int, int> bpmAt, float[] tick)
		{
			float beatMs = 60000f / Math.Max(1, bpmAt(n.TimeMs));
			for (float t = n.TimeMs + beatMs * 0.25f; t < n.EndMs; t += beatMs * 0.25f)
				Mix(buf, (int)((long)t * rate / 1000), tick, 1f);
		}
	}
}
