// SongClock.cs -- the song's time, from the audio device (docs/PLAN.md 2).
//
// AudioSettings.dspTime is the mixer's position; it only moves when the audio
// thread takes a buffer (every 5-20 ms), so on its own it would make the play
// field stutter at a high frame rate.  The clock is the high-resolution timer
// (Time.realtimeSinceStartupAsDouble) plus an offset measured against
// dspTime:
//   * the reported dspTime can only lag the true mixer position (it is stale
//     between updates), so dspTime - realtime is largest -- and right -- when
//     sampled just after an update: the offset is the upper envelope of those
//     samples over the last second, independent of the frame rate;
//   * while the song plays the offset may only slew (a few ms per second) --
//     enough to follow the audio device's drift from the timer -- so the
//     clock never jumps, and it never runs backwards.
// The same mapping turns an input event's timestamp into song time, so a
// press is judged at the instant it happened, not at the frame that saw it.
using System;
using UnityEngine;

namespace Ugcc
{
	public sealed class SongClock
	{
		const double Window = 0.5;         // envelope buckets (s); the estimate is the max of the last two
		const double SlewPerSecond = 0.004; // how fast the offset may follow once the song runs

		public double StartDsp { get; private set; }
		public double LatencySeconds;       // output latency + the user's audio offset

		double offset, estimate;
		bool have;
		double lastDsp = double.NaN, lastReal;
		double bucketStart, bucketMax = double.NegativeInfinity, prevBucketMax = double.NegativeInfinity;
		double lastSong = double.NegativeInfinity;

		/// <summary>Diagnostics: the last raw sample's distance below the envelope (ms).</summary>
		public double StaleMs { get; private set; }

		/// <summary>Start `source` `leadSeconds` from now; song time 0 is its first sample.</summary>
		public void Begin(AudioSource source, double leadSeconds)
		{
			double real = Time.realtimeSinceStartupAsDouble, dsp = AudioSettings.dspTime;
			StartDsp = dsp + leadSeconds;
			source.PlayScheduled(StartDsp);
			offset = estimate = dsp - real;
			have = true;
			lastDsp = dsp;
			lastReal = real;
			bucketStart = real;
			bucketMax = prevBucketMax = offset;
			lastSong = double.NegativeInfinity;
		}

		/// <summary>After a pause: play `source` again from `mixerPos` (seconds into the clip)
		/// `lead` seconds from now.  The origin moves by the pause, so the song time carries on
		/// from where it stopped (and holds still through the lead).  `jump`: playing from another point (the stage
		/// editor's), maybe an earlier one -- the time may go back to it (else it never goes back, and would hold at
		/// where it was until the song caught up).  Returns the dsp start.</summary>
		public double Resume(AudioSource source, double mixerPos, double lead, bool jump = false)
		{
			double real = Time.realtimeSinceStartupAsDouble, dsp = AudioSettings.dspTime;
			if (jump) lastSong = double.NegativeInfinity;
			double start = dsp + lead;
			StartDsp = start - mixerPos;
			source.Stop();
			if (source.clip != null)
				source.timeSamples = Mathf.Clamp((int)(mixerPos * source.clip.frequency), 0, Math.Max(0, source.clip.samples - 1));
			source.PlayScheduled(start);
			offset = estimate = dsp - real;
			lastDsp = dsp;
			lastReal = real;
			bucketStart = real;
			bucketMax = prevBucketMax = offset;
			return start;
		}

		/// <summary>Once per frame, before the time is read.</summary>
		public void Sample()
		{
			double real = Time.realtimeSinceStartupAsDouble, dsp = AudioSettings.dspTime;
			if (!have) return;
			if (dsp != lastDsp) {
				double o = dsp - real;
				lastDsp = dsp;
				if (o > bucketMax) bucketMax = o;
				if (real - bucketStart >= Window) {
					prevBucketMax = bucketMax;
					bucketMax = o;
					bucketStart = real;
				}
				estimate = Math.Max(bucketMax, prevBucketMax);
				StaleMs = (estimate - o) * 1000.0;
			}
			double dt = Math.Max(0.0, real - lastReal);
			lastReal = real;
			if (real + offset < StartDsp) {
				offset = estimate;                            // the lead-in: settle at once
			} else {
				double step = SlewPerSecond * dt, d = estimate - offset;
				offset += d > step ? step : d < -step ? -step : d;
			}
		}

		/// <summary>The song time (s) heard at realtime `real`.</summary>
		public double SongSecondsAt(double real) { return real + offset - StartDsp - LatencySeconds; }

		/// <summary>The song time (s) now; never less than the last value returned.</summary>
		public double Now()
		{
			double s = SongSecondsAt(Time.realtimeSinceStartupAsDouble);
			if (s < lastSong) s = lastSong;
			lastSong = s;
			return s;
		}

		/// <summary>The mixer position the clock implies (s), without the latency (diagnostics).</summary>
		public double MixerSeconds() { return Time.realtimeSinceStartupAsDouble + offset - StartDsp; }

		/// <summary>The device's output latency estimate (s): its buffer queue.</summary>
		public static double DeviceLatency()
		{
			int len, num;
			AudioSettings.GetDSPBufferSize(out len, out num);
			int rate = AudioSettings.outputSampleRate;
			return rate > 0 ? (double)len * num / rate : 0.0;
		}
	}
}
