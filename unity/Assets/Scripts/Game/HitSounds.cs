// HitSounds.cs -- the sound of playing, the way each game makes it.
//
//   The arcade: every chart has a hit-sound track (stage/sound/<bgm>[_x]_SHOT.wav)
//   that plays with the music in step with the marks; a miss mutes it and the
//   next hit brings it back (the game drops its volume to 0 and restores it).
//
//   Wai Wai Party: one-shot sounds per judgement from the song's sound set
//   (sound/se_<set>_<role>.wav.opus, volumes from sound/SEList.csv), chosen by
//   mark type and grade -- tap / critical / slide / dual slide, _great for GREAT
//   and COOL, _good for GOOD, the ad-lib sound for an ad-lib -- and one 10 s
//   voice per sustained run (hold / scratch / beat) with its start one-shot,
//   faded over 200 ms after the run ends (wwp3ds main.c se_for_event,
//   play_sustain_se; audio.md 8).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Ugcc.Core;
using CoreEvent = Ugcc.Core.Event;

namespace Ugcc
{
	public sealed class HitSounds : IDisposable
	{
		static readonly string[] Sets = { "game", "drum", "perc", "synth", "japan", "china", "invader", "darius" };
		/// <summary>Wai Wai Party's sound sets 1..8, as the player picks them.</summary>
		public static readonly string[] SetNames = { "GAME", "DRUM", "PERCUSSION", "SYNTH", "JAPAN", "CHINA", "INVADER", "DARIUS" };
		enum Se { TapGreat, TapGood, CriticalGreat, CriticalGood, SlideGreat, SlideGood, DualSlideGreat, DualSlideGood, Hold, SlideHold, Scratch, Beat, Adlib, LTap, RTap, Count }
		static readonly string[] Roles = {
			"tap_great", "tap_good", "critical_great", "critical_good", "slide_great", "slide_good", "dualslide_great",
			"dualslide_good", "hold", "slidehold", "scratch", "beat", "adlib", "ltap", "rtap"
		};
		const float SustainFade = 0.2f;

		readonly AudioSource track, oneShot, sustain;
		readonly AudioClip trackClip;
		readonly AudioClip bellClip;                           // UGCC's sounds: the ad-lib one-shot
		readonly AudioClip[] se = new AudioClip[(int)Se.Count];
		readonly float[] seVol = new float[(int)Se.Count];
		float volume;
		bool trackOn = true;
		bool susOn;
		float susFadeLeft = -1f, susVol;
		// MUSIC PLAYER / PERFECT PLAYER (or the option): the marks' sounds at their times, not the player's hits
		readonly bool autoSe_, autoAdlib_;
		readonly Note[] autoNotes;
		int autoNext = -1, autoSusUntil = int.MinValue, autoSusType;

		public bool HasTrack { get { return trackClip != null; } }
		public bool HasSet { get { return se[(int)Se.TapGreat] != null; } }
		public bool Synth { get; private set; }
		public AudioClip TrackClip { get { return trackClip; } }

		/// <summary>`synth`: UGCC's own sounds (SynthHits) instead of the game's -- a track rendered from
		/// the chart's marks, played and muted like the arcade's.  `set`: Wai Wai Party's sound set
		/// 1..8 in place of the song's own (0: the song's).</summary>
		public HitSounds(GameObject host, Game game, Song song, int slot, float vol, bool synth, int set, Note[] notes, Note[] duals, int endMs, Func<int, int> bpmAt,
		                 bool autoSe = false, bool autoAdlib = false)
		{
			volume = vol;
			autoSe_ = autoSe;
			autoAdlib_ = autoAdlib;
			autoNotes = notes;
			track = host.AddComponent<AudioSource>();
			oneShot = host.AddComponent<AudioSource>();
			sustain = host.AddComponent<AudioSource>();
			foreach (AudioSource a in new[] { track, oneShot, sustain }) { a.playOnAwake = false; a.loop = false; }
			if (synth) {
				int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
				trackClip = SynthHits.RenderTrack(notes, duals, endMs, rate, bpmAt);
				track.clip = trackClip;
				track.volume = volume;
				float[] bell = SynthHits.Get(SynthHits.Voice.Adlib, rate);
				bellClip = AudioClip.Create("UGCC ad-lib", bell.Length, 1, rate, false);
				bellClip.SetData(bell, 0);
				Synth = true;
				return;
			}
			string path = song.HitTrack[slot];
			if (!string.IsNullOrEmpty(path)) {
				try { trackClip = AudioLoad.Clip(path, "hit track"); } catch (Exception e) { Debug.LogWarning("hit track: " + e.Message); }
				if (trackClip != null) { track.clip = trackClip; track.volume = volume; }
			} else {
				int k = set >= 1 && set <= Sets.Length ? set : song.Info.SeSet;
				if (k >= 1 && k <= Sets.Length) LoadSet(game, Sets[k - 1]);
			}
		}

