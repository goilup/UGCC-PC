// HitSounds.cs -- the sound of playing, the way each game makes it.
//
//   The arcade: every chart has a hit-sound track (stage/sound/<bgm>[_x]_SHOT.wav)
//   that plays with the music in step with the marks; a miss mutes it and the
//   next hit brings it back (the game drops its volume to 0 and restores it).
//   It always plays.  On top of it the hit sounds the player picks: one of the
//   arcade's tap sets (ArcadeSets: the ad-lib's sound, and a free tap -- a press
//   that hits no mark -- per side, quiet for 200 ms after a judgement and after
//   a MISS until the next hit: FreeTapDisableTimeAfterMark / AfterMissMark),
//   UGCC's own (the skin's: a track rendered from the chart's marks, muted with
//   the hit track, and its free taps), a sound pack (SoundPacks.cs: the same
//   with the pack's sounds and taps), or none.  With no game's data the game's
//   sounds are a custom song's own hit track (song.ini Shot...) with UGCC's
//   ad-lib and taps over it, else UGCC's own; a custom song without a hit track
//   on the arcade's data sounds its marks through UGCC's track.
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
		const int FreeTapQuietMs = 200;                        // FreeTapDisableTimeAfterMark (both games)

		/// <summary>The player's choice: the game's own sounds (its set), the skin's (UGCC's), none.</summary>
		public enum Mode { Game = 0, Skin = 1, None = 2, Pack = 3 }

		readonly AudioSource track, track2, oneShot, sustain;
		readonly AudioClip trackClip;                          // the game's hit track (the song's own)
		AudioClip track2Clip;                                  // UGCC's rendered one
		readonly bool taps;                                    // the set has free-tap sounds
		bool missLatch;                                        // no free tap after a MISS until the next hit
		string label = "none";
		AudioClip bellClip;                                    // UGCC's sounds: the ad-lib one-shot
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

		public bool HasTrack { get { return trackClip != null || track2Clip != null; } }
		public bool HasSet { get { return se[(int)Se.TapGreat] != null; } }
		public bool Synth { get; private set; }
		public AudioClip TrackClip { get { return trackClip; } }
		/// <summary>(The log) free taps sounded so far.</summary>
		public int FreeTaps;
		/// <summary>What is playing, for the log ("the hit track + the set Ver.3 Set").</summary>
		public string Label { get { return label; } }

		/// <summary>`mode`: the game's own hit sounds (`set`: Wai Wai Party's 1..8 or 0 the song's own; the
		/// arcade's tap set by index), UGCC's (SynthHits: a track rendered from the chart's marks, played
		/// and muted like the arcade's), or none.  The arcade's hit track plays whatever the choice.</summary>
		public HitSounds(GameObject host, Game game, Song song, int slot, float vol, Mode mode, int set, SoundPack pack, Note[] notes, Note[] duals, int endMs, Func<int, int> bpmAt,
		                 bool autoSe = false, bool autoAdlib = false)
		{
			volume = vol;
			autoSe_ = autoSe;
			autoAdlib_ = autoAdlib;
			autoNotes = notes;
			track = host.AddComponent<AudioSource>();
			track2 = host.AddComponent<AudioSource>();
			oneShot = host.AddComponent<AudioSource>();
			sustain = host.AddComponent<AudioSource>();
			foreach (AudioSource a in new[] { track, track2, oneShot, sustain }) { a.playOnAwake = false; a.loop = false; }
			List<string> parts = new List<string>();
			// the arcade's hit track: always (a miss mutes it)
			string path = song.HitTrack[slot];
			if (!string.IsNullOrEmpty(path)) {
				try { trackClip = AudioLoad.Clip(path, "hit track"); } catch (Exception e) { Debug.LogWarning("hit track: " + e.Message); }
				if (trackClip != null) { track.clip = trackClip; track.volume = volume; parts.Add("the hit track"); }
			}
			if (mode == Mode.Pack && pack == null) mode = Mode.Skin;          // the pack is gone: UGCC's own
			bool noData = game != null && !game.HasData;
			// no game's data: the "game's sounds" are the song's own hit track with UGCC's ad-lib and taps over it,
			// or, for a song without one, UGCC's own
			if (mode == Mode.Game && noData && trackClip == null) mode = Mode.Skin;
			int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
			if (mode == Mode.Skin || mode == Mode.Pack) {
				SoundPack p = mode == Mode.Pack ? pack : null;
				OwnTrack(notes, duals, endMs, rate, bpmAt, p);
				OwnAdlibAndTaps(rate, p);
				parts.Add(p != null ? "the sound pack " + p.Name : "UGCC synthesized");
			} else if (mode == Mode.Game && noData) {
				OwnAdlibAndTaps(rate, null);
				parts.Add("UGCC's taps");
			} else if (mode == Mode.Game) {
				List<ArcadeSets.Set> arcade = ArcadeSets.Of(game);
				if (arcade.Count > 0) {
					ArcadeSets.Set a = arcade[Mathf.Clamp(set, 0, arcade.Count - 1)];
					LoadArcadeSet(game, a);
					parts.Add("the tap set " + a.Name);
				} else if (game.Info.Kind == GameKind.WaiWaiParty) {
					int k = set >= 1 && set <= Sets.Length ? set : song.Info.SeSet;
					if (k >= 1 && k <= Sets.Length) { LoadSet(game, Sets[k - 1]); parts.Add("sound set " + k); }
				}
				// a custom song with no hit track on the arcade's data: its marks sound through UGCC's track, the tap set over it
				if (trackClip == null && game.Info.Kind == GameKind.Arcade) {
					OwnTrack(notes, duals, endMs, rate, bpmAt, null);
					parts.Add("UGCC's track");
				}
			}
			taps = se[(int)Se.LTap] != null || se[(int)Se.RTap] != null;
			if (parts.Count > 0) label = string.Join(" + ", parts.ToArray());
		}

		/// <summary>UGCC's hit track: the chart's marks rendered with the skin's sounds or `p`'s, muted with the game's.</summary>
		void OwnTrack(Note[] notes, Note[] duals, int endMs, int rate, Func<int, int> bpmAt, SoundPack p)
		{
			track2Clip = SynthHits.RenderTrack(notes, duals, endMs, rate, bpmAt, p);
			track2.clip = track2Clip;
			track2.volume = volume;
			Synth = true;
		}

		/// <summary>UGCC's ad-lib bell and free taps (a press that hits no mark): `p`'s, else the skin's, else UGCC's own.</summary>
		void OwnAdlibAndTaps(int rate, SoundPack p)
		{
			float[] bell = SynthHits.Get(SynthHits.Voice.Adlib, rate, p);
			bellClip = AudioClip.Create("UGCC ad-lib", bell.Length, 1, rate, false);
			bellClip.SetData(bell, 0);
			se[(int)Se.LTap] = Clip((p != null ? p.Sound("tap_left.wav", rate) : null) ?? SynthHits.SkinTap(rate, false), rate, "tap_left");
			se[(int)Se.RTap] = Clip((p != null ? p.Sound("tap_right.wav", rate) : null) ?? SynthHits.SkinTap(rate, true), rate, "tap_right");
			seVol[(int)Se.LTap] = seVol[(int)Se.RTap] = 1f;
		}

		static AudioClip Clip(float[] s, int rate, string name)
		{
			if (s == null || s.Length == 0) return null;
			AudioClip c = AudioClip.Create(name, s.Length, 1, rate, false);
			c.SetData(s, 0);
			return c;
		}

		/// <summary>An arcade tap set: its ad-lib sound and the two free taps (sound/<name>.wav).</summary>
		void LoadArcadeSet(Game game, ArcadeSets.Set a)
		{
			Dictionary<string, float> vols = ReadVolumes(game.Find("sound/SEList.csv"));
			string[] names = { a.Adlib, a.RTap, a.LTap };
			Se[] ids = { Se.Adlib, Se.RTap, Se.LTap };
			for (int i = 0; i < 3; i++) {
				if (string.IsNullOrEmpty(names[i])) continue;
				string p = game.Find("sound/" + names[i] + ".wav");
				if (string.IsNullOrEmpty(p)) continue;
				try { se[(int)ids[i]] = AudioLoad.Clip(p, names[i]); } catch (Exception e) { Debug.LogWarning("tap sound " + names[i] + ": " + e.Message); }
				float v;
				seVol[(int)ids[i]] = vols.TryGetValue(names[i].ToLowerInvariant(), out v) ? v : 0.8f;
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
			track.volume = track2.volume = trackOn ? volume : 0f;
		}

		/// <summary>Start the hit tracks with the music (the same dsp instant, the same offset into the song).</summary>
		public void Schedule(double dspStart, double songOffsetSeconds)
		{
			Start(track, trackClip, dspStart, songOffsetSeconds);
			Start(track2, track2Clip, dspStart, songOffsetSeconds);
		}

		static void Start(AudioSource a, AudioClip c, double dspStart, double songOffsetSeconds)
		{
			if (c == null) return;
			a.Stop();
			a.time = (float)Math.Max(0.0, Math.Min(songOffsetSeconds, c.length - 0.01));
			if (songOffsetSeconds < c.length) a.PlayScheduled(dspStart);
		}

		public void Pause()
		{
			if (trackClip != null) track.Pause();
			if (track2Clip != null) track2.Pause();
			sustain.Stop();
			susOn = false;
			susFadeLeft = -1f;
		}

		public void Stop()
		{
			track.Stop();
			track2.Stop();
			oneShot.Stop();
			sustain.Stop();
			susOn = false;
		}

		/// <summary>One judgement event of the core.</summary>
		public void OnEvent(CoreEvent e, Note n, bool hasPartner)
		{
			bool miss = (e.Kind == 0 && e.Result == Judgement.Miss) || e.Kind == 2;
			if (e.Kind != 1 && e.Adlib == 0) missLatch = miss;           // the free taps: quiet after a MISS until a hit
			if (autoSe_) {
				// the chart plays the marks' sounds (Tick); a player's AD-LIB hit still sounds, unless PERFECT PLAYER plays them all
				if (!autoAdlib_ && e.Kind == 0 && e.Adlib != 0 && !miss) {
					if (bellClip != null) oneShot.PlayOneShot(bellClip, volume);
					else Play(Se.Adlib);
				}
				return;
			}
			if (HasTrack) {
				if (miss && e.Adlib == 0) trackOn = false;                 // a missed ad-lib costs nothing
				else if (!miss) trackOn = true;
				track.volume = track2.volume = trackOn ? volume : 0f;
			}
			if (e.Kind == 0 && e.Adlib != 0 && !miss) {                    // the ad-lib's sound: UGCC's bell, the set's
				if (bellClip != null) oneShot.PlayOneShot(bellClip, volume);
				else Play(Se.Adlib);
				return;
			}
			if (HasTrack) return;                                          // the marks sound through the track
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

		/// <summary>A press: a free tap (no mark took it) sounds its side's tap -- not within 200 ms of a
		/// judgement (`lastJudgeMs`), nor after a MISS until the next hit (both games' rules).</summary>
		public void OnPress(bool left, bool right, int tMs, bool tookAMark, int lastJudgeMs)
		{
			if (!taps || tookAMark || missLatch || autoSe_) return;
			if (tMs - lastJudgeMs < FreeTapQuietMs) return;
			if (right) Play(Se.RTap);
			if (left) Play(Se.LTap);
			FreeTaps++;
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
					else Play(Se.Adlib);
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
			UnityEngine.Object.Destroy(track2);
			UnityEngine.Object.Destroy(oneShot);
			UnityEngine.Object.Destroy(sustain);
			if (trackClip != null) UnityEngine.Object.Destroy(trackClip);
			if (track2Clip != null) UnityEngine.Object.Destroy(track2Clip);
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
