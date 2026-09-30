// PlaySession.cs -- one play of one chart: the music, the song clock, the
// input and the core's judge (docs/PLAN.md 2).
//
// Each frame: sample the clock; hand the judge every input change at the
// song time it happened (PlayInput stamps them from the events); then run it
// to the frame's time.  The judge advances in 1 ms steps between those times
// inside the core, so the result does not depend on the frame rate.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using CoreEvent = Ugcc.Core.Event;
using CoreInput = Ugcc.Core.Input;

namespace Ugcc
{
	public sealed class PlaySession : IDisposable
	{
		public struct Popup
		{
			public double Born;            // song seconds
			public int Result, DeltaMs;
			public Vector3 World;
		}

		public const double LeadSeconds = 1.5;

		public readonly Song Song;
		public readonly int Difficulty;       // 0..3
		public readonly int Slot;             // style * 4 + difficulty
		public readonly bool Autoplay;
		public Chart Chart;
		public Note[] Notes, Duals;
		public RailPoint[] Rail;
		public PlayState State;
		public Result Result;
		public bool Finished;
		public double NowSeconds;          // the frame's song time
		public int NowMs;                  // its whole milliseconds (drawing)
		public int JudgeOffsetMs;
		public readonly List<Popup> Popups = new List<Popup>();
		public readonly SongClock Clock = new SongClock();

		// diagnostics: the clock against the audio source's own position.  That position is
		// itself stale between the mixer's updates (it only ever lags), so each second's
		// MINIMUM of clock - position is the true distance; its range over the song is the
		// drift (it should stay within a millisecond or two).
		public double DriftMs;                          // this frame, raw
		public double DriftSecMs = double.NaN;           // the last full second's minimum
		public double DriftFirstMs = double.NaN, DriftLoMs = double.MaxValue, DriftHiMs = double.MinValue;
		public int DriftSeconds;
		double driftWinStart = double.NaN, driftWinMin = double.MaxValue;
		public int Frames;

		readonly AudioClip clip;
		readonly AudioSource source;
		readonly PlayInput input;
		readonly CoreEvent[] events = new CoreEvent[256];
		int endMs;

		public PlaySession(Game game, Song song, int slot, bool autoplay, AudioSource src, PlayInput inp, Settings st)
		{
			Song = song;
			Slot = slot;
			Difficulty = slot & 3;
			Autoplay = autoplay;
			source = src;
			input = inp;
			JudgeOffsetMs = st.judgeOffsetMs;

			Chart = game.LoadChart(song, slot);
			if (Native.ugcc_play_begin(Chart.Handle, Difficulty, autoplay ? 1 : 0) == 0) {
				string e = Native.LastError;
				Chart.Dispose();
				throw new InvalidOperationException("play: " + e);
			}
			Notes = Chart.Notes();                                    // after play_begin: the arrows' screen angles are set
			Duals = Chart.Duals();
			Rail = Chart.Rail();
			endMs = Math.Max(Chart.Info.EndMs, Chart.Info.LastNoteMs + 1000);

			clip = LoadClip(song.MusicPath, song.Short);
			source.clip = clip;
			source.volume = st.musicVolume;
			source.loop = false;
			Clock.LatencySeconds = SongClock.DeviceLatency() + st.audioOffsetMs / 1000.0;
			Clock.Begin(source, LeadSeconds);
			if (!autoplay) input.Enable();
		}

		static AudioClip LoadClip(string path, string name)
		{
			using (AudioDecoder dec = new AudioDecoder(path)) {
				AudioInfo ai = dec.Info;
				AudioClip c = AudioClip.Create(name, ai.Frames, ai.Channels, ai.Rate, false);
				float[] buf = new float[ai.Rate * ai.Channels];
				int at = 0, got;
				float[] exact = null;
				while ((got = dec.Read(buf, ai.Rate)) > 0) {
					if (got == ai.Rate) {
						c.SetData(buf, at);
					} else {
						if (exact == null || exact.Length != got * ai.Channels) exact = new float[got * ai.Channels];
						Array.Copy(buf, exact, exact.Length);
						c.SetData(exact, at);
					}
					at += got;
				}
				return c;
			}
		}

