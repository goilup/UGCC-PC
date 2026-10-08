// StageEditorTransport.cs -- playing the song in the editor as in a video
// editor.  The yellow line is the MARKER: it moves only when you move it (a
// click on the timeline, Home, the arrow keys).  Play from marker (Shift+Space)
// always starts there; Play / Pause (Space) pauses where the song got to -- a
// white PAUSED line -- and goes on from there, until the marker is moved; Stop
// (Esc) goes back to the marker.  Home takes the marker to the song's very
// start; I and O mark a part to loop (or Shift+drag on the timeline's ruler) and
// L turns the loop on and off.  A row of buttons over the timeline of CHART,
// COURSE & CAMERA and STAGE does the same, each with its key on it.  The chart's
// hit track (the arcade's SHOT sound: the author's own file, or one made from the
// chart) plays with the music as the game plays it, in place of the note ticks.
using System;
using System.IO;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		double loopFrom = double.NaN, loopTo = double.NaN, loopAnchor;
		bool loopOn;
		double playPos = double.NaN, pausedMarker = double.NaN;   // where a pause left the song, and the marker then

		bool HasLoop { get { return !double.IsNaN(loopFrom) && !double.IsNaN(loopTo) && loopTo > loopFrom + 1e-6; } }

		/// <summary>Paused: Space goes on from playPos (while the marker has not been moved since).</summary>
		bool Paused { get { return !audio.Playing && !double.IsNaN(playPos) && Math.Abs(cursorBeat - pausedMarker) < 1e-9; } }

		bool pvAtMarker;                                          // paused, the previews show the marker (else the pause)

		/// <summary>The beat the previews (the 3D view, the map, the height view) show: the playhead while playing; paused,
		/// the pause (or the marker, by the preview's toggle); else the marker.</summary>
		double ShownBeat { get { return audio.Playing ? playBeat : Paused && !pvAtMarker ? playPos : cursorBeat; } }

		/// <summary>The song's very start: the beat at the music's first sample.</summary>
		double SongStartBeat { get { return p.BeatAt(0); } }

		static string BarBeat(double b)
		{
			double bar = Math.Floor(b / 4) + 1, beat = b - Math.Floor(b / 4) * 4 + 1;
			return "bar " + bar + ", beat " + beat.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
		}

		/// <summary>The transport's row of buttons at the top of `tl`, each with its key; returns what is left of it for
		/// the timeline.</summary>
		Rect Transport(Rect tl)
		{
			float h = 34 * u, gap = 6 * u, x = tl.x;
			bool music = audio.Clip != null;
			Ui.RoundRect(new Rect(tl.x, tl.y, tl.width, h), 8 * u, new Color(0.05f, 0.06f, 0.14f, 0.92f), new Color(0.08f, 0.09f, 0.2f, 0.92f));
			if (Button(new Rect(x, tl.y, 300 * u, h), "Play from marker  (Shift+Space)", false, music)) PlayFromMarker();
			x += 300 * u + gap;
			if (Button(new Rect(x, tl.y, 170 * u, h), audio.Playing ? "Pause  (Space)" : Paused ? "Resume  (Space)" : "Play  (Space)", audio.Playing, music)) PlayPause();
			x += 170 * u + gap;
			if (Button(new Rect(x, tl.y, 130 * u, h), "Stop  (Esc)", false, audio.Playing || Paused)) StopToMarker();
			x += 130 * u + gap;
			if (Button(new Rect(x, tl.y, 170 * u, h), "To the start  (Home)")) ToStart();
			x += 170 * u + 4 * gap;
			if (Button(new Rect(x, tl.y, 110 * u, h), "Loop  (L)", loopOn && HasLoop, HasLoop)) ToggleLoopRegion();
			x += 110 * u + gap;
			if (Button(new Rect(x, tl.y, 150 * u, h), "Loop start  (I)")) SetLoopStart();
			x += 150 * u + gap;
			if (Button(new Rect(x, tl.y, 150 * u, h), "Loop end  (O)")) SetLoopEnd();
			x += 150 * u + 2 * gap;
			// where the marker is (and where the song was paused); the loop
			string where = "Marker: " + BarBeat(cursorBeat) + (audio.Playing ? "   Playing: " + BarBeat(playBeat) : Paused ? "   Paused: " + BarBeat(playPos) : "");
			string loop = HasLoop ? "Loop: " + BarBeat(loopFrom) + " to " + BarBeat(loopTo) + (loopOn ? "" : " (off)") : "";
			float rest = tl.xMax - x - 8 * u;
			Ui.Fit(new Rect(x, tl.y, rest, h * 0.5f + 2 * u), where, 14 * u, Theme.PanelText, TextAnchor.MiddleRight, true);
			if (loop.Length > 0) Ui.Fit(new Rect(x, tl.y + h * 0.5f, rest, h * 0.5f), loop, 13 * u, loopOn ? Theme.PanelText : Theme.PanelLabel, TextAnchor.MiddleRight);
			return new Rect(tl.x, tl.y + h + gap, tl.width, tl.height - h - gap);
		}

		/// <summary>Space: play (from where a pause left the song, else from the marker -- from the loop's start when the
		/// loop is on and that is outside it), or pause where the song has got to.</summary>
		void PlayPause()
		{
			if (audio.Playing) { StopPlayback(false); return; }
			double from = Paused ? playPos : cursorBeat;
			if (loopOn && HasLoop && (from < loopFrom - 1e-6 || from >= loopTo - 1e-6)) from = loopFrom;
			StartPlayback(from);
		}

		/// <summary>Shift+Space: play from the marker, always (playing or not).</summary>
		void PlayFromMarker()
		{
			double from = cursorBeat;
			if (loopOn && HasLoop && (from < loopFrom - 1e-6 || from >= loopTo - 1e-6)) from = loopFrom;
			StartPlayback(from);
		}

		/// <summary>Esc: stop, and back to the marker (the next Space plays from it).</summary>
		void StopToMarker()
		{
			StopPlayback(true);
			playPos = double.NaN;
		}

		/// <summary>Home: the marker to the song's very start (and play from there if playing).</summary>
		void ToStart()
		{
			cursorBeat = SongStartBeat;
			playPos = double.NaN;
			viewStart = cursorBeat - viewBeats * 0.05;
			if (audio.Playing) StartPlayback(cursorBeat);
		}

		void SetLoopStart()
		{
			loopFrom = cursorBeat;
			if (double.IsNaN(loopTo) || loopTo <= loopFrom + 1e-6) loopTo = loopFrom + 4;
			loopOn = true;
			Say("The loop is " + BarBeat(loopFrom) + " to " + BarBeat(loopTo) + ". L turns it off.");
		}

		void SetLoopEnd()
		{
			loopTo = cursorBeat;
			if (double.IsNaN(loopFrom) || loopFrom >= loopTo - 1e-6) loopFrom = Math.Max(SongStartBeat, loopTo - 4);
			if (loopTo <= loopFrom + 1e-6) loopTo = loopFrom + 4;
			loopOn = true;
			Say("The loop is " + BarBeat(loopFrom) + " to " + BarBeat(loopTo) + ". L turns it off.");
		}

		void ToggleLoopRegion()
		{
			if (!HasLoop) { Say("Mark a part to loop first: I at its start, O at its end (or Shift+drag on the ruler).", true); return; }
			loopOn = !loopOn;
			Say(loopOn ? "Looping " + BarBeat(loopFrom) + " to " + BarBeat(loopTo) + "." : "Not looping.");
			if (loopOn && !audio.Playing) PlayPause();
		}

		/// <summary>The loop round a span (a camera key's shot: from a beat before it), on.</summary>
		void LoopSpan(double from, double to)
		{
			loopFrom = Math.Max(SongStartBeat, from);
			loopTo = to;
			loopOn = true;
			if (!audio.Playing || playBeat < loopFrom || playBeat >= loopTo) StartPlayback(loopFrom);
		}

		/// <summary>Each frame while playing: round the loop.</summary>
		void LoopUpdate()
		{
			if (audio.Playing && recording && !double.IsNaN(recTo) && playBeat >= recTo + 0.25) { StopPlayback(true); return; }   // the loop's part recorded
			if (!audio.Playing || recording || !loopOn || !HasLoop) return;
			if (playBeat >= loopTo) StartPlayback(loopFrom);
		}

		/// <summary>The transport's keys (every tab); true when one was used.</summary>
		bool TransportKeys(Ev e)
		{
			bool ctrl = e.control || e.command;
			if (ctrl || e.alt) return false;
			switch (e.keyCode) {
			case KeyCode.Space: if (e.shift) PlayFromMarker(); else PlayPause(); e.Use(); return true;
			case KeyCode.Escape: if (!audio.Playing && !Paused) return false; StopToMarker(); e.Use(); return true;
			case KeyCode.Home: ToStart(); e.Use(); return true;
			case KeyCode.I: if (page == Page.Song) return false; SetLoopStart(); e.Use(); return true;
			case KeyCode.O: if (page == Page.Song) return false; SetLoopEnd(); e.Use(); return true;
			case KeyCode.L:
				if (page == Page.Course && KeysCamera && selKey >= 0) return false;      // (the camera key's own loop)
				if (page == Page.Song) return false;
				if (!HasLoop) { Say("Mark a part to loop first: I at its start, O at its end (or Shift+drag on the ruler).", true); e.Use(); return true; }
				ToggleLoopRegion();
				e.Use();
				return true;
			}
			return false;
		}

		// ---- the ruler: Shift+drag marks the loop ------------------------------------------------------------

		/// <summary>The loop on the timeline: shaded on the ruler (bright while on), its ends marked.</summary>
		void DrawLoop(Rect r, float rulerH)
		{
			if (!HasLoop) return;
			float a = Mathf.Max(r.x, BeatX(loopFrom)), b = Mathf.Min(r.xMax, BeatX(loopTo));
			if (b <= a) return;
			Ui.Fill(new Rect(a, r.y, b - a, rulerH), Theme.A(new Color(0.35f, 1f, 0.6f), loopOn ? 0.45f : 0.16f));
			if (loopOn) Ui.Fill(new Rect(a, r.y + rulerH, b - a, r.height - rulerH), Theme.A(new Color(0.35f, 1f, 0.6f), 0.06f));
			Color edge = Theme.A(new Color(0.35f, 1f, 0.6f), loopOn ? 0.95f : 0.4f);
			if (BeatX(loopFrom) >= r.x) Ui.Fill(new Rect(BeatX(loopFrom) - 1, r.y, 2, r.height), edge);
			if (BeatX(loopTo) <= r.xMax) Ui.Fill(new Rect(BeatX(loopTo) - 1, r.y, 2, r.height), edge);
		}

		// ---- the hit track while playing --------------------------------------------------------------------

		AudioClip trackClip;
		string trackKey = "";

		/// <summary>The chart's hit track to play with the music: the author's file, or one made from the chart as
		/// built ("make", with the project's sound pack); null for none (and while recording, or on SONG).</summary>
		AudioClip PlaybackTrack()
		{
			if (p == null || recording || page == Page.Song || p.Charts[diff] == null) return null;
			string sh = p.Shot(diff), key;
			if (sh.Length == 0) return null;
			if (sh == "make") {
				if (pvChart == null || pvDiff != diff) return null;
				// made again only when what it sounds changes (the notes, the tempo, the sounds): a rebuild for the
				// camera or the stage keeps it
				key = "make|" + diff + "|" + p.ShotSounds + "|" + NotesSig();
				if (key == trackKey) return trackClip;
			} else {
				string path = p.ShotPath(diff);
				DateTime t;
				try { t = File.GetLastWriteTimeUtc(path); } catch (Exception) { t = DateTime.MinValue; }
				key = path + "|" + t.Ticks;
				if (key == trackKey) return trackClip;
			}
			FreeTrack();
			trackKey = key;
			try {
				if (sh == "make") {
					Note[] notes = pvChart.Notes(), duals = pvChart.Duals();
					int endMs = Math.Max(pvChart.Info.EndMs, pvChart.Info.LastNoteMs + 1000);
					trackClip = SynthHits.RenderTrack(notes, duals, endMs, 44100, pvChart.BpmAt, SoundPack.Find(p.ShotSounds));
				} else {
					string path = p.ShotPath(diff);
					if (!File.Exists(path)) { Say("The hit track " + p.Shot(diff) + " isn't there.", true); return null; }
					trackClip = AudioLoad.Clip(path, "editor hit track");
				}
			} catch (Exception e) {
				Say("Couldn't play the hit track: " + e.Message, true);
				trackClip = null;
			}
			return trackClip;
		}

		Chart sigOf;
		string sigVal = "";

		/// <summary>What a made hit track sounds, in a word: a hash of the built chart's notes (time, end, type, the DUAL
		/// partners, AD-LIB) and of the tempo.</summary>
		string NotesSig()
		{
			if (pvChart == null) return "";
			if (sigOf == pvChart) return sigVal;
			ulong h = 1469598103934665603UL;
			Action<long> mix = v => { h ^= (ulong)v; h *= 1099511628211UL; };
			foreach (Note n in pvChart.Notes()) { mix(n.TimeMs); mix(n.EndMs); mix(n.Type); mix(n.Dual); mix(n.IsAdlib ? 1 : 0); }
			mix(pvChart.Info.DualCount);
			mix((long)Math.Round(p.Offset * 1000));
			foreach (double b in p.TempoBeat) mix((long)Math.Round(b * 1000));
			foreach (int b in p.TempoBpm) mix(b);
			sigOf = pvChart;
			sigVal = h.ToString("x16");
			return sigVal;
		}

		/// <summary>After a build: a made hit track made now, not when Space is pressed (it takes a moment).</summary>
		void PrepareTrack()
		{
			if (p != null && !audio.Playing && page != Page.Song && p.Charts[diff] != null && p.Shot(diff) == "make") PlaybackTrack();
		}

		void FreeTrack()
		{
			if (audio != null && audio.Track == trackClip) audio.Track = null;
			if (trackClip != null) UnityEngine.Object.Destroy(trackClip);
			trackClip = null;
			trackKey = "";
		}
	}
}
