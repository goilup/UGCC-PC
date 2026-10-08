// PlaySession.cs -- one play of one chart: the music, the song clock, the
// input, the core's judge and the hit sounds (docs/PLAN.md 2).
//
// Each frame: sample the clock; hand the judge every input change at the
// song time it happened (PlayInput stamps them from the events); then run it
// to the frame's time.  The judge advances in 1 ms steps between those times
// inside the core, so the result does not depend on the frame rate.
// Pausing stops the music where the mixer is; resuming schedules it again
// from there and moves the clock's origin by the pause, so the song time
// carries on from the same instant.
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
		/// <summary>Something the HUD shows for a while from Born: the judgement (its fixed place),
		/// the timing hint and AD-LIB (at the rider), the chain tier (FEVER / TRANCE), the
		/// chain's hundreds, and the end (every mark judged).</summary>
		public struct Shown
		{
			public double Born;            // song seconds; NaN = nothing yet
			public int Result;             // Judgement.*
			public bool Adlib;
			public bool Fast;              // (the timing hint) early
		}

		public const double LeadSeconds = 1.5, ResumeLeadSeconds = 0.3;

		public readonly Song Song;
		public readonly int Difficulty;       // 0..3
		public readonly int Slot;             // style * 4 + difficulty
		public readonly bool Autoplay;
		public Chart Chart;
		public Note[] Notes, Duals;
		public RailPoint[] Rail;
		int[] liveTo;                                                 // the latest time or end of marks 0..i
		public PlayState State;
		public Result Result;
		public bool Finished, Paused;
		public double NowSeconds;          // the frame's song time as drawn (the sound's + VisualLeadMs)
		public double StartSeconds;        // NowSeconds on the play's first frame (the lead-in's start)
		public int NowMs;                  // its whole milliseconds (drawing)
		public int JudgeOffsetMs;
		/// <summary>How far the picture runs ahead of the sound and the judge: the game's own (-JudgTimeOffset:
		/// the arcade's 32 ms, Wai Wai Party's 0; docs/timing.md).</summary>
		public int VisualLeadMs;
		/// <summary>A judge time (the core's ms) to the drawn timeline.</summary>
		public int JudgeToDrawMs { get { return VisualLeadMs - JudgeOffsetMs; } }
		int judgeNowMs;                    // the frame's judge time
		int lastJudgeMs = int.MinValue / 2;   // the last judgement's (the free taps keep quiet 200 ms after it)
		byte heldWas0, heldWas1;
		public Shown Judge = new Shown { Born = double.NaN };
		public Shown Timing = new Shown { Born = double.NaN };
		public Shown Adlib = new Shown { Born = double.NaN };
		public Shown Tier = new Shown { Born = double.NaN };           // Result: 1 FEVER (chain > 9, x2), 2 TRANCE (> 99, x4)
		public Shown Hundred = new Shown { Born = double.NaN };        // Result: the chain's hundred reached
		public Shown Done = new Shown { Born = double.NaN };           // Result: 3 PERFECT, 2 FULL CHAIN, 1 CLEAR, 0 FAILED
		public readonly SongClock Clock = new SongClock();
		public readonly HitSounds Hits;
		public readonly PlayItems.Mods Mods;          // what the items do to this play
		public readonly Texture2D ItemIcon;           // the slot item's icon from the game's files (2d_boost/item_small, item), or null
		double breakAt = double.NaN;                  // BREAK: the song time the play is cut at (2 s after the 10th MISS)

		// diagnostics: the clock against the audio source's own position.  That position is
		// itself stale between the mixer's updates (it only ever lags), so each second's
		// MINIMUM of clock - position is the true distance; its range over the song is the
		// drift (it should stay within a millisecond or two).
		public double DriftMs;
		public double DriftSecMs = double.NaN;
		public double DriftFirstMs = double.NaN, DriftLoMs = double.MaxValue, DriftHiMs = double.MinValue;
		public double DriftLoAt, DriftHiAt;  // the song seconds those were measured at
		public int DriftSeconds;
		double driftWinStart = double.NaN, driftWinMin = double.MaxValue;
		public int Frames;

		readonly AudioClip clip;
		readonly AudioSource source;
		readonly PlayInput input;
		readonly CoreEvent[] events = new CoreEvent[256];
		readonly int endMs;
		double mixerAtPause;
		double driftFrom;                  // (realtime) no drift samples before: a resume's lead-in
		int tierWas, hundredWas;
		float lastReal;

		/// <summary>`fromSeconds`: start that far into the song (the stage editor's playtest; its build leaves
		/// out the notes before), after the usual lead-in.</summary>
		public PlaySession(Game game, Song song, int slot, bool autoplay, AudioSource src, PlayInput inp, Settings st, GameObject host, double fromSeconds = 0.0)
		{
			Song = song;
			Slot = slot;
			Difficulty = slot & 3;
			Autoplay = autoplay;
			source = src;
			input = inp;
			JudgeOffsetMs = st.judgeOffsetMs;
			VisualLeadMs = -game.Info.JudgTimeOffsetMs;
			if (game.Info.LeverChatteringMs > 0) inp.GuardSeconds = game.Info.LeverChatteringMs / 1000.0;

			Chart = game.LoadChart(song, slot);
			// the items: the core's judge (SAFE, JUST, BREAK ...) and chart (EASY TARGET, ONE HAND) ones
			Mods = PlayItems.For(game, st);
			Native.ugcc_config_line(Native.Utf8Z("Item = " + Mods.Slot));
			Native.ugcc_config_line(Native.Utf8Z("ItemToggles = " + Mods.Toggles));
			if (Mods.Slot != PlayItems.None) {
				string key = PlayItems.Keys[Mods.Slot];
				foreach (string rel in new[] { "2d_boost/item_small/" + key + ".bntx", "2d_boost/item_small/" + key + ".dds", "2d_boost/item/" + key + ".bntx", "2d_boost/item/" + key + ".dds" }) {
					string p = game.Find(rel);
					if (p.Length == 0) continue;
					ItemIcon = Jackets.LoadImage(p);
					if (ItemIcon != null) break;
				}
			}
			if (Native.ugcc_play_begin(Chart.Handle, Difficulty, autoplay ? 1 : 0) == 0) {
				string e = Native.LastError;
				Chart.Dispose();
				throw new InvalidOperationException("play: " + e);
			}
			Notes = Chart.Notes();                                    // after play_begin: the arrows' screen angles are set
			Duals = Chart.Duals();
			Rail = Chart.Rail();
			liveTo = new int[Notes.Length];
			for (int i = 0; i < Notes.Length; i++)
				liveTo[i] = Math.Max(i > 0 ? liveTo[i - 1] : int.MinValue, Math.Max(Notes[i].TimeMs, Notes[i].EndMs));
			endMs = Math.Max(Chart.Info.EndMs, Chart.Info.LastNoteMs + 1000);

			clip = AudioLoad.Clip(song.MusicPath, song.Short);
			source.clip = clip;
			source.volume = st.musicVolume;
			source.loop = false;
			Hits = new HitSounds(host, game, song, slot, st.hitVolume, (HitSounds.Mode)Mathf.Clamp(st.hitSounds, 0, 3), st.seSet, SoundPack.Find(st.soundPack),
			                     Notes, Duals, endMs, Chart.BpmAt, Mods.AutoSe, Mods.AutoAdlibSe);
			Clock.LatencySeconds = SongClock.DeviceLatency() + st.audioOffsetMs / 1000.0;
			if (fromSeconds > 0.0) {
				double dspPlay = Clock.Resume(source, fromSeconds, LeadSeconds);   // the song time counts on from fromSeconds - the lead
				Hits.Schedule(dspPlay, fromSeconds);
				driftFrom = Time.realtimeSinceStartupAsDouble + LeadSeconds + 0.3;   // the drift meter from the music's start, not the lead's
			} else {
				Clock.Begin(source, LeadSeconds);
				Hits.Schedule(Clock.StartDsp, 0.0);
			}
			// the frame the play starts on is drawn before its first Update: at the lead's start, not at 0 (which
			// showed the stage as it is at the song's start -- every object on -- for that one frame)
			NowSeconds = Math.Max(0.0, fromSeconds) - LeadSeconds + VisualLeadMs / 1000.0;
			StartSeconds = NowSeconds;
			NowMs = (int)Math.Floor(NowSeconds * 1000.0);
			judgeNowMs = (int)Math.Floor((Math.Max(0.0, fromSeconds) - LeadSeconds) * 1000.0) + JudgeOffsetMs;
			lastReal = Time.realtimeSinceStartup;
			if (!autoplay) input.Enable();
		}

		public void SetVolumes(Settings st)
		{
			source.volume = st.musicVolume;
			Hits.SetVolume(st.hitVolume);
		}

		int JudgeMsAt(PlayInput.Change ch) { return (int)Math.Floor(Clock.SongSecondsAt(ch.Real) * 1000.0) + JudgeOffsetMs; }

		/// <summary>One frame: input, judge, events.</summary>
		public void Update()
		{
			float real = Time.realtimeSinceStartup, dt = real - lastReal;
			lastReal = real;
			if (Paused || Finished) return;
			Clock.Sample();
			input.SyncTimebase();
			double heard = Clock.Now();                                // the song as it is heard
			judgeNowMs = (int)Math.Floor(heard * 1000.0) + JudgeOffsetMs;
			NowSeconds = heard + VisualLeadMs / 1000.0;               // as it is drawn
			NowMs = (int)Math.Floor(NowSeconds * 1000.0);
			Frames++;

			if (!Autoplay) {
				for (int i = 0; i < input.Changes.Count; i++) {
					PlayInput.Change ch = input.Changes[i];
					int t = JudgeMsAt(ch);
					// a button that is a press and a direction at once (the d-pad, the face buttons) comes as two
					// changes at one time: they are one input, as the game reads one frame -- a HIT that takes the
					// press takes its direction with it, which must not reach the SLIDE after it (judged early)
					while (i + 1 < input.Changes.Count && JudgeMsAt(input.Changes[i + 1]) == t) ch = input.Changes[++i];
					CoreInput ci = Flip(ch.State);
					bool left = ci.Held0 != 0 && heldWas0 == 0, right = ci.Held1 != 0 && heldWas1 == 0;
					heldWas0 = ci.Held0;
					heldWas1 = ci.Held1;
					Native.ugcc_play_update(t, ref ci);
					if (left || right) {
						// a press: did a mark take it (judged by it, or one still open for it)?  If not, a free tap
						int judged = DrainEvents(t);
						PlayState now;
						Native.ugcc_play_state(out now);
						Hits.OnPress(left, right, t, judged > 0 || now.Open > 0, lastJudgeMs);
					}
				}
				input.Changes.Clear();
				CoreInput cur = Flip(input.State);
				Native.ugcc_play_update(judgeNowMs, ref cur);
			} else {
				Native.ugcc_play_update(judgeNowMs, IntPtr.Zero);
			}
			DrainEvents(judgeNowMs);
			Native.ugcc_play_state(out State);
			Hits.Tick(judgeNowMs - JudgeOffsetMs);                     // the chart's own sounds: with the music
			Hits.OnState(State, dt);
			ChainMarks();
			// BREAK: the 10th MISS cuts the play 2 s later (Wai Wai Party 0x54074..0x54110)
			if (Mods.Break && State.ItemLeft == 0) {
				if (double.IsNaN(breakAt)) breakAt = NowSeconds + 2.0;
				else if (NowSeconds >= breakAt) { Finish(); return; }
			}

			if (source.isPlaying && clip != null && Time.realtimeSinceStartupAsDouble >= driftFrom) {
				double audio = source.timeSamples / (double)clip.frequency;
				DriftMs = (Clock.MixerSeconds() - audio) * 1000.0;
				if (NowSeconds > 1.0) {
					if (double.IsNaN(driftWinStart)) driftWinStart = NowSeconds;
					if (DriftMs < driftWinMin) driftWinMin = DriftMs;
					if (NowSeconds - driftWinStart >= 1.0) {
						DriftSecMs = driftWinMin;
						if (double.IsNaN(DriftFirstMs)) DriftFirstMs = driftWinMin;
						if (driftWinMin < DriftLoMs) { DriftLoMs = driftWinMin; DriftLoAt = NowSeconds; }
						if (driftWinMin > DriftHiMs) { DriftHiMs = driftWinMin; DriftHiAt = NowSeconds; }
						DriftSeconds++;
						driftWinStart = NowSeconds;
						driftWinMin = double.MaxValue;
					}
				}
			}
			if (NowMs > endMs + 1500 || (NowMs > endMs && !source.isPlaying)) Finish();
		}

		/// <summary>The core's judgement events up to judge time `t`: the sounds, the HUD's words.  Returns
		/// how many were judgements of a mark (not hold ticks).</summary>
		int DrainEvents(int t)
		{
			int n, judged = 0;
			while ((n = Native.ugcc_play_events(events, events.Length)) > 0) {
				for (int i = 0; i < n; i++) {
					CoreEvent e = events[i];
					if (e.Note < 0 || e.Note >= Notes.Length) continue;
					Note note = Notes[e.Note];
					Hits.OnEvent(e, note, note.Dual >= 0);
					if (e.Kind == 1) continue;                                          // hold ticks
					lastJudgeMs = t;
					if (e.Kind == 0) judged++;
					bool miss = e.Result == Judgement.Miss || e.Kind == 2;
					if (e.Adlib != 0 && miss) continue;                                 // an AD-LIB let pass: nothing to show
					Judge.Born = NowSeconds;                                            // an AD-LIB hit's grade too: AD-LIB is its own field
					Judge.Result = miss ? Judgement.Miss : e.Result;
					Judge.Adlib = e.Adlib != 0;
					if (Judge.Adlib) Adlib.Born = NowSeconds;
					if (!miss && !Judge.Adlib && e.Result != Judgement.Great) {
						Timing.Born = NowSeconds;
						Timing.Result = e.Result;
						Timing.Fast = e.DeltaMs < 0;
					}
				}
			}
			return judged;
		}

		/// <summary>The stick as the judge sees it under MIRROR / REVERSE: the picture is flipped, so the
		/// direction pushed (as seen) is mapped back to the chart's (Wai Wai Party's digit tables
		/// 0x4f8670: 1-3, 4-6, 7-9 swapped; 0x4f8698: d -> 10 - d).</summary>
		CoreInput Flip(CoreInput i)
		{
			if (Mods.Mirror) {
				if (i.DirValid0 != 0) i.DirDeg0 = (360f - i.DirDeg0) % 360f;
				if (i.DirValid1 != 0) i.DirDeg1 = (360f - i.DirDeg1) % 360f;
			} else if (Mods.Reverse) {
				if (i.DirValid0 != 0) i.DirDeg0 = (i.DirDeg0 + 180f) % 360f;
				if (i.DirValid1 != 0) i.DirDeg1 = (i.DirDeg1 + 180f) % 360f;
			}
			return i;
		}

		/// <summary>The chain's tier now: 0, 1 FEVER (chain over 9), 2 TRANCE (over 99); Tier.Born is when it began.</summary>
		public int TierNow { get { return tierWas; } }

		/// <summary>BREAK's end is coming (the song is being cut).</summary>
		public bool Breaking { get { return !double.IsNaN(breakAt); } }

		/// <summary>FEVER / TRANCE as the chain's multiplier steps up (score.c: chain &gt; 9 x2, &gt; 99 x4),
		/// the chain's hundreds, and the end once every mark is judged.</summary>
		void ChainMarks()
		{
			int tier = State.Chain > 99 ? 2 : State.Chain > 9 ? 1 : 0;
			if (tier > tierWas) { Tier.Born = NowSeconds; Tier.Result = tier; }
			tierWas = tier;
			int hundred = State.Chain / 100;
			if (hundred > hundredWas) { Hundred.Born = NowSeconds; Hundred.Result = hundred * 100; }
			hundredWas = hundred;
			if (double.IsNaN(Done.Born) && State.NextUnjudged >= Notes.Length && State.SustainActive == 0 && Notes.Length > 0) {
				Done.Born = NowSeconds;
				bool noMiss = State.Miss == 0;
				Done.Result = noMiss && State.Good == 0 && State.Cool == 0 ? 3 : noMiss && State.Chain == State.MaxChain ? 2 : State.Gauge >= 70f ? 1 : 0;
			}
		}

		public void Pause()
		{
			if (Paused || Finished) return;
			Paused = true;
			mixerAtPause = Math.Max(0.0, Clock.MixerSeconds());
			source.Pause();
			Hits.Pause();
			input.Disable();
		}

		public void Resume()
		{
			if (!Paused || Finished) return;
			Paused = false;
			double dspStart = Clock.Resume(source, mixerAtPause, ResumeLeadSeconds);
			driftFrom = Time.realtimeSinceStartupAsDouble + ResumeLeadSeconds + 0.3;
			driftWinStart = double.NaN;
			driftWinMin = double.MaxValue;
			Hits.Schedule(dspStart, mixerAtPause);
			lastReal = Time.realtimeSinceStartup;
			if (!Autoplay) input.Enable();
		}

		public void Finish()
		{
			if (Finished) return;
			Native.ugcc_play_finish(judgeNowMs, out Result);
			DrainEvents(judgeNowMs);
			Finished = true;
			source.Stop();
			Hits.Stop();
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

		/// <summary>The first mark not over by t: every mark before it started and ended by t (a long
		/// run that began earlier holds the index back, so a HOLD stays on screen to its end).</summary>
		public int FirstLiveIndex(int t)
		{
			int lo = 0, hi = Notes.Length;
			while (lo < hi) {
				int mid = (lo + hi) >> 1;
				if (liveTo[mid] <= t) lo = mid + 1; else hi = mid;
			}
			return lo;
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
			Hits.Dispose();
			Native.ugcc_play_end();
			source.clip = null;
			if (clip != null) UnityEngine.Object.Destroy(clip);
			if (Chart != null) Chart.Dispose();
			if (ItemIcon != null) UnityEngine.Object.Destroy(ItemIcon);
		}
	}
}
