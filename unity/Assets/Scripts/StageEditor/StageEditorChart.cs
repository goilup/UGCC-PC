// StageEditorChart.cs -- the stage editor's CHART tab: the timeline (the
// music's waveform under a beat grid, one lane of notes, the sustains as
// bars), the notes painted with the mouse and keys or recorded by playing
// them with the game's controls, the selected note's settings, the checks,
// and a preview of the stage at the cursor: the chart's own course seen
// through its own camera in the 1:1 view, as the game will show it.
using System;
using System.Collections.Generic;
using UnityEngine;
using Ugcc.Core;
using Ev = UnityEngine.Event;
using CoreCamera = Ugcc.Core.Camera;
using CoreInput = Ugcc.Core.Input;

namespace Ugcc
{
	public sealed partial class StageEditor
	{
		const int ToolSelect = 0, ToolAdlib = -1;
		static readonly int[] Snaps = { 1, 2, 3, 4, 6, 8, 12, 16, 24 };
		static readonly int[] ToolOrder = { ToolSelect, EdType.Hit, EdType.Slide, EdType.Hold, EdType.Critical, EdType.Scratch, EdType.Beat, EdType.SlideHold, EdType.DualHold, ToolAdlib, EdType.Multi };
		static readonly string[] ToolKeys = { "V", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };

		int diffAt = 2;
		/// <summary>The difficulty shown; the project's course, camera and stage are its (a difficulty can have its own).</summary>
		int diff { get { return diffAt; } set { diffAt = value; if (p != null) p.ActiveDiff = value; } }
		double cursorBeat, viewStart = -2, viewBeats = 16;
		int tool = EdType.Hit;
		float toolDir = 90f;
		readonly HashSet<EdNote> sel = new HashSet<EdNote>();
		List<EdNote> clipboard = new List<EdNote>();
		bool recording;

		List<EdNote> Notes { get { return p != null ? p.Charts[diff] : null; } }
		int Snap { get { return Math.Max(1, st.editorSnap); } }
		double SnapBeat(double b) { return Math.Round(b * Snap) / Snap; }

		string ChartLegend()
		{
			return recording ? "RECORDING: play the notes with your game controls. Esc stops." :
			       "Click the waveform: move the marker    Space: play / pause    Shift+Space: play from the marker    Esc: stop    1-9, 0: note type    V: select    QWE AD ZXC: arrow    Tab: record from the marker";
		}

		// ---- the tab ---------------------------------------------------------------------------------

		void ChartTab(Rect area)
		{
			float bar = 52 * u;
			Toolbar(new Rect(area.x, area.y, area.width, bar));
			Tools(new Rect(area.x, area.y + bar + 8 * u, area.width, bar));
			float tlH = Mathf.Min(260 * u, area.height * 0.34f);
			Rect tl = new Rect(area.x, area.yMax - tlH, area.width, tlH);
			float midY = area.y + 2 * bar + 24 * u, midH = tl.y - midY - 12 * u;
			float pvS = Mathf.Min(midH, area.width * 0.5f);
			Rect pv = new Rect(area.x, midY, pvS, pvS);
			Rect side = new Rect(pv.xMax + 16 * u, midY, area.xMax - pv.xMax - 16 * u, midH);
			if (Notes == null) {
				Panel(new Rect(area.x, midY, area.width, midH + 12 * u + tlH));
				Ui.Text(new Rect(area.x, midY + 60 * u, area.width, 50 * u), "No " + DiffName(diff) + " chart yet.", 30 * u, Theme.PanelText, TextAnchor.MiddleCenter, true);
				if (Button(new Rect(area.center.x - 470 * u, midY + 130 * u, 300 * u, 56 * u), "Start empty")) {
					Changing();
					p.Charts[diff] = new List<EdNote>();
					if (p.Level[diff] <= 0) p.Level[diff] = new[] { 2, 5, 8, 11 }[diff];
					Changed();
				}
				if (Button(new Rect(area.center.x - 150 * u, midY + 130 * u, 300 * u, 56 * u), "From the music", false, audio.Clip != null)) AutoChart(diff, false);
				int harder = HarderSource(diff);
				if (Button(new Rect(area.center.x + 170 * u, midY + 130 * u, 300 * u, 56 * u), harder >= 0 ? "From " + DiffName(harder) : "From a harder chart", false, harder >= 0)) DeriveChart(diff);
				Ui.Para(new Rect(area.x + 40 * u, midY + 206 * u, area.width - 80 * u, 60 * u), "Start with an empty chart, let the editor draft one from the music, or simplify a harder chart. Then play it and change whatever you like.", 18 * u, Theme.PanelLabel, TextAnchor.UpperCenter);
				return;
			}
			Preview(pv);
			Inspector(side);
			double from = viewStart;
			Timeline(Transport(tl), from, viewBeats, true);
		}

		void Toolbar(Rect r)
		{
			float x = r.x;
			for (int d = 0; d < 4; d++) {
				string label = DiffName(d) + (p.Charts[d] != null ? "  " + p.Level[d] : "  +");
				if (Tab(new Rect(x, r.y, 150 * u, r.height), label, d == diff)) { diff = d; sel.Clear(); }
				x += 156 * u;
			}
			x += 20 * u;
			if (Button(new Rect(x, r.y, 150 * u, r.height), recording ? "RECORDING" : "PAINT", !recording)) { if (recording) StopPlayback(false); }
			x += 156 * u;
			if (Button(new Rect(x, r.y, 150 * u, r.height), "RECORD", recording, Notes != null && audio.Clip != null)) { if (!recording) StartRecording(); }
			x += 176 * u;
			Label(new Rect(x, r.y, 70 * u, r.height), "GRID", true);
			x += 64 * u;
			foreach (int s in Snaps) {
				if (Button(new Rect(x, r.y + 4 * u, 56 * u, r.height - 8 * u), "1/" + s, s == Snap)) { st.editorSnap = s; SaveSt(); }
				x += 60 * u;
			}
			x += 16 * u;
			if (x + 280 * u < r.xMax) {
				if (Button(new Rect(x, r.y, 136 * u, r.height), "Ticks", st.editorTicks)) { st.editorTicks = !st.editorTicks; SaveSt(); }
				if (Button(new Rect(x + 142 * u, r.y, 136 * u, r.height), "Metronome", st.editorMetronome)) { st.editorMetronome = !st.editorMetronome; SaveSt(); }
			}
		}

		void Tools(Rect r)
		{
			float x = r.x, w = Mathf.Min(150 * u, (r.width - 10 * 6 * u) / ToolOrder.Length);
			for (int i = 0; i < ToolOrder.Length; i++) {
				int t = ToolOrder[i];
				string name = t == ToolSelect ? "SELECT" : t == ToolAdlib ? "AD-LIB" : EdType.Label(t);
				Rect b = new Rect(x, r.y, w, r.height);
				if (Button(b, name, tool == t)) tool = t;
				if (t != ToolSelect) Ui.Fill(new Rect(b.x + 6 * u, b.yMax - 6 * u, b.width - 12 * u, 3 * u), TypeColor(t == ToolAdlib ? EdType.Hit : t, t == ToolAdlib));
				Ui.Text(new Rect(b.x + 4 * u, b.y + 2 * u, 20 * u, 16 * u), ToolKeys[i], 13 * u, Theme.A(Theme.TabOffText, 0.6f), TextAnchor.UpperLeft);
				x += w + 6 * u;
			}
		}

		// ---- colours and glyphs ------------------------------------------------------------------------

		static Color TypeColor(int t, bool adlib)
		{
			if (adlib) return Theme.Adlib;
			switch (t) {
			case EdType.Slide: return Theme.Slide;
			case EdType.Hold: return Theme.Hold;
			case EdType.Scratch: return Theme.Scratch;
			case EdType.Beat: return Theme.Beat;
			case EdType.Critical: return Theme.Critical;
			case EdType.SlideHold: return Theme.SlideHold;
			case EdType.DualHold: return Theme.DualHold;
			default: return Theme.Hit;
			}
		}

		/// <summary>A direction on screen (0 up, clockwise) as a GUI vector (y down).</summary>
		static Vector2 DirVec(float deg)
		{
			float r = deg * Mathf.Deg2Rad;
			return new Vector2(Mathf.Sin(r), -Mathf.Cos(r));
		}

		void Arrow(Vector2 c, float deg, float len, Color col, float t)
		{
			Vector2 d = DirVec(deg), n = new Vector2(-d.y, d.x), tip = c + d * len;
			Ui.Line(c, tip, col, t);
			Ui.Triangle(tip + d * t * 1.5f, tip - d * t * 2.5f + n * t * 2.2f, tip - d * t * 2.5f - n * t * 2.2f, col);
		}

		void Glyph(EdNote n, Vector2 c, float s, bool selected)
		{
			if (n.Fake) {
				// a fake note: the note faded, an F over it (it is scenery, not judged)
				if (selected) Ui.Ring(c, s * 1.45f, 2.5f * u, Color.white, 24);
				using (Ui.Fade(0.4f)) GlyphShape(n, c, s);
				Ui.Text(new Rect(c.x - s, c.y - s * 2.4f, 2 * s, s * 1.2f), "F", s * 0.9f, Theme.A(Color.white, 0.85f), TextAnchor.MiddleCenter, true);
				return;
			}
			if (selected) Ui.Ring(c, s * 1.45f, 2.5f * u, Color.white, 24);
			GlyphShape(n, c, s);
		}

