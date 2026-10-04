// EditorAudio.cs -- the stage editor's sound: the project's music played from
// any point on the play's own clock (SongClock: the audio device's time, so
// the cursor, the ticks and recorded presses agree with what is heard), a
// metronome and a tick on every note scheduled on the mixer's clock (exact
// to the sample, whatever the frame rate), and the music's waveform.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class EditorAudio : IDisposable
	{
		public enum Tick { Bar, Beat, Note, Hold }

		public AudioClip Clip { get; private set; }
		public string ClipPath { get; private set; }
		public double Length { get { return Clip != null ? Clip.samples / (double)Clip.frequency : 0.0; } }
		public bool Playing { get; private set; }
		public readonly SongClock Clock = new SongClock();
		/// <summary>The waveform: per bucket of 1/Peaks.Rate s, the loudest sample (0..1).</summary>
		public float[] Peaks = new float[0];
		public const int PeakRate = 200;
		public float MusicVolume = 0.8f, TickVolume = 0.7f;
		/// <summary>The chart's hit track (the arcade's SHOT sound), played with the music from where it plays; null none.</summary>
		public AudioClip Track;
		public float TrackVolume = 0.7f;

		readonly AudioSource music;
		readonly AudioSource track;
		readonly AudioSource[] pool = new AudioSource[24];
		int next;
		readonly AudioClip[] tickClips = new AudioClip[4];
		double scheduledTo;                 // song seconds the ticks are scheduled up to
		double playFrom;

		public EditorAudio(GameObject host)
		{
			music = host.AddComponent<AudioSource>();
			music.playOnAwake = false;
			track = host.AddComponent<AudioSource>();
			track.playOnAwake = false;
			for (int i = 0; i < pool.Length; i++) {
				pool[i] = host.AddComponent<AudioSource>();
				pool[i].playOnAwake = false;
			}
			int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
			tickClips[(int)Tick.Bar] = Synth("bar", rate, 1760f, 0.05f, 0.9f);
			tickClips[(int)Tick.Beat] = Synth("beat", rate, 1175f, 0.04f, 0.6f);
			tickClips[(int)Tick.Note] = Noise("note", rate, 0.035f, 0.8f);
			tickClips[(int)Tick.Hold] = Synth("hold", rate, 660f, 0.06f, 0.5f);
		}

		static AudioClip Synth(string name, int rate, float hz, float len, float gain)
		{
			int n = (int)(rate * len);
			float[] d = new float[n];
			for (int i = 0; i < n; i++) {
				float t = i / (float)rate;
				d[i] = Mathf.Sin(2f * Mathf.PI * hz * t) * Mathf.Exp(-t * 60f) * gain;
			}
			AudioClip c = AudioClip.Create("editor " + name, n, 1, rate, false);
			c.SetData(d, 0);
			return c;
		}

		static AudioClip Noise(string name, int rate, float len, float gain)
		{
			int n = (int)(rate * len);
			float[] d = new float[n];
			uint s = 22222u;
			for (int i = 0; i < n; i++) {
				s = s * 1103515245u + 12345u;
				float t = i / (float)rate;
				d[i] = ((s >> 9) / 4194304f - 1f) * Mathf.Exp(-t * 90f) * gain;
			}
			AudioClip c = AudioClip.Create("editor " + name, n, 1, rate, false);
			c.SetData(d, 0);
			return c;
		}

		/// <summary>The music at `path` (anything the core plays); its waveform made.  Throws when it does not decode.</summary>
		public void Load(string path)
		{
			Stop();
			if (Clip != null) UnityEngine.Object.Destroy(Clip);
			Clip = null;
			ClipPath = path;
			Clip = AudioLoad.Clip(path, "editor music");
			music.clip = Clip;
			int ch = Clip.channels, frames = Clip.samples, per = Math.Max(1, Clip.frequency / PeakRate);
			Peaks = new float[frames / per + 1];
			float[] buf = new float[Math.Min(frames, Clip.frequency * 4) * ch];
			for (int at = 0; at < frames; at += buf.Length / ch) {
				int n = Math.Min(buf.Length / ch, frames - at);
				if (n <= 0) break;
				if (n * ch != buf.Length) buf = new float[n * ch];
				Clip.GetData(buf, at);
				for (int i = 0; i < n; i++) {
					float v = 0f;
					for (int c = 0; c < ch; c++) v = Math.Max(v, Math.Abs(buf[i * ch + c]));
					int k = (at + i) / per;
					if (v > Peaks[k]) Peaks[k] = v;
				}
			}
		}

		/// <summary>The music as mono samples (the tempo finder's input); null when none is loaded.</summary>
		public float[] Mono(out int rate)
		{
			rate = Clip != null ? Clip.frequency : 0;
			if (Clip == null) return null;
			int ch = Clip.channels, frames = Clip.samples;
			float[] all = new float[frames * ch];
			Clip.GetData(all, 0);
			float[] m = new float[frames];
			for (int i = 0; i < frames; i++) {
				float s = 0f;
				for (int c = 0; c < ch; c++) s += all[i * ch + c];
				m[i] = s / ch;
			}
			return m;
		}

		/// <summary>Play from `seconds` into the music (negative: silence first).</summary>
		public void Play(double seconds, double latencySeconds)
		{
			if (Clip == null) return;
			Stop();
			Clock.LatencySeconds = latencySeconds;
			music.volume = MusicVolume;
			double from = Math.Max(0.0, seconds), lead = 0.06 + Math.Max(0.0, -seconds);
			double start = Clock.Resume(music, from, lead, true);           // (from anywhere, earlier too: the clock goes back to it)
			if (Track != null && from < Track.length) {
				// the hit track from the same point, on the same sample of the mixer
				track.clip = Track;
				track.volume = TrackVolume;
				track.timeSamples = Mathf.Clamp((int)(from * Track.frequency), 0, Math.Max(0, Track.samples - 1));
				track.PlayScheduled(start);
			}
			// the clock counts from where the music starts; a negative start is the lead before it
			playFrom = seconds;
			scheduledTo = seconds;
			Playing = true;
		}

		public void Stop()
		{
			if (!Playing) return;
			music.Stop();
			track.Stop();
			foreach (AudioSource a in pool) a.Stop();
			Playing = false;
		}

		/// <summary>The song time heard now (s) while playing.</summary>
		public double Now()
		{
			if (!Playing) return playFrom;
			Clock.Sample();
			return Clock.Now();
		}

		/// <summary>Once a frame while playing: schedule the ticks `ticks` gives for the next stretch of song
		/// time (from, to: seconds), each on the mixer's clock.</summary>
		public void Schedule(Func<double, double, IEnumerable<KeyValuePair<double, Tick>>> ticks)
		{
			if (!Playing || ticks == null) return;
			double now = Now(), to = now + 0.25;
			if (to <= scheduledTo) return;
			double from = Math.Max(scheduledTo, now);
			foreach (KeyValuePair<double, Tick> t in ticks(from, to)) {
				if (t.Key < from || t.Key >= to) continue;
				AudioSource a = pool[next];
				next = (next + 1) % pool.Length;
				a.Stop();
				a.clip = tickClips[(int)t.Value];
				a.volume = TickVolume;
				a.PlayScheduled(Clock.StartDsp + t.Key);
			}
			scheduledTo = to;
		}

		public void Dispose()
		{
			Stop();
			if (Clip != null) UnityEngine.Object.Destroy(Clip);
			foreach (AudioClip c in tickClips) if (c != null) UnityEngine.Object.Destroy(c);
			UnityEngine.Object.Destroy(music);
			UnityEngine.Object.Destroy(track);
			foreach (AudioSource a in pool) UnityEngine.Object.Destroy(a);
		}
	}
}
