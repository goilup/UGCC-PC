// Calibration.cs -- the timing calibration screen: a click on every beat at
// 120 BPM, played and timed exactly as a song is (SongClock on the mixer,
// PlayInput's timestamped presses), and the player taps a hit button with
// it.  The presses' mean distance from the beats (the first four left out as
// a lead-in, strays past 150 ms ignored) is how late this set-up judges them,
// and its negative is the judge offset that centres them.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using CoreInput = Ugcc.Core.Input;

namespace Ugcc
{
	public sealed class Calibration : IDisposable
	{
		const double Beat = 0.5;               // 120 BPM
		const int Beats = 36, LeadIn = 4;
		const double Lead = 1.0;

		readonly AudioSource src;
		readonly AudioClip clip;
		readonly SongClock clock = new SongClock();
		readonly PlayInput input;
		readonly List<double> deltas = new List<double>();
		bool prev0, prev1;
		double lastDelta = double.NaN, lastAt = double.NaN;
		public bool Done;

		public Calibration(GameObject host, PlayInput inp, Settings st)
		{
			input = inp;
			src = host.AddComponent<AudioSource>();
			src.playOnAwake = false;
			src.volume = st.hitVolume;
			int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
			int len = (int)((Beats + 1) * Beat * rate);
			float[] pcm = new float[len];
			for (int b = 0; b < Beats; b++) {
				int at = (int)(b * Beat * rate);
				float f = b % 4 == 0 ? 1760f : 1320f;                        // the bar's first beat higher
				for (int i = 0; i < rate / 40 && at + i < len; i++) {       // a 25 ms click, decaying
					float env = Mathf.Exp(-i / (rate * 0.006f));
					pcm[at + i] = 0.6f * env * Mathf.Sin(2f * Mathf.PI * f * i / rate);
				}
			}
			clip = AudioClip.Create("calibration", len, 1, rate, false);
			clip.SetData(pcm, 0);
			src.clip = clip;
			clock.LatencySeconds = SongClock.DeviceLatency() + st.audioOffsetMs / 1000.0;
			clock.Begin(src, Lead);
			input.Enable();
		}

		public double NowSeconds { get { return clock.Now(); } }
		public int Taps { get { return deltas.Count; } }
		public double LastDeltaMs { get { return lastDelta; } }
		public double LastAt { get { return lastAt; } }

		/// <summary>The mean of the taps so far, in ms (+ = late); NaN before any.</summary>
		public double MeanMs
		{
			get {
				if (deltas.Count == 0) return double.NaN;
				double s = 0;
				foreach (double d in deltas) s += d;
				return s / deltas.Count;
			}
		}

		public double SpreadMs
		{
			get {
				if (deltas.Count < 2) return double.NaN;
				double m = MeanMs, s = 0;
				foreach (double d in deltas) s += (d - m) * (d - m);
				return Math.Sqrt(s / (deltas.Count - 1));
			}
		}

		public void Update()
		{
			if (Done) return;
			clock.Sample();
			input.SyncTimebase();
			foreach (PlayInput.Change ch in input.Changes) {
				bool p0 = ch.State.Held0 != 0, p1 = ch.State.Held1 != 0;
				if ((p0 && !prev0) || (p1 && !prev1)) Tap(clock.SongSecondsAt(ch.Real));
				prev0 = p0;
				prev1 = p1;
			}
			input.Changes.Clear();
			if (clock.Now() > Beats * Beat + 0.3) Done = true;
		}

		void Tap(double t)
		{
			int b = (int)Math.Round(t / Beat);
			if (b < LeadIn || b >= Beats) return;
			double d = (t - b * Beat) * 1000.0;
			lastDelta = d;
			lastAt = clock.Now();
			if (Math.Abs(d) <= 150.0) deltas.Add(d);
		}

		/// <summary>The beat's number and how far into it (0..1) the clock is.</summary>
		public int BeatAt(out float frac)
		{
			double t = clock.Now() / Beat;
			int b = (int)Math.Floor(t);
			frac = (float)(t - b);
			return b;
		}

		public int TotalBeats { get { return Beats; } }

		public void Dispose()
		{
			input.Disable();
			src.Stop();
			src.clip = null;
			UnityEngine.Object.Destroy(clip);
			UnityEngine.Object.Destroy(src);
		}
	}
}