		void GlyphShape(EdNote n, Vector2 c, float s)
		{
			Color col = NoteColor(n);
			if (n.Adlib) {
				Ui.Ring(c, s * 0.8f, 2f * u, Theme.A(col, 0.75f), 20);
				Ui.Text(new Rect(c.x - s, c.y - s, 2 * s, 2 * s), "A", s * 0.9f, Theme.A(col, 0.9f), TextAnchor.MiddleCenter, true);
				return;
			}
			switch (n.Type) {
			case EdType.Slide:
			case EdType.SlideHold:
				Ui.Quad(c + new Vector2(0, -s), c + new Vector2(s, 0), c + new Vector2(0, s), c + new Vector2(-s, 0), col, col, col, col);
				Arrow(c, n.Dir, s * 1.7f, Color.white, 2.5f * u);
				if (n.Dual) Arrow(c, n.Dir2, s * 1.7f, Theme.A(Color.white, 0.8f), 2.5f * u);
				break;
			case EdType.Critical:
				Ui.Disc(c, s * 1.1f, col, 24);
				Ui.Ring(c, s * 1.1f, 2f * u, Color.white, 24);
				break;
			case EdType.Hit:
				Ui.Ring(c, s * 0.9f, 3f * u, col, 24);
				Ui.Disc(c, s * 0.4f, col, 16);
				break;
			case EdType.Multi:
				for (int k = 0; k < Math.Min(n.Hits, 16); k++) Ui.Disc(c + new Vector2(k * s * 0.9f, 0), s * 0.45f, col, 12);
				break;
			default:
				Ui.Disc(c, s * 0.9f, col, 20);
				Ui.Ring(c, s * 0.9f, 1.5f * u, Theme.A(Color.white, 0.6f), 20);
				break;
			}
		}

		// ---- the timeline --------------------------------------------------------------------------------

		enum Drag { None, Place, Move, Length, Box, Pan, Seek, Loop }
		Drag drag;
		Vector2 dragFrom;
		double dragBeat0;
		EdNote dragNote;
		readonly Dictionary<EdNote, double> dragOrig = new Dictionary<EdNote, double>();
		bool dragChanged;
		Rect tlRect;
		double tlFrom, tlBeats;

		float BeatX(double b) { return tlRect.x + (float)((b - tlFrom) / tlBeats * tlRect.width); }
		double XBeat(float x) { return tlFrom + (x - tlRect.x) / tlRect.width * tlBeats; }
		float LaneY { get { return tlRect.y + tlRect.height * 0.7f; } }
		float GlyphS { get { return Mathf.Clamp(tlRect.height * 0.075f, 9 * u, 16 * u); } }

		/// <summary>The waveform under the beat grid, from `from` for `beats`; with `edit` the notes and the mouse's tools.</summary>
		void Timeline(Rect r, double from, double beats, bool edit)
		{
			tlRect = r;
			tlFrom = from;
			tlBeats = beats;
			Ui.RoundRect(r, 8 * u, new Color(0.05f, 0.06f, 0.14f, 0.96f), new Color(0.09f, 0.1f, 0.22f, 0.96f));
			Ui.RoundFrame(r, 8 * u, Theme.PanelFrame, 1.5f * u);
			float rulerH = 26 * u;
			Rect ruler = new Rect(r.x, r.y, r.width, rulerH);
			Ui.Fill(ruler, Theme.A(Color.black, 0.3f));

			// the song's preview stretch, shaded in the ruler
			if (!double.IsNaN(p.PreviewFrom) && !double.IsNaN(p.PreviewTo)) {
				float a = Mathf.Max(r.x, BeatX(p.PreviewFrom)), b = Mathf.Min(r.xMax, BeatX(p.PreviewTo));
				if (b > a) Ui.Fill(new Rect(a, r.y, b - a, rulerH), Theme.A(Theme.Accent, 0.25f));
			}

			// the song's sections, named in the ruler
			foreach (Section sec in p.Sections) {
				float sx = BeatX(sec.Beat);
				if (sx < r.x || sx > r.xMax) continue;
				Ui.Fill(new Rect(sx - 1, r.y, 2, rulerH), Theme.A(Color.white, 0.85f));
				Ui.Fill(new Rect(sx - 1, r.y + rulerH, 2, 18 * u), Theme.A(Color.white, 0.85f));
				if (r.xMax - sx > 40 * u) Ui.Fit(new Rect(sx + 4 * u, r.y + rulerH + 1 * u, Mathf.Min(160 * u, r.xMax - sx - 8 * u), 16 * u), sec.Name.ToUpperInvariant(), 12 * u, Theme.A(Color.white, 0.85f), TextAnchor.UpperLeft, true);
			}

			// the waveform
			float wy = r.y + rulerH + 6 * u, wh = (edit ? LaneY - 20 * u : r.yMax - 6 * u) - wy;
			if (audio.Peaks.Length > 0 && wh > 4) {
				float mid = wy + wh * 0.5f;
				for (float x = r.x; x < r.xMax; x += 2f) {
					double b0 = XBeat(x), b1 = XBeat(x + 2f);
					int k0 = (int)(p.MsAt(b0) / 1000.0 * EditorAudio.PeakRate), k1 = (int)(p.MsAt(b1) / 1000.0 * EditorAudio.PeakRate);
					float v = 0f;
					for (int k = Math.Max(0, k0); k <= k1 && k < audio.Peaks.Length; k++) v = Math.Max(v, audio.Peaks[k]);
					if (v > 0.002f) Ui.Fill(new Rect(x, mid - v * wh * 0.5f, 1.6f, v * wh), new Color(0.35f, 0.75f, 0.95f, 0.45f));
				}
			}

			// the grid: bars, beats, the grid's divisions
			int sub = edit ? Snap : 1;
			double pxPerBeat = r.width / beats;
			if (pxPerBeat / sub < 6) sub = 1;
			double first = Math.Floor(from * sub) / sub;
			for (double b = first; b <= from + beats; b += 1.0 / sub) {
				float x = BeatX(b);
				if (x < r.x) continue;
				bool isBeat = Math.Abs(b - Math.Round(b)) < 1e-6, isBar = isBeat && Mod(Math.Round(b), 4) == 0;
				Color c = isBar ? Theme.A(Color.white, 0.55f) : isBeat ? Theme.A(Color.white, 0.25f) : Theme.A(Color.white, 0.1f);
				Ui.Fill(new Rect(x - (isBar ? 1f : 0.5f), r.y + rulerH, isBar ? 2f : 1f, r.height - rulerH), c);
				if (isBar && pxPerBeat * 4 > 40 * u && x + 34 * u < r.xMax)
					Ui.Text(new Rect(x + 4 * u, r.y, 80 * u, rulerH), (Math.Round(b) / 4 + 1).ToString("0"), 15 * u, Theme.A(Color.white, 0.8f), TextAnchor.MiddleLeft, true);
			}
			DrawLoop(r, rulerH);

			// tempo changes
			for (int i = 1; i < p.TempoBeat.Count; i++) {
				float x = BeatX(p.TempoBeat[i]);
				if (x < r.x || x > r.xMax) continue;
				Ui.Fill(new Rect(x - 1, r.y, 2, r.height), Theme.A(Theme.Accent, 0.8f));
				if (r.xMax - x > 70 * u) Ui.Text(new Rect(x + 3 * u, r.y + rulerH, 120 * u, 18 * u), p.TempoBpm[i] + " BPM", 13 * u, Theme.Accent, TextAnchor.UpperLeft, true);
			}

			if (edit && Notes != null) DrawNotes(r);

			// the marker (yellow: where Play from marker starts), and the playhead -- or, paused, where Space goes on
			// from (white) -- each named by a tag under the ruler
			float cx = BeatX(cursorBeat), tagY = r.y + rulerH + 2 * u;
			if (cx >= r.x && cx <= r.xMax) {
				Ui.Fill(new Rect(cx - 1.5f * u, r.y, 3 * u, r.height), Theme.A(Theme.Accent, 0.95f));
				Ui.Triangle(new Vector2(cx - 8 * u, r.y), new Vector2(cx + 8 * u, r.y), new Vector2(cx, r.y + 12 * u), Theme.Accent);
				LineTag(new Rect(cx + 3 * u, tagY, 74 * u, 17 * u), "MARKER", Theme.Accent, r);
			}
			// recording: where the notes are kept from (and, the loop's part, to)
			if (recording) {
				float rx = BeatX(recFrom);
				if (rx >= r.x && rx <= r.xMax) LineTag(new Rect(rx + 3 * u, tagY + 20 * u, 74 * u, 17 * u), "REC", Theme.Error, r);
				if (!double.IsNaN(recTo)) {
					float ex = BeatX(recTo);
					if (ex >= r.x && ex <= r.xMax) {
						Ui.Fill(new Rect(ex - 1f, r.y, 2f, r.height), Theme.A(Theme.Error, 0.9f));
						LineTag(new Rect(ex + 3 * u, tagY + 20 * u, 74 * u, 17 * u), "REC END", Theme.Error, r);
					}
				}
			}
			if (audio.Playing || Paused) {
				float px = BeatX(audio.Playing ? playBeat : playPos);
				if (px >= r.x && px <= r.xMax) {
					Ui.Fill(new Rect(px - 1f, r.y, 2f, r.height), recording ? Theme.Error : Color.white);
					if (!audio.Playing) LineTag(new Rect(px + 3 * u, tagY + 20 * u, 74 * u, 17 * u), "PAUSED", Color.white, r);
				}
			}
			if (drag == Drag.Box) {
				Rect box = BoxRect(Ev.current.mousePosition);
				Ui.Fill(box, Theme.A(Color.white, 0.12f));
				Ui.Frame(box, Theme.A(Color.white, 0.6f), 1f);
			}
			tlRuler = ruler;
			TimelineMouse(Ev.current, r, ruler, edit);
		}