		/// <summary>One frame: input, judge, events.</summary>
		public void Update()
		{
			Clock.Sample();
			input.SyncTimebase();
			NowSeconds = Clock.Now();
			NowMs = (int)Math.Floor(NowSeconds * 1000.0);
			Frames++;

			if (!Autoplay) {
				for (int i = 0; i < input.Changes.Count; i++) {
					PlayInput.Change ch = input.Changes[i];
					int t = (int)Math.Floor(Clock.SongSecondsAt(ch.Real) * 1000.0) + JudgeOffsetMs;
					Native.ugcc_play_update(t, ref ch.State);
				}
				input.Changes.Clear();
				CoreInput cur = input.State;
				Native.ugcc_play_update(NowMs + JudgeOffsetMs, ref cur);
			} else {
				Native.ugcc_play_update(NowMs + JudgeOffsetMs, IntPtr.Zero);
			}
			DrainEvents();
			Native.ugcc_play_state(out State);

			if (source.isPlaying && clip != null) {
				double audio = source.timeSamples / (double)clip.frequency;
				DriftMs = (Clock.MixerSeconds() - audio) * 1000.0;
				if (NowSeconds > 1.0) {
					if (double.IsNaN(driftWinStart)) driftWinStart = NowSeconds;
					if (DriftMs < driftWinMin) driftWinMin = DriftMs;
					if (NowSeconds - driftWinStart >= 1.0) {
						DriftSecMs = driftWinMin;
						if (double.IsNaN(DriftFirstMs)) DriftFirstMs = driftWinMin;
						if (driftWinMin < DriftLoMs) DriftLoMs = driftWinMin;
						if (driftWinMin > DriftHiMs) DriftHiMs = driftWinMin;
						DriftSeconds++;
						driftWinStart = NowSeconds;
						driftWinMin = double.MaxValue;
					}
				}
			}
			for (int i = Popups.Count - 1; i >= 0; i--)
				if (NowSeconds - Popups[i].Born > 0.6) Popups.RemoveAt(i);

			if (NowMs > endMs + 1500 || (NowMs > endMs && !source.isPlaying)) Finish();
		}

		void DrainEvents()
		{
			int n;
			while ((n = Native.ugcc_play_events(events, events.Length)) > 0) {
				for (int i = 0; i < n; i++) {
					CoreEvent e = events[i];
					if (e.Kind == 1 || e.Note < 0 || e.Note >= Notes.Length) continue;   // hold ticks
					if (e.Adlib != 0 && e.Result == Judgement.Miss) continue;          // an AD-LIB let pass
					Note note = Notes[e.Note];
					Popup p;
					p.Born = NowSeconds;
					p.Result = e.Result;
					p.DeltaMs = e.DeltaMs;
					p.World = new Vector3(note.X, note.Y, note.Z);
					Popups.Add(p);
				}
			}
		}

		public void Finish()
		{
			if (Finished) return;
			Native.ugcc_play_finish(NowMs + JudgeOffsetMs, out Result);
			DrainEvents();
			Finished = true;
			source.Stop();
			input.Disable();
		}

		// ---- the rail and the marks by time -----------------------------------------------

		/// <summary>The first rail point with time &gt; t.</summary>
		public int RailIndexAfter(int t)
		{
			int lo = 0, hi = Rail.Length;
			while (lo < hi) {
				int mid = (lo + hi) >> 1;
				if (Rail[mid].TimeMs <= t) lo = mid + 1; else hi = mid;
			}
			return lo;
		}

		/// <summary>The rail at t: linear between its points, clamped (chart_rail_at).</summary>
		public Vector3 RailAt(int t)
		{
			if (Rail.Length == 0) return Vector3.zero;
			int i = RailIndexAfter(t) - 1;
			if (i < 0) return new Vector3(Rail[0].X, Rail[0].Y, Rail[0].Z);
			if (i >= Rail.Length - 1) { RailPoint l = Rail[Rail.Length - 1]; return new Vector3(l.X, l.Y, l.Z); }
			RailPoint a = Rail[i], b = Rail[i + 1];
			float u = b.TimeMs > a.TimeMs ? Mathf.Clamp01((t - a.TimeMs) / (float)(b.TimeMs - a.TimeMs)) : 0f;
			return new Vector3(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u, a.Z + (b.Z - a.Z) * u);
		}

		/// <summary>The first note with time &gt; t.</summary>
		public int NoteIndexAfter(int t)
		{
			int lo = 0, hi = Notes.Length;
			while (lo < hi) {
				int mid = (lo + hi) >> 1;
				if (Notes[mid].TimeMs <= t) lo = mid + 1; else hi = mid;
			}
			return lo;
		}

		public void Dispose()
		{
			if (!Finished) {
				source.Stop();
				input.Disable();
			}
			Native.ugcc_play_end();
			source.clip = null;
			if (clip != null) UnityEngine.Object.Destroy(clip);
			if (Chart != null) Chart.Dispose();
		}
	}
}