		void LoadSet(Game game, string set)
		{
			Dictionary<string, float> vols = ReadVolumes(game.Find("sound/SEList.csv"));
			for (int i = 0; i < (int)Se.Count; i++) {
				string role = i == (int)Se.SlideHold ? Roles[(int)Se.Hold] : Roles[i];   // byte-identical files: one clip
				string name = "se_" + set + "_" + role;
				string p = game.Find("sound/" + name + ".wav.opus");
				if (string.IsNullOrEmpty(p)) continue;
				try { se[i] = AudioLoad.Clip(p, name); } catch (Exception e) { Debug.LogWarning("hit sound " + name + ": " + e.Message); }
				float v;
				seVol[i] = vols.TryGetValue(name, out v) ? v : 0.75f;
			}
		}

		/// <summary>SEList.csv: "SE_GAME_TAP_GREAT.wav, 77, 0, 1,//..." -> se_game_tap_great: 0.77.</summary>
		static Dictionary<string, float> ReadVolumes(string path)
		{
			Dictionary<string, float> d = new Dictionary<string, float>();
			if (string.IsNullOrEmpty(path) || !File.Exists(path)) return d;
			foreach (string line in File.ReadAllLines(path)) {
				string[] f = line.Split(',');
				int v;
				if (f.Length < 2 || !f[0].Trim().EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
				if (!int.TryParse(f[1].Trim(), out v)) continue;
				string n = f[0].Trim();
				d[n.Substring(0, n.Length - 4).ToLowerInvariant()] = v / 100f;
			}
			return d;
		}

		public void SetVolume(float v)
		{
			volume = v;
			track.volume = trackOn ? volume : 0f;
		}

		/// <summary>Start the hit track with the music (the same dsp instant, the same offset into the song).</summary>
		public void Schedule(double dspStart, double songOffsetSeconds)
		{
			if (trackClip == null) return;
			track.Stop();
			track.time = (float)Math.Max(0.0, Math.Min(songOffsetSeconds, trackClip.length - 0.01));
			if (songOffsetSeconds < trackClip.length) track.PlayScheduled(dspStart);
		}

		public void Pause()
		{
			if (trackClip != null) track.Pause();
			sustain.Stop();
			susOn = false;
			susFadeLeft = -1f;
		}

		public void Stop()
		{
			track.Stop();
			oneShot.Stop();
			sustain.Stop();
			susOn = false;
		}

		/// <summary>One judgement event of the core.</summary>
		public void OnEvent(CoreEvent e, Note n, bool hasPartner)
		{
			bool miss = (e.Kind == 0 && e.Result == Judgement.Miss) || e.Kind == 2;
			if (autoSe_) {
				// the chart plays the marks' sounds (Tick); a player's AD-LIB hit still sounds, unless PERFECT PLAYER plays them all
				if (!autoAdlib_ && e.Kind == 0 && e.Adlib != 0 && !miss) {
					if (bellClip != null) oneShot.PlayOneShot(bellClip, volume);
					else if (HasSet) Play(Se.Adlib);
				}
				return;
			}
			if (HasTrack) {
				if (miss && e.Adlib == 0) trackOn = false;                 // a missed ad-lib costs nothing
				else if (!miss) trackOn = true;
				track.volume = trackOn ? volume : 0f;
				if (bellClip != null && e.Kind == 0 && e.Adlib != 0 && !miss) oneShot.PlayOneShot(bellClip, volume);
				return;
			}
			if (!HasSet || e.Kind != 0 || miss) return;
			Se id;
			bool good = e.Result == Judgement.Good;
			if (e.Adlib != 0) id = Se.Adlib;
			else switch (n.Type) {
				case NoteType.Hit: case NoteType.Multi: case 7: case 8: id = good ? Se.TapGood : Se.TapGreat; break;
				case NoteType.Critical: id = good ? Se.CriticalGood : Se.CriticalGreat; break;
				case NoteType.Slide:
					id = hasPartner ? (good ? Se.DualSlideGood : Se.DualSlideGreat) : (good ? Se.SlideGood : Se.SlideGreat);
					break;
				default: return;                                          // sustained marks: OnState
			}
			Play(id);
		}

		void Play(Se id)
		{
			AudioClip c = se[(int)id];
			if (c != null) oneShot.PlayOneShot(c, seVol[(int)id] * volume);
		}

		/// <summary>Every frame, under MUSIC PLAYER / PERFECT PLAYER: each mark's sound as its time comes
		/// (an AD-LIB's only under PERFECT PLAYER); the hit track is never muted.</summary>
		public void Tick(int nowMs)
		{
			if (!autoSe_ || autoNotes == null) return;
			if (autoNext < 0) {                                            // from where the song is
				autoNext = 0;
				while (autoNext < autoNotes.Length && autoNotes[autoNext].TimeMs < nowMs - 50) autoNext++;
			}
			for (; autoNext < autoNotes.Length && autoNotes[autoNext].TimeMs <= nowMs; autoNext++) {
				Note n = autoNotes[autoNext];
				if (n.IsAdlib) {
					if (!autoAdlib_) continue;
					if (bellClip != null) oneShot.PlayOneShot(bellClip, volume);
					else if (HasSet) Play(Se.Adlib);
					continue;
				}
				if (HasTrack || !HasSet) continue;
				switch (n.Type) {
				case NoteType.Hit: case NoteType.Multi: case 7: case 8: Play(Se.TapGreat); break;
				case NoteType.Critical: Play(Se.CriticalGreat); break;
				case NoteType.Slide: Play(n.Dual >= 0 ? Se.DualSlideGreat : Se.SlideGreat); break;
				default:
					if (n.EndMs > n.TimeMs && n.EndMs > autoSusUntil) { autoSusUntil = n.EndMs; autoSusType = n.Type; }
					break;
				}
			}
			autoSusNow = nowMs;
		}
		int autoSusNow;

		/// <summary>Every frame: the sustained run's voice (Wai Wai Party).</summary>
		public void OnState(PlayState st, float dt)
		{
			if (!HasSet) return;
			bool active = autoSe_ ? autoSusNow < autoSusUntil : st.SustainActive > 0;
			int susType = autoSe_ ? autoSusType : st.SustainType;
			if (active && !susOn) {
				Se loop = Se.Count, extra = Se.Count;
				switch (susType) {
				case NoteType.Hold: loop = Se.Hold; extra = Se.TapGreat; break;
				case NoteType.Scratch: loop = Se.Scratch; extra = Se.TapGreat; break;
				case NoteType.Beat: loop = Se.Beat; break;
				case NoteType.SlideHold: loop = Se.SlideHold; extra = Se.SlideGreat; break;
				case NoteType.DualHold: loop = Se.Hold; extra = Se.CriticalGreat; break;
				}
				if (extra != Se.Count) Play(extra);
				if (loop != Se.Count && se[(int)loop] != null) {
					sustain.Stop();
					sustain.clip = se[(int)loop];
					susVol = seVol[(int)loop] * volume;
					sustain.volume = susVol;
					sustain.Play();                                        // once, never looped (the game's file is 10 s)
				}
				susOn = true;
				susFadeLeft = -1f;
			} else if (!active && susOn) {
				susOn = false;
				susFadeLeft = SustainFade;
			}
			if (susFadeLeft >= 0f) {
				susFadeLeft -= dt;
				if (susFadeLeft <= 0f) { sustain.Stop(); susFadeLeft = -1f; }
				else sustain.volume = susVol * susFadeLeft / SustainFade;
			}
		}

		public void Dispose()
		{
			Stop();
			UnityEngine.Object.Destroy(track);
			UnityEngine.Object.Destroy(oneShot);
			UnityEngine.Object.Destroy(sustain);
			if (trackClip != null) UnityEngine.Object.Destroy(trackClip);
			if (bellClip != null) UnityEngine.Object.Destroy(bellClip);
			foreach (AudioClip c in se) if (c != null) UnityEngine.Object.Destroy(c);
		}
	}

	/// <summary>A game's audio file (WAV / Nintendo Opus, through the core) as an AudioClip.</summary>
	public static class AudioLoad
	{
		public static AudioClip Clip(string path, string name)
		{
			using (AudioDecoder dec = new AudioDecoder(path)) {
				AudioInfo ai = dec.Info;
				AudioClip c = AudioClip.Create(name, Math.Max(1, ai.Frames), ai.Channels, ai.Rate, false);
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
	}
}