		void DrawNotes(Rect r)
		{
			float y = LaneY, s = GlyphS;
			List<EdNote> notes = Notes;
			// the sustains first, under the heads
			foreach (EdNote n in notes) {
				if (!n.PlaysSustained || n.EndBeat < tlFrom || n.Beat > tlFrom + tlBeats) continue;   // (an AD-LIB is a tap, whatever its type)
				float a = Mathf.Max(r.x, BeatX(n.Beat)), b = Mathf.Min(r.xMax, BeatX(n.EndBeat));
				Color col = NoteColor(n);
				float bh = n.Type == EdType.DualHold ? s * 1.1f : s * 0.7f;
				Ui.Fill(new Rect(a, y - bh * 0.5f, b - a, bh), Theme.A(col, 0.55f));
				if (n.Type == EdType.DualHold) Ui.Fill(new Rect(a, y - 1f, b - a, 2f), Theme.A(Color.black, 0.5f));
				if (BeatX(n.EndBeat) <= r.xMax) Ui.Fill(new Rect(BeatX(n.EndBeat) - 2 * u, y - bh * 0.7f, 4 * u, bh * 1.4f), col);
			}
			foreach (EdNote n in notes) {
				if (n.Beat < tlFrom - 1 || n.Beat > tlFrom + tlBeats + 1) continue;
				float x = BeatX(n.Beat);
				if (x < r.x - s || x > r.xMax + s) continue;
				Glyph(n, new Vector2(x, y), s, sel.Contains(n));
			}
		}

		Rect BoxRect(Vector2 m)
		{
			return Rect.MinMaxRect(Mathf.Min(dragFrom.x, m.x), Mathf.Min(dragFrom.y, m.y), Mathf.Max(dragFrom.x, m.x), Mathf.Max(dragFrom.y, m.y));
		}

		/// <summary>The note under the mouse; `end`: on a sustain's end (its length's handle).</summary>
		EdNote NoteAt(Vector2 m, out bool end)
		{
			end = false;
			if (Notes == null) return null;
			float s = GlyphS, best = s * 1.5f;
			EdNote hit = null;
			foreach (EdNote n in Notes) {
				if (n.PlaysSustained) {
					float ex = BeatX(n.EndBeat);
					if (Mathf.Abs(m.x - ex) < 7 * u && Mathf.Abs(m.y - LaneY) < s * 1.2f && ex - BeatX(n.Beat) > 10 * u) { end = true; return n; }
				}
				float d = Vector2.Distance(m, new Vector2(BeatX(n.Beat), LaneY));
				if (d < best) { best = d; hit = n; }
			}
			return hit;
		}

		Rect tlRuler;

		void TimelineMouse(Ev e, Rect r, Rect ruler, bool edit)
		{
			Vector2 m = e.mousePosition;
			switch (e.type) {
			case EventType.ScrollWheel:
				if (!r.Contains(m)) return;
				if (e.control || e.command) {
					double at = XBeat(m.x);
					viewBeats = Math.Max(2, Math.Min(256, viewBeats * Math.Pow(1.15, e.delta.y > 0 ? 1 : -1)));
					viewStart = at - (m.x - r.x) / r.width * viewBeats;
				} else viewStart += (e.delta.y + e.delta.x) * viewBeats * 0.03;
				e.Use();
				return;
			case EventType.MouseDown:
				if (!r.Contains(m) || recording) return;
				GUIUtility.keyboardControl = 0;
				dragFrom = m;
				dragChanged = false;
				if (e.button == 2) { drag = Drag.Pan; dragBeat0 = viewStart; e.Use(); return; }
				if (ruler.Contains(m) && e.shift && e.button == 0) {
					// Shift+drag on the ruler: the part to loop
					drag = Drag.Loop;
					loopAnchor = SnapBeat(XBeat(m.x));
					loopFrom = loopTo = loopAnchor;
					e.Use();
					return;
				}
				// the ruler, and anywhere off the notes' lane (the waveform): the cursor there (Space plays from it)
				bool onLane = Mathf.Abs(m.y - LaneY) <= Mathf.Max(2.5f * GlyphS, 26 * u);
				if (ruler.Contains(m) || !edit || !onLane) {
					drag = Drag.Seek;
					Seek(SnapBeat(XBeat(m.x)));
					e.Use();
					return;
				}
				bool end;
				EdNote n = NoteAt(m, out end);
				if (e.button == 1) {
					if (n != null) { Changing(); Notes.Remove(n); sel.Remove(n); Changed(); }
					e.Use();
					return;
				}
				if (e.button != 0) return;
				if (n != null && end) {
					drag = Drag.Length;
					dragNote = n;
					dragBeat0 = n.Length;
				} else if (n != null) {
					if (e.shift) { if (!sel.Remove(n)) sel.Add(n); }
					else if (!sel.Contains(n)) { sel.Clear(); sel.Add(n); }
					drag = Drag.Move;
					dragNote = n;
					dragOrig.Clear();
					foreach (EdNote x in sel) dragOrig[x] = x.Beat;
					cursorBeat = n.Beat;
				} else if (tool == ToolSelect || e.shift) {
					drag = Drag.Box;
					if (!e.shift) sel.Clear();
				} else {
					// paint: a note of the tool at the grid line
					double b = SnapBeat(XBeat(m.x));
					EdNote at = Notes.Find(x => Math.Abs(x.Beat - b) < 1e-6);
					Changing();
					if (at != null) Notes.Remove(at);
					EdNote nn = NewNote(b);
					Notes.Add(nn);
					StageProject.SortNotes(Notes);
					sel.Clear();
					sel.Add(nn);
					cursorBeat = b;
					drag = nn.Sustained ? Drag.Place : Drag.None;
					dragNote = nn;
					Changed();
				}
				e.Use();
				return;
			case EventType.MouseDrag:
				if (drag == Drag.None) return;
				switch (drag) {
				case Drag.Pan:
					viewStart = dragBeat0 - (m.x - dragFrom.x) / r.width * viewBeats;
					break;
				case Drag.Seek:
					Seek(SnapBeat(XBeat(m.x)));
					break;
				case Drag.Loop: {
					double b = SnapBeat(XBeat(m.x));
					loopFrom = Math.Min(loopAnchor, b);
					loopTo = Math.Max(loopAnchor, b);
					break;
				}
				case Drag.Place:
				case Drag.Length: {
					double len = Math.Max(1.0 / Snap, SnapBeat(XBeat(m.x)) - dragNote.Beat);
					if (len != dragNote.Length) {
						if (drag == Drag.Length && !dragChanged) { Changing(); dragChanged = true; }
						dragNote.Length = len;
						Changed();
					}
					break;
				}
				case Drag.Move: {
					if (Mathf.Abs(m.x - dragFrom.x) < 4 * u && !dragChanged) break;
					double delta = SnapBeat(XBeat(m.x) - XBeat(dragFrom.x));
					if (!dragChanged) { Changing(); dragChanged = true; }
					foreach (KeyValuePair<EdNote, double> kv in dragOrig) kv.Key.Beat = kv.Value + delta;
					cursorBeat = dragNote.Beat;
					Changed();
					break;
				}
				}
				e.Use();
				return;
			case EventType.MouseUp:
				if (drag == Drag.None) return;
				if (drag == Drag.Box) {
					Rect box = BoxRect(m);
					if (box.width < 4 * u && box.height < 4 * u) Seek(SnapBeat(XBeat(m.x)));   // a click, not a drag: the cursor there
					else foreach (EdNote n2 in Notes) if (box.Contains(new Vector2(BeatX(n2.Beat), LaneY))) sel.Add(n2);
				}
				if (drag == Drag.Move && dragChanged) { MergeSameBeat(); StageProject.SortNotes(Notes); }
				if (drag == Drag.Loop) {
					if (HasLoop) { loopOn = true; Say("The loop is " + BarBeat(loopFrom) + " to " + BarBeat(loopTo) + ". L turns it off."); }
					else loopFrom = loopTo = double.NaN;
				}
				drag = Drag.None;
				e.Use();
				return;
			}
		}

		/// <summary>A line's name in a small tag beside it (kept inside the timeline: to the line's left near the right edge).</summary>
		void LineTag(Rect t, string s, Color c, Rect r)
		{
			if (t.xMax > r.xMax - 2 * u) t.x -= t.width + 6 * u;
			Ui.Fill(t, Theme.A(c, 0.92f));
			Ui.Fit(t, s, 11 * u, new Color(0.08f, 0.06f, 0.18f), TextAnchor.MiddleCenter, true);
		}

		/// <summary>After a move: a note landing on another's beat replaces it (one note per time).</summary>
		void MergeSameBeat()
		{
			List<EdNote> notes = Notes;
			for (int i = notes.Count - 1; i >= 0; i--)
				for (int j = 0; j < notes.Count; j++)
					if (j != i && Math.Abs(notes[j].Beat - notes[i].Beat) < 1e-6 && !sel.Contains(notes[i]) && sel.Contains(notes[j])) { notes.RemoveAt(i); break; }
		}

		void Seek(double b)
		{
			cursorBeat = b;
			if (audio.Playing) StartPlayback(b);
		}

		EdNote NewNote(double beat)
		{
			EdNote n = new EdNote { Beat = beat, Type = tool == ToolAdlib ? EdType.Hit : tool, Adlib = tool == ToolAdlib };
			if (EdType.IsSlide(n.Type)) n.Dir = toolDir;
			if (n.Sustained) n.Length = Math.Max(1.0 / Snap, 1.0);
			return n;
		}

		void FollowPlayhead()
		{
			if ((page != Page.Chart && page != Page.Course && page != Page.Stage) || drag != Drag.None) return;
			// a page at a time: the playhead crosses the view, which turns over as it nears the right edge -- nothing
			// moves as play starts, so the cursor stays where it was put
			if (playBeat > viewStart + viewBeats * 0.95 || playBeat < viewStart - 0.5) viewStart = playBeat - viewBeats * 0.05;
		}

		void ShowCursor()
		{
			if (cursorBeat < viewStart || cursorBeat > viewStart + viewBeats) viewStart = cursorBeat - viewBeats * 0.3;
		}

		// ---- keys --------------------------------------------------------------------------------------

		static readonly KeyCode[] DirKeys = { KeyCode.W, KeyCode.E, KeyCode.D, KeyCode.C, KeyCode.X, KeyCode.Z, KeyCode.A, KeyCode.Q };
		static readonly KeyCode[] PadKeys = { KeyCode.Keypad8, KeyCode.Keypad9, KeyCode.Keypad6, KeyCode.Keypad3, KeyCode.Keypad2, KeyCode.Keypad1, KeyCode.Keypad4, KeyCode.Keypad7 };

		void ChartKeys(Ev e, bool ctrl)
		{
			if (Notes == null) return;
			KeyCode k = e.keyCode;
			// tools
			for (int i = 0; i < ToolKeys.Length && !ctrl && !e.alt; i++) {
				KeyCode tk = ToolKeys[i] == "V" ? KeyCode.V : KeyCode.Alpha0 + int.Parse(ToolKeys[i]);
				if (k == tk) { tool = ToolOrder[i]; e.Use(); return; }
			}
			// directions: the selected slides (Shift: a DUAL SLIDE's second arrow), and the next ones painted
			if (!ctrl) {
				for (int i = 0; i < 8; i++) {
					if (k != DirKeys[i] && k != PadKeys[i]) continue;
					SetDirection(45f * i, e.shift);
					e.Use();
					return;
				}
			}
			double step = 1.0 / Snap;
			switch (k) {
			case KeyCode.LeftArrow:
			case KeyCode.RightArrow: {
				int sign = k == KeyCode.LeftArrow ? -1 : 1;
				if (e.alt && sel.Count > 0) {
					Changing();
					foreach (EdNote n in sel) if (n.Sustained) n.Length = Math.Max(step, n.Length + sign * step);
					Changed();
				} else if (e.shift && sel.Count > 0) {
					Changing();
					foreach (EdNote n in sel) n.Beat += sign * step;
					MergeSameBeat();
					StageProject.SortNotes(Notes);
					Changed();
				} else {
					double s2 = ctrl ? 4 : step;
					cursorBeat = Math.Round((cursorBeat + sign * s2) / s2) * s2;
					ShowCursor();
				}
				e.Use();
				return;
			}
			case KeyCode.PageUp: cursorBeat -= 16; ShowCursor(); e.Use(); return;
			case KeyCode.PageDown: cursorBeat += 16; ShowCursor(); e.Use(); return;
			case KeyCode.End: cursorBeat = Notes.Count > 0 ? Notes[Notes.Count - 1].Beat : 0; ShowCursor(); e.Use(); return;
			case KeyCode.Return:
			case KeyCode.KeypadEnter:
				PlaceAtCursor();
				e.Use();
				return;
			case KeyCode.Delete:
			case KeyCode.Backspace:
				if (sel.Count > 0) { Changing(); Notes.RemoveAll(sel.Contains); sel.Clear(); Changed(); }
				e.Use();
				return;
			case KeyCode.Escape: sel.Clear(); e.Use(); return;
			case KeyCode.LeftBracket: case KeyCode.RightBracket: {
				int i = Array.IndexOf(Snaps, Snap);
				if (i < 0) i = 3;
				i = Mathf.Clamp(i + (k == KeyCode.RightBracket ? 1 : -1), 0, Snaps.Length - 1);
				st.editorSnap = Snaps[i];
				Say("Grid: 1/" + Snaps[i] + " beat.");
				e.Use();
				return;
			}
			case KeyCode.Equals: case KeyCode.KeypadPlus: viewBeats = Math.Max(2, viewBeats / 1.25); e.Use(); return;
			case KeyCode.Minus: case KeyCode.KeypadMinus: viewBeats = Math.Min(256, viewBeats * 1.25); e.Use(); return;
			case KeyCode.Tab: if (!audio.Playing) StartRecording(); e.Use(); return;
			case KeyCode.M:
				if (!ctrl && sel.Count > 0) {
					Changing();
					foreach (EdNote n in sel) { n.Dir = (360f - n.Dir) % 360f; n.Dir2 = (360f - n.Dir2) % 360f; }
					Changed();
					Say("Mirrored left to right.");
				}
				e.Use();
				return;
			}
			if (ctrl) {
				if (k == KeyCode.A) { sel.Clear(); foreach (EdNote n in Notes) sel.Add(n); e.Use(); }
				else if (k == KeyCode.C || k == KeyCode.X) {
					if (sel.Count > 0) {
						List<EdNote> c = new List<EdNote>(sel);
						c.Sort((a, b) => a.Beat.CompareTo(b.Beat));
						double b0 = c[0].Beat;
						clipboard = c.ConvertAll(n => { EdNote x = n.Clone(); x.Beat -= b0; return x; });
						if (k == KeyCode.X) { Changing(); Notes.RemoveAll(sel.Contains); sel.Clear(); Changed(); }
						Say(clipboard.Count + " notes " + (k == KeyCode.X ? "cut" : "copied") + ".");
					}
					e.Use();
				} else if (k == KeyCode.V) {
					if (clipboard.Count > 0) {
						Changing();
						double b0 = SnapBeat(cursorBeat);
						sel.Clear();
						foreach (EdNote c in clipboard) {
							EdNote x = c.Clone();
							x.Beat += b0;
							Notes.RemoveAll(y => Math.Abs(y.Beat - x.Beat) < 1e-6);
							Notes.Add(x);
							sel.Add(x);
						}
						StageProject.SortNotes(Notes);
						Changed();
						Say(clipboard.Count + " notes pasted at the cursor.");
					}
					e.Use();
				}
			}
		}

		/// <summary>Enter: a note of the tool at the cursor's grid line; the cursor moves on past it.</summary>
		void PlaceAtCursor()
		{
			if (tool == ToolSelect || Notes == null) return;
			double b = SnapBeat(cursorBeat);
			Changing();
			Notes.RemoveAll(x => Math.Abs(x.Beat - b) < 1e-6);
			EdNote nn = NewNote(b);
			Notes.Add(nn);
			StageProject.SortNotes(Notes);
			sel.Clear();
			sel.Add(nn);
			cursorBeat = b + (nn.Sustained ? nn.Length : 1.0 / Snap);
			ShowCursor();
			Changed();
		}

		void SetDirection(float deg, bool second)
		{
			toolDir = deg;
			List<EdNote> slides = new List<EdNote>();
			foreach (EdNote n in sel) if (EdType.IsSlide(n.Type)) slides.Add(n);
			if (slides.Count == 0) { Say("New slides point " + DirName(deg) + "."); return; }
			Changing();
			foreach (EdNote n in slides) {
				if (second && n.Type == EdType.Slide) { n.Dual = true; n.Dir2 = deg; }
				else n.Dir = deg;
			}
			Changed();
		}

		static string DirName(float deg)
		{
			string[] n = { "up", "up-right", "right", "down-right", "down", "down-left", "left", "up-left" };
			int k = Mathf.RoundToInt(deg / 45f);
			return Mathf.Abs(deg - k * 45f) < 0.01f ? n[(k % 8 + 8) % 8] : deg.ToString("0.#") + " degrees";
		}

		// ---- the fly-in: where from, and when it lands (the note's "flyin", docs/stage-project.md) ---------

		static readonly string[] FlyFrom = { "Right", "Left", "Above", "Below", "Ahead", "Behind" };
		static readonly double[] FlyYaw = { 90, -90, 0, 0, 0, 180 }, FlyElev = { 0, 0, 90, -90, 0, 0 };

		/// <summary>A fly-in note's settings (the core's defaults when the file just says true); the next y.
		/// A slide flies in along its own arrow: no yaw or height, the distance is how far out it starts.</summary>
		float FlyInPanel(EdNote n, float x, float y, float w, float rh)
		{
			bool slide = EdType.IsSlide(n.Type);
			JObj fo = n.FlyIn as JObj;
			Func<string, double, double> get = (k, d) => fo != null ? fo.Num(k, d) : d;
			double v, yaw = get("yaw", 90), elev = get("elev", 0);
			Label(new Rect(x, y, 100 * u, rh), "From", true);
			if (Number(new Rect(x + 100 * u, y, 200 * u, rh), "fdist", get("dist", 20), 1, 0.5, 500, "0.#", out v)) SetFly(n, "dist", v);
			Label(new Rect(x + 320 * u, y, 110 * u, rh), "Lands", true);
			if (Number(new Rect(x + 430 * u, y, 200 * u, rh), "flands", get("lands", 1), 0.25, 0, 32, "0.##", out v)) SetFly(n, "lands", v);
			if (!slide) Ui.Fit(new Rect(x + 650 * u, y, w - 650 * u, rh), "From: distance (units)   Lands: beats before the note", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			y += rh + 8 * u;
			if (slide) {
				Ui.Fit(new Rect(x, y, 630 * u, rh), "From: distance. Lands: beats before the note. It flies in along its arrow.", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			} else {
				Label(new Rect(x, y, 100 * u, rh), "Yaw", true);
				if (Number(new Rect(x + 100 * u, y, 200 * u, rh), "fyaw", yaw, 15, -360, 360, "0.#", out v)) SetFly(n, "yaw", v);
				Label(new Rect(x + 320 * u, y, 110 * u, rh), "Height", true);
				if (Number(new Rect(x + 430 * u, y, 200 * u, rh), "felev", elev, 15, -90, 90, "0.#", out v)) SetFly(n, "elev", v);
				Ui.Fit(new Rect(x + 650 * u, y, w - 650 * u, rh), "Angles in degrees, in world space", 15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			}
			y += rh + 8 * u;
			// the bounce (GC4MAX's BOUND notes): hops along the way in, from a point that far out (the games' hitLen)
			double at = double.IsNaN(n.BounceAt) ? 1.4 : n.BounceAt, a = at > 1 ? 2 - at : at;
			Label(new Rect(x, y, 100 * u, rh), "Bounces", true);
			if (Number(new Rect(x + 100 * u, y, 200 * u, rh), "fbounces", n.Bounces, 1, 0, 16, "0", out v)) { Changing(); n.Bounces = (int)Math.Round(v); Changed(); }
			Label(new Rect(x + 320 * u, y, 110 * u, rh), "Bounce at", true);
			if (Number(new Rect(x + 430 * u, y, 200 * u, rh), "fbat", a, 0.1, 0, 1, "0.##", out v)) { Changing(); n.BounceAt = v; Changed(); }
			if (!slide)
				Ui.Fit(new Rect(x + 650 * u, y, w - 650 * u, rh), n.Bounces == 0 ? "Bounces: hops on its way in (0: it flies straight in)" : "Bounce at: 0 on the note, 1 where it flies in from",
				       15 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
			y += rh + 8 * u;
			if (slide) return y + 4 * u;
			float bw = Mathf.Min(110 * u, (w - 5 * 6 * u) / 6);
			for (int i = 0; i < FlyFrom.Length; i++) {
				bool on = Math.Abs(yaw - FlyYaw[i]) < 0.01 && Math.Abs(elev - FlyElev[i]) < 0.01;
				if (Button(new Rect(x + i * (bw + 6 * u), y, bw, 36 * u), FlyFrom[i], on) && !on) {
					Changing();
					JObj o = fo ?? new JObj();
					o["yaw"] = FlyYaw[i];
					o["elev"] = FlyElev[i];
					n.FlyIn = o;
					Changed();
				}
			}
			return y + 48 * u;
		}

		void SetFly(EdNote n, string key, double v)
		{
			Changing();
			JObj o = n.FlyIn as JObj;
			if (o == null) { o = new JObj(); n.FlyIn = o; }
			o[key] = v;
			Changed();
		}

		// ---- the inspector and the checks --------------------------------------------------------------

		void Inspector(Rect r)
		{
			Panel(r);
			float x = r.x + 20 * u, w = r.width - 40 * u, y = r.y + 16 * u, rh = 42 * u;
			List<EdNote> one = new List<EdNote>(sel);
			if (one.Count == 1) {
				EdNote n = one[0];
				Ui.Text(new Rect(x, y, w, 34 * u), n.Label, 26 * u, NoteColor(n), TextAnchor.MiddleLeft, true, 1.5f * u, Theme.TextShadow);
				Ui.Fit(new Rect(x + w * 0.45f, y, w * 0.55f, 34 * u), string.Format("bar {0}  beat {1}   {2:0.000} s", Math.Floor(n.Beat / 4) + 1, StageProject.Fmt(Mod(n.Beat, 4) + 1), p.MsAt(n.Beat) / 1000.0), 18 * u, Theme.PanelLabel, TextAnchor.MiddleRight);
				y += 46 * u;
				double v;
				Label(new Rect(x, y, 100 * u, rh), "Beat", true);
				if (Number(new Rect(x + 100 * u, y, 230 * u, rh), "nbeat", n.Beat, 1.0 / Snap, -1000, 100000, "0.###", out v)) { Changing(); n.Beat = v; MergeSameBeat(); StageProject.SortNotes(Notes); Changed(); }
				if (n.PlaysSustained) {
					Label(new Rect(x + 350 * u, y, 100 * u, rh), "Length", true);
					if (Number(new Rect(x + 450 * u, y, 230 * u, rh), "nlen", n.Length, 1.0 / Snap, 1.0 / 96, 1000, "0.###", out v)) { Changing(); n.Length = v; Changed(); }
				} else if (n.Type == EdType.Multi && !n.Adlib) {
					// a MULTI: how many hits, how far apart (beats)
					Label(new Rect(x + 350 * u, y, 70 * u, rh), "Hits", true);
					if (Number(new Rect(x + 420 * u, y, 160 * u, rh), "nhits", n.Hits, 1, 1, 64, "0", out v)) { Changing(); n.Hits = (int)Math.Round(v); Changed(); }
					Label(new Rect(x + 600 * u, y, 110 * u, rh), "Spacing", true);
					if (Number(new Rect(x + 710 * u, y, 180 * u, rh), "nspace", n.Spacing, 1.0 / Snap, 1.0 / 96, 16, "0.###", out v)) { Changing(); n.Spacing = (float)v; Changed(); }
				}
				// how long it is on screen before its time (beats; the way's length unless set; 0: only at its time)
				double way = p.Stage != null ? p.Stage.WayBeats : 8;
				Label(new Rect(x + w - 340 * u, y, 110 * u, rh), "Appears", true);
				if (Number(new Rect(x + w - 230 * u, y, 230 * u, rh), "nappear", double.IsNaN(n.Appear) ? way : n.Appear, 1, 0, 96, "0.##", out v)) {
					Changing();
					n.Appear = Math.Abs(v - way) < 1e-9 ? double.NaN : v;               // the way's length again: back to the default
					Changed();
				}
				y += rh + 12 * u;
				// the type
				float bx = x, bw = Mathf.Min(118 * u, (w - 8 * 6 * u) / 9);
				foreach (int t in new[] { EdType.Hit, EdType.Slide, EdType.Hold, EdType.Critical, EdType.Scratch, EdType.Beat, EdType.SlideHold, EdType.DualHold, EdType.Multi }) {
					if (Button(new Rect(bx, y, bw, 36 * u), EdType.Label(t), n.Type == t)) {
						Changing();
						n.Type = t;
						if (n.Sustained && n.Length <= 0) n.Length = 1;
						if (!EdType.IsSlide(t)) n.Dual = false;
						Changed();
					}
					bx += bw + 6 * u;
				}
				y += 48 * u;
				// AD-LIB, Fly in, FAKE (and a SLIDE's Dual), narrower when the panel is
				float tw = Mathf.Min(170 * u, (w - 150 * u - 4 * 10 * u) / 4), ts = tw + 10 * u;
				if (Button(new Rect(x, y, tw, 38 * u), "AD-LIB", n.Adlib)) { Changing(); n.Adlib = !n.Adlib; Changed(); }
				if (Button(new Rect(x + ts, y, tw, 38 * u), "Fly in", n.FlyIn != null)) { Changing(); n.FlyIn = n.FlyIn == null ? (object)true : null; Changed(); }
				if (Button(new Rect(x + 2 * ts, y, tw, 38 * u), "FAKE", n.Fake)) { Changing(); n.Fake = !n.Fake; Changed(); }
				if (n.Type == EdType.Slide && Button(new Rect(x + 3 * ts, y, tw, 38 * u), "Dual", n.Dual)) { Changing(); n.Dual = !n.Dual; if (n.Dual && Math.Abs(n.Dir2 - n.Dir) < 1) n.Dir2 = (n.Dir + 180f) % 360f; Changed(); }
				if (Button(new Rect(x + w - 150 * u, y, 150 * u, 38 * u), "Delete")) { Changing(); Notes.Remove(n); sel.Clear(); Changed(); return; }
				y += 52 * u;
				y = NoteColorRow(x, y, w, one);
				bool wheels = false;
				if (n.FlyIn != null) {
					float top = y;
					y = FlyInPanel(n, x, y, w, rh);
					// a fly-in slide: its arrow wheels beside the fly-in's settings (no room under them)
					if (n.PlaysSlide) {
						float ww = w - 660 * u, wr = Mathf.Min(60 * u, (y - top - 36 * u) / 2.2f, ww / (n.Dual ? 5.4f : 2.6f));
						if (wr > 26 * u) {
							Wheel(new Vector2(x + 660 * u + wr * 1.3f, top + wr * 1.2f), wr, n.Dir, false);
							if (n.Dual) Wheel(new Vector2(x + 660 * u + wr * 4f, top + wr * 1.2f), wr, n.Dir2, true);
						}
						wheels = true;
					}
				}
				if (n.Adlib && (n.Sustained || EdType.IsSlide(n.Type))) {
					// the games play every AD-LIB as a tap: its length and arrow are kept for when it is not one
					Ui.Fit(new Rect(x, y, w, 30 * u), "An AD-LIB plays as a tap. Its " + (n.Sustained ? "length" : "arrow") + " is kept, for when it is not an AD-LIB.", 17 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
					y += 38 * u;
				}
				if (n.PlaysSlide && !wheels) {
					float wr = Mathf.Min(70 * u, (r.yMax - y - 200 * u) / 2.4f);
					if (wr > 30 * u) {
						Wheel(new Vector2(x + wr * 1.3f, y + wr * 1.3f), wr, n.Dir, false);
						if (n.Dual) Wheel(new Vector2(x + wr * 4f, y + wr * 1.3f), wr, n.Dir2, true);
						Ui.Para(new Rect(x + wr * (n.Dual ? 5.6f : 3f), y, w - wr * (n.Dual ? 5.6f : 3f), wr * 2.6f),
						       "The arrow points this way on screen, whatever the camera does. Set it with QWE / AD / ZXC (hold Shift for the second arrow).", 17 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
						y += Mathf.Max(wr * 2.6f, wr * 2.3f + 34 * u) + 10 * u;   // (the wheels' captions under them)
					}
				}
			} else if (one.Count > 1) {
				Ui.Text(new Rect(x, y, w, 34 * u), one.Count + " notes selected", 26 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
				y += 48 * u;
				if (Button(new Rect(x, y, 150 * u, 40 * u), "Delete")) { Changing(); Notes.RemoveAll(sel.Contains); sel.Clear(); Changed(); return; }
				if (Button(new Rect(x + 160 * u, y, 150 * u, 40 * u), "Mirror  M")) { Changing(); foreach (EdNote n in sel) { n.Dir = (360f - n.Dir) % 360f; n.Dir2 = (360f - n.Dir2) % 360f; } Changed(); }
				if (Button(new Rect(x + 320 * u, y, 150 * u, 40 * u), "AD-LIB")) { Changing(); bool all = one.TrueForAll(q => q.Adlib); foreach (EdNote n in sel) n.Adlib = !all; Changed(); }
				if (Button(new Rect(x + 480 * u, y, 150 * u, 40 * u), "FAKE")) { Changing(); bool all = one.TrueForAll(q => q.Fake); foreach (EdNote n in sel) n.Fake = !all; Changed(); }
				y += 52 * u;
				y = NoteColorRow(x, y, w, one);
				Ui.Fit(new Rect(x, y, w, 30 * u), "Shift+← / → moves them one grid step. Alt+← / → changes hold lengths. Ctrl+C copies.", 17 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				y += 40 * u;
			} else {
				Ui.Text(new Rect(x, y, w, 34 * u), DiffName(diff) + "  level " + p.Level[diff], 26 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
				y += 44 * u;
				int slides = 0, sus = 0, adlibs = 0, fakes = 0;
				foreach (EdNote n in Notes) { if (n.PlaysSlide) slides++; if (n.PlaysSustained) sus++; if (n.Adlib) adlibs++; if (n.Fake) fakes++; }
				Ui.Fit(new Rect(x, y, w, 30 * u), string.Format("{0} notes   {1} slides   {2} sustained   {3} AD-LIB{4}", Notes.Count - fakes, slides, sus, adlibs, fakes > 0 ? "   " + fakes + " fake" : ""), 19 * u, Theme.PanelText, TextAnchor.MiddleLeft);
				y += 36 * u;
				y = ShotPanel(x, y, w);
				y += HelpBlock(x, y, w);
				Ui.Para(new Rect(x, y, w, 60 * u), "Pick a note type above, then click the row of notes on the timeline, or press Enter to place one at the marker. RECORD plays the song from the marker (the loop, when one is on) while you play the notes in.", 17 * u, Theme.PanelLabel, TextAnchor.UpperLeft);
				y += 64 * u;
			}
			Checks(new Rect(r.x + 12 * u, y + 6 * u, r.width - 24 * u, r.yMax - y - 18 * u));
		}

		/// <summary>A note's colour as drawn: its own (project "color"), else its type's.</summary>
		static Color NoteColor(EdNote n)
		{
			uint c;
			if (n.Color != null && pj_color(n.Color, out c)) return new Color(((c >> 24) & 255) / 255f, ((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, 1f);
			return TypeColor(n.Type, n.Adlib);
		}

		static readonly string[] NotePalette = { "#ffffff", "#ff4040", "#ff9a20", "#ffe040", "#50ff60", "#30f0ff", "#4080ff", "#a050ff", "#ff50d0", "#303040" };

		/// <summary>The colour of the selected notes: its type's (none of their own), a swatch, or any "#rrggbb"; returns
		/// the y under it.</summary>
		float NoteColorRow(float x, float y, float w, List<EdNote> notes)
		{
			float h = 34 * u, gap = 6 * u, lw = 90 * u;
			Label(new Rect(x, y, lw, h), "Colour", true);
			bool none = notes.TrueForAll(q => string.IsNullOrEmpty(q.Color));
			float bx = x + lw;
			if (Button(new Rect(bx, y, 150 * u, h), "Its type's", none)) SetNoteColor(notes, null);
			bx += 150 * u + gap;
			string cur = notes.Count > 0 ? notes[0].Color : null;
			bool same = notes.TrueForAll(q => q.Color == cur);
			float sw = Mathf.Min(h, (w - lw - 150 * u - 120 * u - 3 * gap) / NotePalette.Length - 4 * u);
			foreach (string hex in NotePalette) {
				Rect s = new Rect(bx, y + (h - sw) * 0.5f, sw, sw);
				uint c;
				pj_color(hex, out c);
				Ui.Fill(s, new Color(((c >> 24) & 255) / 255f, ((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, 1f));
				bool on = same && string.Equals(cur, hex, StringComparison.OrdinalIgnoreCase);
				Ui.Frame(s, on ? Color.white : Theme.PanelFrame, (on ? 3f : 1f) * u);
				if (GUI.Button(s, GUIContent.none, GUIStyle.none)) SetNoteColor(notes, hex);
				bx += sw + 4 * u;
			}
			// any colour: "#rrggbb" (or "#rrggbbaa")
			string typed = HexField(new Rect(Mathf.Min(bx + gap, x + w - 120 * u), y, 120 * u, h), same && cur != null ? cur : "", "ncol");
			if (typed != null) SetNoteColor(notes, typed);
			return y + h + 10 * u;
		}

		void SetNoteColor(List<EdNote> notes, string hex)
		{
			if (notes.TrueForAll(q => q.Color == hex)) return;
			Changing();
			foreach (EdNote q in notes) q.Color = hex;
			Changed();
			Say(hex == null ? "The type's own colour again." : notes.Count == 1 ? "The note is " + hex + " now (in the game too)." : notes.Count + " notes are " + hex + " now (in the game too).");
		}

		void Wheel(Vector2 c, float rad, float dir, bool second)
		{
			Ui.Ring(c, rad, 2f * u, Theme.A(Theme.PanelText, 0.4f), 32);
			for (int i = 0; i < 8; i++) {
				float deg = 45f * i;
				Vector2 at = c + DirVec(deg) * rad;
				Rect b = new Rect(at.x - 16 * u, at.y - 16 * u, 32 * u, 32 * u);
				bool on = Mathf.Abs(Mathf.DeltaAngle(deg, dir)) < 0.5f;
				Ui.Disc(at, 15 * u, on ? Theme.Slide : Theme.A(Theme.PanelText, 0.25f), 16);
				if (GUI.Button(b, GUIContent.none, GUIStyle.none)) SetDirection(deg, second);
			}
			Arrow(c, dir, rad * 0.7f, second ? Theme.A(Color.white, 0.8f) : Color.white, 3f * u);
			Ui.Fit(new Rect(c.x - 1.3f * rad, c.y + rad + 12 * u, 2.6f * rad, 20 * u), second ? "second arrow" : DirName(dir), 15 * u, Theme.PanelLabel, TextAnchor.MiddleCenter);   // (as wide as the space between the wheels)
		}

		Vector2 checksScroll;

		void Checks(Rect r)
		{
			if (r.height < 60 * u) return;
			if (report == null) {
				Ui.Text(new Rect(r.x + 8 * u, r.y, r.width, 30 * u), "Checks", 21 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
				Ui.Fit(new Rect(r.x + 8 * u, r.y + 34 * u, r.width, 28 * u), "Building...", 17 * u, Theme.PanelLabel, TextAnchor.MiddleLeft);
				return;
			}
			// this chart's checks and the song's, each wrapped to its whole text, in a list that scrolls
			string file = "charts/" + StageProject.DiffFiles[diff] + ".json";
			List<BuildIssue> list = new List<BuildIssue>();
			foreach (BuildIssue x in report.Issues) {
				if (x.File.StartsWith("charts/") && x.File != file) continue;
				if (x.Severity == 0 && x.Text.StartsWith("no AD-LIB") && Notes.TrueForAll(q => q.Adlib)) continue;
				list.Add(x);
			}
			Ui.Text(new Rect(r.x + 8 * u, r.y, r.width, 30 * u), list.Count > 0 ? "Checks (" + list.Count + ")" : "Checks", 21 * u, Theme.PanelText, TextAnchor.MiddleLeft, true);
			float top = r.y + 34 * u;
			if (list.Count == 0) { Ui.Fit(new Rect(r.x + 8 * u, top, r.width, 28 * u), "No problems found.", 17 * u, Theme.PanelLabel, TextAnchor.MiddleLeft); return; }
			Rect view = new Rect(r.x, top, r.width, r.yMax - top);
			float tw = view.width - 20 * u - 30 * u, ts = 16 * u, gap = 4 * u;
			string[] texts = new string[list.Count];
			float[] hs = new float[list.Count];
			float total = 0;
			for (int i = 0; i < list.Count; i++) {
				BuildIssue x = list[i];
				string where = x.HasBeat ? "beat " + StageProject.Fmt(x.Beat) + ": " : x.File.StartsWith("charts/") ? "" : x.File.Length > 0 ? x.File + ": " : "";
				texts[i] = where + x.Text;
				hs[i] = Mathf.Max(28 * u, Ui.ParaHeight(texts[i], ts, tw) + 6 * u);
				total += hs[i] + gap;
			}
			checksScroll = GUI.BeginScrollView(view, checksScroll, new Rect(0, 0, view.width - 20 * u, total), GUIStyle.none, GUI.skin.verticalScrollbar);
			float y = 0;
			for (int i = 0; i < list.Count; i++) {
				BuildIssue x = list[i];
				Rect row = new Rect(0, y, view.width - 20 * u, hs[i]);
				Color c = x.Severity == 2 ? Theme.Error : x.Severity == 1 ? Theme.Accent : Theme.PanelLabel;
				if (Ev.current.type == EventType.Repaint)                       // (a GUI texture: the scroll view moves it, as it does not the UI's own shapes)
					GUI.DrawTexture(new Rect(row.x + 7 * u, row.y + 9 * u, 10 * u, 10 * u), Hud.White, ScaleMode.StretchToFill, true, 0, c, 0, 5 * u);
				Ui.Para(new Rect(row.x + 26 * u, row.y + 3 * u, tw, hs[i]), texts[i], ts, row.Contains(Ev.current.mousePosition) && x.HasBeat ? Color.white : Theme.PanelText);
				if (x.HasBeat && GUI.Button(row, GUIContent.none, GUIStyle.none)) {
					cursorBeat = x.Beat;
					ShowCursor();
					sel.Clear();
					EdNote n = Notes.Find(q => Math.Abs(q.Beat - x.Beat) < 1e-3);
					if (n != null) sel.Add(n);
				}
				y += hs[i] + gap;
			}
			GUI.EndScrollView();
		}

		// ---- the preview ---------------------------------------------------------------------------------

		Vector3 RailAt(double ms)
		{
			RailPoint[] rail = LiveRail;
			if (rail.Length == 0) return Vector3.zero;
			int lo = 0, hi = rail.Length;
			while (lo < hi) { int mid = (lo + hi) >> 1; if (rail[mid].TimeMs <= ms) lo = mid + 1; else hi = mid; }
			int i = lo - 1;
			if (i < 0) return new Vector3(rail[0].X, rail[0].Y, rail[0].Z);
			if (i >= rail.Length - 1) { RailPoint l = rail[rail.Length - 1]; return new Vector3(l.X, l.Y, l.Z); }
			RailPoint a = rail[i], b = rail[i + 1];
			float f = b.TimeMs > a.TimeMs ? Mathf.Clamp01((float)((ms - a.TimeMs) / (b.TimeMs - a.TimeMs))) : 0f;
			return new Vector3(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f, a.Z + (b.Z - a.Z) * f);
		}

		Matrix4x4 pvMvp;
		Rect pvRect;

		/// <summary>The part of a-b inside r (Liang-Barsky); false when none of it is.</summary>
		static bool Clip(ref Vector2 a, ref Vector2 b, Rect r)
		{
			float t0 = 0f, t1 = 1f, dx = b.x - a.x, dy = b.y - a.y;
			float[] pp = { -dx, dx, -dy, dy }, qq = { a.x - r.xMin, r.xMax - a.x, a.y - r.yMin, r.yMax - a.y };
			for (int i = 0; i < 4; i++) {
				if (pp[i] == 0f) { if (qq[i] < 0f) return false; continue; }
				float t = qq[i] / pp[i];
				if (pp[i] < 0f) { if (t > t1) return false; if (t > t0) t0 = t; }
				else { if (t < t0) return false; if (t < t1) t1 = t; }
			}
			Vector2 a0 = a;
			a = a0 + new Vector2(dx, dy) * t0;
			b = a0 + new Vector2(dx, dy) * t1;
			return true;
		}

		void ClippedLine(Vector2 a, Vector2 b, Color c, float t)
		{
			if (Clip(ref a, ref b, pvRect)) Ui.Line(a, b, c, t);
		}

		/// <summary>A world point on the preview (GUI space); false when it is behind the camera.</summary>
		bool Project(Vector3 w, out Vector2 s)
		{
			Vector4 c = pvMvp * new Vector4(w.x, w.y, w.z, 1f);
			s = Vector2.zero;
			if (c.w < 1f) return false;
			s = new Vector2(pvRect.x + (c.x / c.w * 0.5f + 0.5f) * pvRect.width, pvRect.y + (0.5f - c.y / c.w * 0.5f) * pvRect.height);
			return true;
		}

		void Preview(Rect r)
		{
			// COURSE & CAMERA can show the game's whole 9:16 frame (else the middle of it, 1:1)
			pvFrame = page == Page.Course && pvTall ? AspectMode.Arcade : AspectMode.Square;
			if (pvFrame == AspectMode.Arcade) {
				Ui.Fill(r, new Color(0f, 0f, 0f, 0.55f));
				float w9 = Mathf.Round(r.height * ViewFraming.ArcadeAspect);
				r = new Rect(Mathf.Round(r.center.x - w9 * 0.5f), r.y, w9, r.height);
			}
			if (!Draw3D(r)) Ui.VGrad(r, new Color(0.02f, 0.03f, 0.08f), new Color(0.06f, 0.08f, 0.18f));
			Ui.Frame(r, Theme.PanelFrame, 1.5f * u);
			double beat = ShownBeat, ms = p.MsAt(beat);
			if (pvChart == null || pvRail.Length < 2) {
				Ui.Fit(new Rect(r.x + 20 * u, r.y, r.width - 40 * u, r.height), buildError.Length > 0 ? buildError : report != null && report.Errors > 0 ? "This chart has errors. See Checks." : "Building...",
				       20 * u, Theme.PanelLabel, TextAnchor.MiddleCenter);
				return;
			}
			CoreCamera cc = ViewCamera((int)ms);
			Rect vp;
			float tw, th;
			ViewFraming.Frame(pvFrame, r.width, r.height, cc.FovyDeg, out vp, out tw, out th);
			pvMvp = ViewFraming.Projection(cc, tw, th) * ViewFraming.View(cc);
			pvRect = r;
			pvTanW = tw;
			pvTanH = th;
			bool dir = page == Page.Course && director;
			if (dir) DirectorUnder(r);
			double beatMs = 60000.0 / p.BpmAt(beat), ahead = 8 * beatMs, behind = 1.5 * beatMs;
			// the way: ahead and behind the rider
			Vector2 prev = Vector2.zero;
			bool havePrev = false;
			double t0 = ms - behind, t1 = ms + ahead, stepMs = Math.Max(8.0, beatMs / 8);
			for (double t = t0; t <= t1 + 1e-6; t += stepMs) {
				Vector2 s;
				bool ok = Project(RailAt(t), out s);
				if (ok && havePrev) {
					float k = (float)((t - ms) / ahead);
					Color c = t <= ms ? Theme.A(Theme.RailBehind, 0.5f) : Theme.A(Theme.RailAhead, Mathf.Lerp(0.95f, 0.35f, k));
					ClippedLine(prev, s, c, 3f * u);
				}
				prev = s;
				havePrev = ok;
			}
			// the notes in view: their sustains along the course, then the heads
			float gs = Mathf.Clamp(r.width * 0.022f, 8 * u, 16 * u);
			List<EdNote> notes = Notes;
			double bFrom = p.BeatAt(ms - behind), bTo = p.BeatAt(ms + ahead);
			foreach (EdNote n in notes) {
				if (!n.PlaysSustained || n.EndBeat < bFrom || n.Beat > bTo) continue;
				double a = Math.Max(p.MsAt(n.Beat), ms - behind), b = Math.Min(p.MsAt(n.EndBeat), ms + ahead);
				Vector2 q0 = Vector2.zero;
				bool h0 = false;
				Color col = Theme.A(NoteColor(n), 0.75f);
				for (double t = a; t <= b + 1e-6; t += Math.Max(10.0, (b - a) / 24)) {
					Vector2 q;
					bool ok = Project(RailAt(t), out q);
					if (ok && h0) ClippedLine(q0, q, col, gs * 0.8f);
					q0 = q;
					h0 = ok;
				}
			}
			for (int i = notes.Count - 1; i >= 0; i--) {
				EdNote n = notes[i];
				if (n.Beat < bFrom || n.Beat > bTo || n.Adlib || n.Fake) continue;            // a fake one is in the 3D scene
				Vector2 s;
				if (!Project(RailAt(p.MsAt(n.Beat)), out s) || !r.Contains(s)) continue;
				double dt = p.MsAt(n.Beat) - ms;
				using (Ui.Fade(dt < 0 ? Mathf.Clamp01(1f + (float)(dt / behind)) : 1f)) Glyph(n, s, gs, sel.Contains(n));
			}
			// the rider
			Vector2 rider;
			if (Project(RailAt(ms), out rider) && r.Contains(rider)) {
				Ui.Sprite(rider, 26 * u, 0f, Art.Glow, Theme.RiderGlow, true);
				Ui.Disc(rider, 6 * u, Theme.Rider, 16);
			}
			if (dir) DirectorOver(r, ms);
			string view = page != Page.Course ? "1:1 view" : director ? "Director's view" : compareOn && official != null ? "The game's own camera" : pvTall ? "9:16 view" : "1:1 view";
			Ui.Fit(new Rect(r.x + 10 * u, r.y + 6 * u, r.width - 20 * u, 24 * u),
			       string.Format("{0}   bar {1}, beat {2}", view, Math.Floor(beat / 4) + 1, (Mod(beat, 4) + 1).ToString("0.00")), 16 * u, Theme.A(Color.white, 0.7f), TextAnchor.MiddleLeft);
			// paused: show the pause (where Space goes on from) or the marker
			if (Paused) {
				float bw = 96 * u, bh = 26 * u, ty = r.y + (page == Page.Course && director ? 74 : 32) * u;
				Ui.Fit(new Rect(r.xMax - 2 * bw - 70 * u, ty, 60 * u, bh), "Show:", 14 * u, Theme.A(Color.white, 0.8f), TextAnchor.MiddleRight);
				if (Button(new Rect(r.xMax - 2 * bw - 8 * u, ty, bw, bh), "PAUSE", !pvAtMarker)) pvAtMarker = false;
				if (Button(new Rect(r.xMax - bw - 4 * u, ty, bw, bh), "MARKER", pvAtMarker)) pvAtMarker = true;
			}
		}

		// ---- recording ---------------------------------------------------------------------------------

		readonly EdNote[] recPress = new EdNote[2], recSlide = new EdNote[2];
		readonly double[] recPressAt = new double[2], recSlideAt = new double[2];
		CoreInput recWas;
		int recCount;

		void StartRecording()
		{
			if (p == null || Notes == null || audio.Clip == null || recording) return;
			Changing();
			Changed();
			recording = true;
			recCount = 0;
			recWas = new CoreInput();
			for (int s = 0; s < 2; s++) { recPress[s] = recSlide[s] = null; }
			sel.Clear();
			input.Enable();
			// the part recorded: from the marker on, or (a loop marked and on) the loop's part, stopping at its end;
			// played from a bar before it to come in on (notes played in that bar are not kept)
			bool part = loopOn && HasLoop;
			recFrom = part ? loopFrom : cursorBeat;
			recTo = part ? loopTo : double.NaN;
			StartPlayback(Math.Max(Math.Ceiling(p.BeatAt(0)), recFrom - 4));
			Say(part ? "Recording the loop, " + BarBeat(recFrom) + " to " + BarBeat(recTo) + " (a bar to come in on first). Play the notes with your game controls; Esc stops."
			         : "Recording from the marker, " + BarBeat(recFrom) + " (a bar to come in on first). Play the notes with your game controls; Esc stops.");
		}

		double recFrom = double.NaN, recTo = double.NaN;         // the part recorded (recTo NaN: on to the song's end)

		/// <summary>Whether a note played at `beat` is kept: inside the part recorded (an eighth of a beat early or late allowed).</summary>
		bool RecInside(double beat) { return beat >= recFrom - 0.125 && (double.IsNaN(recTo) || beat <= recTo + 0.125); }

		void StopRecording()
		{
			if (!recording) return;
			recording = false;
			input.Disable();
			if (Notes != null) StageProject.SortNotes(Notes);
			Changed();
			Say("Recorded " + recCount + " notes. Ctrl+Z removes them all.");
		}

		void RecordFrame()
		{
			input.SyncTimebase();
			foreach (PlayInput.Change ch in input.Changes) {
				double b = p.BeatAt(audio.Clock.SongSecondsAt(ch.Real) * 1000.0);
				CoreInput now = ch.State;
				for (int s = 0; s < 2; s++) {
					bool held = (s == 0 ? now.Held0 : now.Held1) != 0, was = (s == 0 ? recWas.Held0 : recWas.Held1) != 0;
					bool dv = (s == 0 ? now.DirValid0 : now.DirValid1) != 0, dvWas = (s == 0 ? recWas.DirValid0 : recWas.DirValid1) != 0;
					float deg = s == 0 ? now.DirDeg0 : now.DirDeg1;
					if (held && !was && RecInside(b)) RecPress(s, b);
					if (!held && was) RecRelease(s, b);
					if (dv && !dvWas && RecInside(b)) RecFlick(s, b, Mathf.Repeat(Mathf.Round(deg / 45f) * 45f, 360f));
					if (!dv && dvWas) RecFlickEnd(s, b);
				}
				recWas = now;
			}
			input.Changes.Clear();
		}

		const double ChordBeats = 0.12;   // two presses this close (in beats, about 60 ms at 120 BPM) are one note
		const double SameBeats = 0.05;    // a press and a direction this close on one side are one button (a face button is both)

		EdNote RecAt(double b) { return Notes.Find(x => Math.Abs(x.Beat - b) < 1e-6); }

		void RecPress(int side, double beat)
		{
			double b = SnapBeat(beat);
			EdNote sl = recSlide[side];
			if (sl != null && Math.Abs(beat - recSlideAt[side]) < SameBeats && !sl.Dual) {
				// the direction came with a press from one button: a press (slides are the sticks and the direction keys)
				sl.Type = EdType.Hit;
				recSlide[side] = null;
				recPress[side] = sl;
				recPressAt[side] = beat;
				return;
			}
			EdNote o = recPress[1 - side];
			if (o != null && Math.Abs(beat - recPressAt[1 - side]) < ChordBeats && o.Type == EdType.Hit) {
				o.Type = EdType.Critical;                       // both buttons at once
				recPress[side] = o;
				recPressAt[side] = beat;
				return;
			}
			EdNote at = RecAt(b);
			if (at != null && EdType.IsSlide(at.Type)) { recPress[side] = null; return; }   // a direction button that also presses
			if (at != null) Notes.Remove(at);
			EdNote n = new EdNote { Beat = b, Type = EdType.Hit };
			Notes.Add(n);
			recCount++;
			recPress[side] = n;
			recPressAt[side] = beat;
		}

		void RecRelease(int side, double beat)
		{
			EdNote n = recPress[side];
			recPress[side] = null;
			if (n == null) return;
			double len = SnapBeat(beat) - n.Beat;
			if (beat - recPressAt[side] < 0.5 || len < 0.5) return;              // a press, not a hold
			if (n.Type == EdType.Critical) { if (recPress[1 - side] == n) return; n.Type = EdType.DualHold; }
			else n.Type = EdType.Hold;
			n.Length = Math.Max(n.Length, len);
		}

		void RecFlick(int side, double beat, float deg)
		{
			double b = SnapBeat(beat);
			if (recPress[side] != null && Math.Abs(beat - recPressAt[side]) < SameBeats) return;   // the press's own button
			EdNote o = recSlide[1 - side];
			if (o != null && Math.Abs(beat - recSlideAt[1 - side]) < ChordBeats && o.Type == EdType.Slide && !o.Dual) {
				o.Dual = true;                                  // both sticks at once
				o.Dir2 = deg;
				recSlide[side] = null;
				return;
			}
			EdNote at = RecAt(b);
			if (at != null) {
				if (at == recPress[side] || at == recPress[1 - side]) { if (recPress[side] == at) recPress[side] = null; }
				Notes.Remove(at);
				recCount--;
			}
			EdNote n = new EdNote { Beat = b, Type = EdType.Slide, Dir = deg };
			Notes.Add(n);
			recCount++;
			recSlide[side] = n;
			recSlideAt[side] = beat;
		}

		void RecFlickEnd(int side, double beat)
		{
			EdNote n = recSlide[side];
			recSlide[side] = null;
			if (n == null || n.Dual) return;
			double len = SnapBeat(beat) - n.Beat;
			if (beat - recSlideAt[side] >= 0.75 && len >= 0.5) { n.Type = EdType.SlideHold; n.Length = len; }   // held the direction: a SLIDE HOLD
		}
	}
}
