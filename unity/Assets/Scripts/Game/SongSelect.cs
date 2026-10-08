// SongSelect.cs -- SELECT MUSIC, after the arcade's: sort tabs across the top
// (new, genre, level / difficulty, title, artist, score, play count,
// favourites) and RANDOM, which is not a sort but the arcade's gacha: the
// list spins, stops on a song drawn from those listed, and goes straight on
// with it (SELECT MODE).  The songs sit in folders, closed to begin with, one
// open at a time (Enter opens or closes one, Esc / B closes the one you are
// in, Shift+up / down and Q / E jump folder to folder).  Typing searches the
// titles, artists and readings (every folder open); Ctrl+D (a pad's Y) marks
// a favourite.
//
// The two looks lay it out their own way.  GC4: the chosen song opens up in
// the middle of the list into a card (jacket, title, artist, its charts with
// their levels, high scores and ranks) and the list wraps round, scrolling
// past it; the level sort is the arcade's "Difficulty" (folders SIMPLE 3,
// HARD 12 ...).  GC3: a pink bar per song with its jacket and a square per
// chart, the chosen song's card beside the list (below it on a tall screen).
// Both animate the same way: the page comes up out of white, the rows follow
// one by one, a choice lights the card and the page fades out.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class SongSelect
	{
		// (Random: the tab after the sorts, an action -- PickRandom -- never the list's sort)
		public enum Sort { New, Genre, Level, Title, Artist, Score, Plays, Favorites, Random, Count }
		const int Sorts = (int)Sort.Random;

		static readonly string[] SortNamesGc3 = { "NEW", "GENRE", "LEVEL", "TITLE", "ARTIST", "SCORE", "PLAYS", "FAVORITES", "RANDOM" };
		static readonly string[] SortNamesGc4 = { "NEW", "Genre", "Difficulty", "Title", "Artist", "Score Ave.", "Play count", "Favorites", "At random" };
		static readonly string[] GenresArcade = { "OTHER", "ANIME / POP", "VOCALOID", "GAME", "VARIETY", "ORIGINAL" };
		static readonly string[] GenresArcadeLater = { "OTHER", "ANIME / POP", "VOCALOID", "MUSIC GAME", "GAME", "VARIETY", "ORIGINAL", "TOUHOU" };
		static readonly string[] GenresWwp = { "OTHER", "ANIME / POP", "VOCALOID", "VARIETY", "GAME", "MUSIC GAME", "ORIGINAL", "TOUHOU" };

		const float LeaveSeconds = 0.42f;     // a choice: the card lit, the page fading, then on

		struct Entry
		{
			public int Kind;          // 0 song, 1 folder header
			public int Song;          // Game.Songs index
			public int Slot;          // the chart it stands for (the LEVEL folders), else -1
			public string Folder;     // the folder's name (a header: its own)
			public int Count;         // a header: its songs
		}

		public Action<Song, int> Decide;      // the song, and a chart to preselect (or -1)
		public Action Options, Back;
		public int Style;                     // the chart set whose levels show (Wai Wai Party's Standard / Active)
		public string Status = "";            // a line for the help bar (autoplay ...)

		Game game;
		Records rec;
		Settings st;
		readonly List<Entry> entries = new List<Entry>();
		string openFolder;                    // the one folder open (null: all closed), as the arcade's
		string songFolder;                    // (Rebuild) the folder the chosen song is in
		int sel, songSel = -1;
		string query = "";
		float scroll, repeatAt;
		int repeatDir;
		bool listening, searching, builtGc4;
		readonly System.Random rng = new System.Random();
		static readonly CompareInfo Cmp = CultureInfo.InvariantCulture.CompareInfo;
		const CompareOptions CmpOpt = CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

		// the motion: when the screen opened, when the chosen entry last changed (its card opens), a choice
		// being made (the page leaving), RANDOM's spin
		float opened, cardAt, leaveAt = -1f;
		int lastSel = -1, vsel;               // vsel: the cursor on GC4's wrapping list (sel = vsel mod the entries)
		Action leaveThen;
		int spinGoal = -1, spinFrom, spinSteps, spinDone;
		float spinAt;

		public Sort Mode { get { return (Sort)Mathf.Clamp(st.sortMode, 0, Sorts - 1); } }
		public Song Selected { get { return songSel >= 0 && game != null ? game.Songs[songSel] : null; } }
		static float Now { get { return Time.realtimeSinceStartup; } }

		public void Open(Game g, Records r, Settings s, int song)
		{
			rec = r;
			st = s;
			if (game != g) { openFolder = null; arcadeGenres = null; }
			game = g;
			songSel = Mathf.Clamp(song, 0, g.Songs.Length - 1);
			Rebuild();
			vsel = sel;
			scroll = Ui.Gc4 ? sel : Mathf.Max(0, sel - 4);
			opened = cardAt = Now;
			leaveAt = -1f;
			spinGoal = -1;
			lastSel = sel;
			if (!listening && Keyboard.current != null) { Keyboard.current.onTextInput += OnText; listening = true; }
		}

		public void Close()
		{
			if (listening && Keyboard.current != null) Keyboard.current.onTextInput -= OnText;
			listening = false;
			searching = false;
		}

		// ---- the list ---------------------------------------------------------------------------

		string Key(Song s) { return string.IsNullOrEmpty(s.Sort) ? s.Title : s.Sort; }
		static string OneLine(string s) { return s == null ? "" : s.Replace("\r", "").Replace('\n', ' '); }

		string GenreName(int g)
		{
			if (g == SongText.GenreCustom) return "CUSTOM";                // the stage editor's songs
			string[] n = game.Info.Kind == GameKind.WaiWaiParty ? GenresWwp : ArcadeGenres();
			return g > 0 && g < n.Length ? n[g] : "OTHER";
		}

		/// <summary>The arcade's genre names: GC1EX numbers five, the later versions seven, with MUSIC GAME
		/// put in at 3 (the RANDOM entries of GC4MAX's song list name them: ANIME-POPS, VOCALOID, OTOGAME,
		/// GAME, VARIETY, ORIGINAL, TOUHOU).  A game with a genre past 5 numbers them the later way.</summary>
		string[] ArcadeGenres()
		{
			if (arcadeGenres == null) {
				int max = 0;
				foreach (Song s in game.Songs) if (!s.IsCustom) max = Math.Max(max, s.Info.Genre);
				arcadeGenres = max > 5 ? GenresArcadeLater : GenresArcade;
			}
			return arcadeGenres;
		}
		string[] arcadeGenres;

		/// <summary>The index folder of a title or artist: A-Z, 0-9, the kana rows, or OTHER.</summary>
		static string Initial(string s)
		{
			s = (s ?? "").TrimStart();
			if (s.Length == 0) return "OTHER";
			char c = char.ToUpperInvariant(s[0]);
			if (c >= 'Ａ' && c <= 'Ｚ') c = (char)(c - 'Ａ' + 'A');
			if (c >= 'A' && c <= 'Z') return c.ToString();
			if (char.IsDigit(c)) return "0-9";
			if (c >= 'ァ' && c <= 'ヶ') c = (char)(c - 0x60);           // katakana -> hiragana
			if (c >= 'ぁ' && c <= 'ゖ') {
				int[] starts = { 0x3041, 0x304B, 0x3055, 0x305F, 0x306A, 0x306F, 0x307E, 0x3083, 0x3089, 0x308E };
				string[] rows = { "あ", "か", "さ", "た", "な", "は", "ま", "や", "ら", "わ" };
				for (int k = starts.Length - 1; k >= 0; k--) if (c >= starts[k]) return rows[k];
			}
			return "OTHER";
		}

		static int InitialOrder(string f)
		{
			if (f == "0-9") return 0;
			if (f.Length == 1 && f[0] >= 'A' && f[0] <= 'Z') return 1 + f[0] - 'A';
			if (f == "OTHER") return 1000;
			return 100 + f[0];
		}

		bool Matches(Song s)
		{
			if (query.Length == 0) return true;
			return Cmp.IndexOf(s.Title ?? "", query, CmpOpt) >= 0 || Cmp.IndexOf(s.Artist ?? "", query, CmpOpt) >= 0 ||
			       Cmp.IndexOf(s.Sort ?? "", query, CmpOpt) >= 0 || Cmp.IndexOf(s.Short ?? "", query, CmpOpt) >= 0;
		}

		int ByTitle(int a, int b)
		{
			int c = Cmp.Compare(Key(game.Songs[a]), Key(game.Songs[b]), CmpOpt);
			return c != 0 ? c : a.CompareTo(b);
		}

		/// <summary>Whether folder f shows its songs: the open one, or all while searching.</summary>
		bool IsOpen(string f) { return query.Length > 0 || f == openFolder; }

		/// <summary>The chart of the chosen song that a LEVEL folder stands for: the last played difficulty's.</summary>
		int PreferredSlot(Song s)
		{
			int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
			int slot = style * 4 + Mathf.Clamp(st.lastDifficulty, 0, 3);
			if (s.Info.HasChart(slot)) return slot;
			for (int d = 3; d >= 0; d--) if (s.Info.HasChart(style * 4 + d)) return style * 4 + d;
			return -1;
		}

		/// <summary>The songs the list shows: those with a chart, matching the search (and favourites
		/// in FAVORITES).</summary>
		List<int> Listed()
		{
			List<int> songs = new List<int>();
			for (int i = 0; i < game.Songs.Length; i++) {
				Song s = game.Songs[i];
				if (!s.Info.HasStyle(0) && !s.Info.HasStyle(1)) continue;
				if (!Matches(s)) continue;
				if (Mode == Sort.Favorites && !rec.IsFavorite(game, s)) continue;
				songs.Add(i);
			}
			return songs;
		}

		void Rebuild()
		{
			entries.Clear();
			songFolder = null;
			builtGc4 = Ui.Gc4;
			List<int> songs = Listed();
			switch (Mode) {
			case Sort.New:
				songs.Sort((a, b) => { int c = game.Songs[b].Info.Id.CompareTo(game.Songs[a].Info.Id); return c != 0 ? c : b.CompareTo(a); });
				Flat(songs);
				break;
			case Sort.Genre:
				songs.Sort(ByTitle);
				Grouped(songs, i => game.Songs[i].Info.Genre.ToString("000"), k => GenreName(int.Parse(k)));
				break;
			case Sort.Level:
				LevelFolders(songs);
				break;
			case Sort.Title:
				songs.Sort(ByTitle);
				Grouped(songs, i => { string f = Initial(Key(game.Songs[i])); return InitialOrder(f).ToString("0000") + f; }, k => k.Substring(4));
				break;
			case Sort.Artist:
				songs.Sort((a, b) => { int c = Cmp.Compare(game.Songs[a].Artist ?? "", game.Songs[b].Artist ?? "", CmpOpt); return c != 0 ? c : ByTitle(a, b); });
				Grouped(songs, i => { string f = Initial(game.Songs[i].Artist); return InitialOrder(f).ToString("0000") + f; }, k => k.Substring(4));
				break;
			case Sort.Score:
				songs.Sort((a, b) => { int c = rec.MeanScore(game, game.Songs[b]).CompareTo(rec.MeanScore(game, game.Songs[a])); return c != 0 ? c : ByTitle(a, b); });
				Flat(songs);
				break;
			case Sort.Plays:
				songs.Sort((a, b) => { int c = rec.Plays(game, game.Songs[b]).CompareTo(rec.Plays(game, game.Songs[a])); return c != 0 ? c : ByTitle(a, b); });
				Flat(songs);
				break;
			default:
				songs.Sort(ByTitle);
				Flat(songs);
				break;
			}
			// keep the song that was chosen (in a LEVEL folder: its chart there), else its folder's header
			sel = -1;
			int want = songSel >= 0 && songSel < game.Songs.Length && Mode == Sort.Level ? PreferredSlot(game.Songs[songSel]) : -1;
			for (int k = 0; k < entries.Count && sel < 0; k++) if (entries[k].Kind == 0 && entries[k].Song == songSel && (want < 0 || entries[k].Slot == want)) sel = k;
			for (int k = 0; k < entries.Count && sel < 0; k++) if (entries[k].Kind == 0 && entries[k].Song == songSel) sel = k;
			for (int k = 0; k < entries.Count && sel < 0 && songFolder != null; k++) if (entries[k].Kind == 1 && entries[k].Folder == songFolder) sel = k;
			if (sel < 0) {
				for (int k = 0; k < entries.Count && sel < 0; k++) if (entries[k].Kind != 1) sel = k;
				if (sel < 0) sel = 0;
			}
			SyncSong();
		}

		void Flat(List<int> songs)
		{
			foreach (int i in songs) entries.Add(new Entry { Kind = 0, Song = i, Slot = -1 });
		}

		/// <summary>Folders by `group` (a sort key), named by `name`; a closed one keeps only its header.</summary>
		void Grouped(List<int> songs, Func<int, string> group, Func<string, string> name)
		{
			SortedDictionary<string, List<int>> by = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
			foreach (int i in songs) {
				string k = group(i);
				List<int> l;
				if (!by.TryGetValue(k, out l)) by[k] = l = new List<int>();
				l.Add(i);
			}
			foreach (KeyValuePair<string, List<int>> kv in by) {
				string f = name(kv.Key);
				entries.Add(new Entry { Kind = 1, Song = -1, Slot = -1, Folder = f, Count = kv.Value.Count });
				if (songFolder == null && kv.Value.Contains(songSel)) songFolder = f;
				if (!IsOpen(f)) continue;
				foreach (int i in kv.Value) entries.Add(new Entry { Kind = 0, Song = i, Slot = -1, Folder = f });
			}
		}

		/// <summary>The level folders: GC3's LEVEL n (every difficulty's charts of that level), or GC4's
		/// "Difficulty" -- a folder per difficulty and level (SIMPLE 3, NORMAL 3, HARD 12 ...), by level,
		/// then difficulty.</summary>
		void LevelFolders(List<int> songs)
		{
			songs.Sort(ByTitle);
			bool byDiff = builtGc4;
			SortedDictionary<int, List<Entry>> by = new SortedDictionary<int, List<Entry>>();
			foreach (int i in songs) {
				Song s = game.Songs[i];
				int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
				for (int d = 0; d < 4; d++) {
					int slot = style * 4 + d;
					if (!s.Info.HasChart(slot)) continue;
					int lv = s.Info.Level(slot), key = byDiff ? lv * 4 + d : lv;
					List<Entry> l;
					if (!by.TryGetValue(key, out l)) by[key] = l = new List<Entry>();
					l.Add(new Entry { Kind = 0, Song = i, Slot = slot });
				}
			}
			int want = songSel >= 0 && songSel < game.Songs.Length ? PreferredSlot(game.Songs[songSel]) : -1;
			foreach (KeyValuePair<int, List<Entry>> kv in by) {
				string f = byDiff ? DiffName(kv.Key & 3) + " " + (kv.Key >> 2) : "LEVEL " + kv.Key;
				entries.Add(new Entry { Kind = 1, Song = -1, Slot = -1, Folder = f, Count = kv.Value.Count });
				foreach (Entry e in kv.Value) if (e.Song == songSel && (songFolder == null || e.Slot == want)) songFolder = f;
				if (!IsOpen(f)) continue;
				foreach (Entry e in kv.Value) { Entry x = e; x.Folder = f; entries.Add(x); }
			}
		}

		void SyncSong()
		{
			if (sel >= 0 && sel < entries.Count && entries[sel].Kind == 0) songSel = entries[sel].Song;
		}

		/// <summary>(The autotest) a sort and a search as a player would set them.</summary>
		public void Set(Sort sort, string search)
		{
			query = search ?? "";
			SetMode((int)sort);
		}

		/// <summary>Another sort: its folders all closed, the cursor on the chosen song's folder.</summary>
		void SetMode(int m)
		{
			if (m == (int)Sort.Random) { PickRandom(); return; }
			MenuSounds.Play(MenuSounds.Se.Tab);
			st.sortMode = ((m % Sorts) + Sorts) % Sorts;
			openFolder = null;
			Rebuild();
		}

		/// <summary>RANDOM, the arcade's gacha: a song drawn from those listed, its folder opened, the list
		/// spinning down onto it, then straight on to SELECT MODE with it (its last-played difficulty), as if
		/// it had been chosen.  `instant`: no spin.</summary>
		public void PickRandom(bool instant = false)
		{
			if (leaveAt >= 0f || spinGoal >= 0) return;
			List<int> songs = Listed();
			if (songs.Count == 0) return;
			songSel = songs[rng.Next(songs.Count)];
			Rebuild();
			if (songFolder != null) { openFolder = songFolder; Rebuild(); }
			int goal = sel;
			if (instant || entries.Count < 3) { Choose(goal); return; }
			// the spin: the cursor runs down the list (round it, on GC4's) and slows onto the song
			spinGoal = goal;
			spinSteps = Wraps ? 18 : Mathf.Min(18, goal);
			if (spinSteps < 3) { spinGoal = -1; Choose(goal); return; }
			spinFrom = goal - spinSteps;
			spinDone = 0;
			spinAt = Now;
			SetCursor(spinFrom);
		}

		/// <summary>The seconds into the spin at which it has made `i` steps (they slow down).</summary>
		float SpinTime(int i)
		{
			float t = 0f;
			for (int j = 1; j <= i; j++) { float f = j / (float)spinSteps; t += 0.022f + 0.15f * f * f * f; }
			return t;
		}

		void SpinStep()
		{
			float e = Now - spinAt;
			while (spinDone < spinSteps && e >= SpinTime(spinDone + 1)) spinDone++;
			SetCursor(spinFrom + spinDone);
			if (spinDone >= spinSteps && e >= SpinTime(spinSteps) + 0.22f) { int g = spinGoal; spinGoal = -1; Choose(g); }
		}

		void SetSort(int d) { SetMode((((int)Mode + d) % Sorts + Sorts) % Sorts); }

		/// <summary>Open a folder (closing the one that was open), or close it if it is the open one.</summary>
		void Fold(int k)
		{
			Entry e = entries[k];
			MenuSounds.Play(MenuSounds.Se.Folder);
			openFolder = openFolder == e.Folder ? null : e.Folder;
			int keep = songSel;
			Rebuild();
			// stay on the header
			for (int i = 0; i < entries.Count; i++) if (entries[i].Kind == 1 && entries[i].Folder == e.Folder) { sel = i; break; }
			songSel = keep;
			cardAt = Now;
		}

		/// <summary>(The autotest) open the chosen song's folder and put the cursor on the song.</summary>
		public void OpenSongFolder()
		{
			if (songFolder == null) return;
			openFolder = songFolder;
			Rebuild();
		}

		/// <summary>Close the folder the cursor is in (the cursor to its header); false if it is in none.</summary>
		bool CloseFolder()
		{
			if (query.Length > 0 || sel < 0 || sel >= entries.Count || entries[sel].Kind != 0) return false;
			string f = entries[sel].Folder;
			if (string.IsNullOrEmpty(f) || f != openFolder) return false;
			for (int i = sel; i >= 0; i--) if (entries[i].Kind == 1 && entries[i].Folder == f) { Fold(i); return true; }
			return false;
		}

		void Activate(int k)
		{
			if (k < 0 || k >= entries.Count) return;
			Entry e = entries[k];
			if (e.Kind == 1) { Fold(k); return; }
			Choose(k);
		}

		/// <summary>(The autotest) the chosen song lit and the page fading out, then 	hen.</summary>
		public void Confirm(Action then)
		{
			leaveAt = Now;
			leaveThen = then;
		}

		/// <summary>A song chosen: the card lit, the page fading out, then on to SELECT MODE.</summary>
		void Choose(int k)
		{
			if (k < 0 || k >= entries.Count || entries[k].Kind != 0) return;
			Entry e = entries[k];
			MenuSounds.Play(MenuSounds.Se.Decide);
			sel = k;
			songSel = e.Song;
			leaveAt = Now;
			leaveThen = () => { if (Decide != null) Decide(game.Songs[e.Song], e.Slot); };
		}

		static int Mod(int a, int n) { return n <= 0 ? 0 : ((a % n) + n) % n; }
		int Mod(int a) { return Mod(a, entries.Count); }

		/// <summary>GC4's list wraps round when it holds more than a screenful.</summary>
		bool Wraps { get { return builtGc4 && entries.Count > 9; } }

		/// <summary>The cursor to (virtual) index v: on a wrapping list taken round it, else held to it.</summary>
		void SetCursor(int v)
		{
			if (entries.Count == 0) return;
			int was = sel;
			if (Wraps) { vsel = v; sel = Mod(v); }
			else { sel = Mathf.Clamp(v, 0, entries.Count - 1); vsel = sel; }
			if (sel != was) MenuSounds.Play(MenuSounds.Se.Song);
			SyncSong();
		}

		void Move(int d)
		{
			if (entries.Count == 0) return;
			SetCursor((Wraps ? vsel : sel) + d);
		}

		void Step(int d, bool byFolder) { if (byFolder) Page(d); else Move(d); }

		/// <summary>Jump to the previous / next folder header (or 10 rows).</summary>
		void Page(int d)
		{
			for (int k = sel + d; k >= 0 && k < entries.Count; k += d)
				if (entries[k].Kind == 1) { SetCursor(Wraps ? vsel + (k - sel) : k); return; }
			Move(d * 10);
		}

		void OnText(char c)
		{
			if (game == null || !searching) return;
			Keyboard kb = Keyboard.current;
			if (kb != null && (kb.ctrlKey.isPressed || kb.altKey.isPressed)) return;
			if (char.IsControl(c)) return;
			if (query.Length >= 40) return;
			query += c;
			Rebuild();
		}

		/// <summary>The search box takes the keyboard (a click on it, Ctrl+F or /) until Enter or Esc.</summary>
		public bool Searching { get { return searching; } }

		void Search(bool on)
		{
			searching = on;
		}

		// ---- input --------------------------------------------------------------------------------

		public void Input(Keyboard kb, Gamepad pad)
		{
			if (game == null) return;
			if (builtGc4 != Ui.Gc4) Rebuild();                        // the look changed (Options -> Skin)
			// a choice being made: nothing until the page has gone, then on
			if (leaveAt >= 0f) {
				if (Now - leaveAt >= LeaveSeconds) { leaveAt = -1f; Action then = leaveThen; leaveThen = null; if (then != null) then(); }
				return;
			}
			bool anyGo = (kb != null && (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame)) ||
			             (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame));
			if (spinGoal >= 0) {
				// RANDOM spinning: a press stops it on the song at once
				if (anyGo) { spinDone = spinSteps; spinAt = Now - SpinTime(spinSteps) - 0.22f; }
				SpinStep();
				return;
			}
			int v = 0, tab = 0;
			bool go = false, fav = false, byFolder = false, random = false;
			if (kb != null && searching) {
				// the box has the keys: typing edits, the arrows still move through the results
				bool ctrl = kb.ctrlKey.isPressed;
				if (kb.upArrowKey.isPressed) v = -1;
				if (kb.downArrowKey.isPressed) v = 1;
				if (kb.backspaceKey.wasPressedThisFrame && query.Length > 0) { query = ctrl ? "" : query.Substring(0, query.Length - 1); Rebuild(); }
				if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Search(false);
				if (kb.escapeKey.wasPressedThisFrame) { query = ""; Rebuild(); Search(false); }
			} else if (kb != null) {
				bool ctrl = kb.ctrlKey.isPressed;
				byFolder = kb.shiftKey.isPressed;                     // Shift + up / down: folder to folder
				if (kb.upArrowKey.isPressed || kb.wKey.isPressed) v = -1;
				if (kb.downArrowKey.isPressed || kb.sKey.isPressed) v = 1;
				if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) tab = -1;
				if (kb.rightArrowKey.wasPressedThisFrame || (kb.dKey.wasPressedThisFrame && !ctrl)) tab = 1;
				if (kb.pageUpKey.wasPressedThisFrame || kb.qKey.wasPressedThisFrame) Page(-1);
				if (kb.pageDownKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame) Page(1);
				if (kb.homeKey.wasPressedThisFrame) SetCursor(0);
				if (kb.endKey.wasPressedThisFrame) SetCursor(entries.Count - 1);
				// decide: Enter, Space, or a hit key (F / J, the arcade's buttons)
				if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame ||
				    (!ctrl && (kb.fKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame))) go = true;
				if (kb.backspaceKey.wasPressedThisFrame && query.Length > 0) { query = query.Substring(0, query.Length - 1); Rebuild(); }
				if (kb.escapeKey.wasPressedThisFrame) {
					if (query.Length > 0) { query = ""; Rebuild(); }
					else if (!CloseFolder() && Back != null) Back();
				}
				if ((ctrl && kb.fKey.wasPressedThisFrame) || kb.slashKey.wasPressedThisFrame) Search(true);
				if (ctrl && kb.dKey.wasPressedThisFrame) fav = true;
				if (kb.oKey.wasPressedThisFrame && Options != null) Options();
				if (kb.rKey.wasPressedThisFrame && !ctrl) random = true;
			}
			if (pad != null) {
				Vector2 s = pad.leftStick.ReadValue();
				if (pad.dpad.up.isPressed || s.y > 0.6f) v = -1;
				if (pad.dpad.down.isPressed || s.y < -0.6f) v = 1;
				if (pad.dpad.left.wasPressedThisFrame || pad.leftShoulder.wasPressedThisFrame) tab = -1;
				if (pad.dpad.right.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame) tab = 1;
				if (pad.leftTrigger.wasPressedThisFrame) Page(-1);
				if (pad.rightTrigger.wasPressedThisFrame) Page(1);
				if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) go = true;
				if (pad.buttonNorth.wasPressedThisFrame) fav = true;
				if (pad.rightStickButton.wasPressedThisFrame) random = true;      // (X toggles autoplay here)
				if (pad.buttonEast.wasPressedThisFrame) {
					if (query.Length > 0) { query = ""; Rebuild(); }
					else if (!CloseFolder() && Back != null) Back();
				}
				if (pad.selectButton.wasPressedThisFrame && Options != null) Options();
			}
			float now = Time.unscaledTime;
			if (v != 0) {
				if (v != repeatDir) { Step(v, byFolder); repeatDir = v; repeatAt = now + 0.35f; }
				else if (now >= repeatAt) { Step(v, byFolder); repeatAt = now + (byFolder ? 0.12f : 0.055f); }
			} else {
				repeatDir = 0;
			}
			if (tab != 0) SetSort(tab);
			if (fav && Selected != null) {
				rec.ToggleFavorite(game, Selected);
				if (Mode == Sort.Favorites) Rebuild();
			}
			if (go) Activate(sel);
			else if (random) PickRandom();
		}

		// ---- drawing --------------------------------------------------------------------------------

		string Help(out string legend, out string more)
		{
			if (searching) {
				legend = "[↑↓|] Move   [Enter|] Done   [Esc|] Clear";
				more = "Type a title, an artist or a reading.";
				return "Search the songs.";
			}
			legend = "[↑↓ W S|DPadUD] Select   [←→ A D|LB RB] Change song order   [Enter F J|South] Confirm   [Esc|East] Back";
			more = "[Shift+↑↓|LT RT] folder to folder   [R|R3] random   [/|] search   [Ctrl+D|North] favourite   [Tab|West] autoplay   [O|View] options";
			return "Select a song to play.";
		}

		public void Draw(float t, float dt)
		{
			if (game == null) return;
			float u = Ui.Unit, W = Screen.width, H = Screen.height, now = Now, k = now - opened;
			if (sel != lastSel) { lastSel = sel; cardAt = now; }
			float leave = leaveAt >= 0f ? Mathf.Clamp01((now - leaveAt) / LeaveSeconds) : 0f;
			bool gc4 = Ui.Gc4, tall = Ui.Tall;
			Ui.Page(t);
			Ui.Wash(k);
			Ui.Navigator(u, k);
			float y = Ui.Header("SELECT MUSIC", game.KindName.ToUpperInvariant(), u, k, Ui.Tune);

			// the sort tabs, and the search box at their end
			string[] names = gc4 ? SortNamesGc4 : SortNamesGc3;
			float searchW = tall ? W - 60 * u : Mathf.Min(460 * u, W * 0.26f);
			float tabsW = tall ? W - 40 * u : W - searchW - 70 * u;
			float tw = tabsW / (int)Sort.Count;
			float ty = y + (gc4 ? 12f : 14f) * u, th = (gc4 ? 46f : 44f) * u;
			float ta = Motion.Tabs(k) * (1f - leave);
			using (Ui.Fade(ta)) {
				for (int i = 0; i < (int)Sort.Count; i++) {
					Rect r = new Rect(20 * u + i * tw, ty, tw - 6 * u, th);
					if (i == (int)Sort.Random) {
						// RANDOM: a button, not a sort -- a click draws a song and goes on with it
						if (gc4) Ui.Tab(r, names[i], spinGoal >= 0, u);
						else {
							Ui.Hex(r, 16 * u, Theme.RandomLeft, Theme.RandomRight);
							Ui.Fit(new Rect(r.x + 14 * u, r.y, r.width - 28 * u, r.height), "? " + names[i], 20 * u, Theme.RowText, TextAnchor.MiddleCenter, true);
						}
						if (GUI.Button(r, GUIContent.none, GUIStyle.none)) PickRandom();
						continue;
					}
					Ui.Tab(r, names[i], i == (int)Mode, u);
					if (GUI.Button(r, GUIContent.none, GUIStyle.none) && i != (int)Mode && leaveAt < 0f && spinGoal < 0) SetMode(i);
				}
				Rect sr = tall ? new Rect(30 * u, ty + th + 12 * u, searchW, 46 * u) : new Rect(W - searchW - 30 * u, ty, searchW, th);
				if (searching) Ui.Fill(new Rect(sr.x - 3 * u, sr.y - 3 * u, sr.width + 6 * u, sr.height + 6 * u), Theme.A(Theme.Accent, 0.35f));
				Ui.Fill(sr, Theme.SearchBack);
				Ui.Frame(sr, searching || query.Length > 0 ? Ui.Orange : Theme.SearchFrame, (searching ? 3f : 2f) * u);
				bool blink = (t % 1.0f) < 0.55f;
				string shown = searching ? query + (blink ? "|" : "") : query.Length > 0 ? query : "Search  (click, Ctrl+F or /)";
				Ui.Fit(new Rect(sr.x + 44 * u, sr.y, sr.width - 56 * u, sr.height), shown, 22 * u, searching || query.Length > 0 ? Ui.Ink : Theme.SearchIcon, TextAnchor.MiddleLeft);
				if (GUI.Button(sr, GUIContent.none, GUIStyle.none)) Search(true);
				Ui.Ring(new Vector2(sr.x + 22 * u, sr.center.y - 2 * u), 8 * u, 2.5f * u, Theme.SearchIcon);
				Ui.Line(new Vector2(sr.x + 28 * u, sr.center.y + 4 * u), new Vector2(sr.x + 34 * u, sr.center.y + 10 * u), Theme.SearchIcon, 3f * u);
				y = tall ? sr.yMax : ty + th;
			}
			y = Ui.BandStripes(y + 8 * u, t, u);
			string legend, more;
			string say = Help(out legend, out more);
			float top = y + (gc4 ? 4f : 10f) * u, bottom = Ui.HelpBarTop(legend, more, u) - 14 * u;

			// the list and the card
			if (gc4) {
				DrawOpenList(new Rect(0, top, W, bottom - top), u, dt, k, now, leave, t);
			} else {
				Rect list, card;
				if (tall) {
					float ch = Mathf.Min(560 * u, (bottom - top) * 0.45f);
					card = new Rect(30 * u, top, W - 60 * u, ch);
					list = new Rect(20 * u, card.yMax + 16 * u, W - 40 * u, bottom - card.yMax - 16 * u);
				} else {
					float lw = Mathf.Min(W * 0.5f, 980 * u);
					list = new Rect(20 * u, top, lw, bottom - top);
					card = new Rect(list.xMax + 36 * u, top, W - list.xMax - 66 * u, bottom - top);
				}
				DrawList(list, u, dt, k, leave);
				float ca = Motion.Card(k);
				using (Ui.Pop(ca, 0.94f + 0.06f * ca + 0.02f * leave, card.center)) {
					DrawCard(card, u, t, now);
					Ui.Flash(card, leave * 1.4f);
				}
			}

			int found = 0;
			foreach (Entry e in entries) if (e.Kind == 0) found++;
			string count = query.Length > 0 ? found + (found == 1 ? " song" : " songs") + " found" : "";
			if (spinGoal >= 0) say = "Picking a song at random...";
			Ui.HelpBar(say + (count.Length > 0 ? "   (" + count + ")" : "") + (Status.Length > 0 ? "      " + Status : ""), legend, more, u, k);
			if (leave > 0.45f) Ui.WashOut((leave - 0.45f) / 0.55f);
		}

		// ---- GC4: the list wrapping round the open card ----------------------------------------------------

		void DrawOpenList(Rect area, float u, float dt, float k, float now, float leave, float t)
		{
			int n = entries.Count;
			if (n == 0) {
				Ui.Text(area, Mode == Sort.Favorites && query.Length == 0 ? "No favourites yet. Press [Ctrl+D] on a song to add it." : "No songs found.",
				        28 * u, Ui.Ink, TextAnchor.MiddleCenter);
				return;
			}
			// the cursor on the wrapping list: vsel follows sel by the shortest way
			if (Mod(vsel) != sel) vsel = Wraps ? sel + n * Mathf.RoundToInt((scroll - sel) / n) : sel;
			if (!Wraps) vsel = sel;
			scroll = spinGoal >= 0 ? vsel : Motion.Toward(scroll, vsel, dt, 0.03f);
			if (Mathf.Abs(scroll - vsel) < 0.002f) scroll = vsel;

			bool tall = Ui.Tall, folderOn = entries[sel].Kind == 1;
			float colW = tall ? area.width : Mathf.Min(area.width * 0.6f, 1160 * u);
			float rowH = (tall ? 52f : 44f) * u, pitch = (tall ? 80f : 62f) * u, gap = (tall ? 46f : 34f) * u;
			Song song = Selected;
			float cardH = folderOn ? (tall ? 260f : 200f) * u : CardHeight(song, u, tall);
			cardH = Mathf.Min(cardH, area.height - 2 * pitch - 2 * gap);
			Rect card = new Rect(area.x, area.y + area.height * 0.47f - cardH * 0.5f, colW, cardH);
			float rowW = colW * (tall ? 0.73f : 0.8f);

			// the rows, above and below the card
			int above = Mathf.CeilToInt((card.y - area.y) / pitch) + 1, below = Mathf.CeilToInt((area.yMax - card.yMax) / pitch) + 1;
			int b0 = Mathf.FloorToInt(scroll);
			UnityEngine.Event ev = UnityEngine.Event.current;
			if (ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition) && leaveAt < 0f && spinGoal < 0) {
				Move(ev.delta.y > 0 ? 1 : -1);
				ev.Use();
			}
			for (int d = -above - 1; d <= below + 1; d++) {
				int v = b0 + d;
				if (!Wraps && (v < 0 || v >= n)) continue;
				float f = v - scroll;
				if (Mathf.Abs(f) < 0.02f) continue;
				float yTop, a = 1f;
				float upY = card.y - gap - rowH, downY = card.yMax + gap, midY = card.center.y - rowH * 0.5f;
				if (f <= -1f) yTop = upY + (f + 1f) * pitch;
				else if (f >= 1f) yTop = downY + (f - 1f) * pitch;
				else if (f < 0f) { yTop = Mathf.Lerp(midY, upY, -f); a = -f; }
				else { yTop = Mathf.Lerp(midY, downY, f); a = f; }
				if (yTop < area.y - rowH * 0.3f || yTop + rowH > area.yMax + rowH * 0.3f) continue;
				int e = Mod(v);
				float ra = Motion.Row(k, Mathf.Abs(d)) * a * (1f - Mathf.Clamp01(leave * 2.5f));
				if (ra <= 0.003f) continue;
				Entry en = entries[e];
				Rect r = en.Kind == 1 ? new Rect(area.x + colW * 0.12f, yTop - 1 * u, colW * 0.5f, rowH + 2 * u) : new Rect(area.x + 12 * u, yTop, rowW, rowH);
				using (Ui.Layer(ra, new Vector2((1f - Motion.Row(k, Mathf.Abs(d))) * 60f * u, 0f))) {
					if (en.Kind == 1) FolderBar(r, en, u);
					else SongBar(r, en, u);
					if (GUI.Button(r, GUIContent.none, GUIStyle.none) && leaveAt < 0f && spinGoal < 0) {
						Search(false);
						SetCursor(Wraps ? v : e);
					}
				}
			}

			// the card, opening as it is chosen (its band unfolding from the jacket), lit when chosen
			float ca = Motion.Card(k), open = Motion.Out(now - cardAt, 0f, 0.16f);
			using (Ui.Pop(ca, 0.96f + 0.04f * ca, card.center)) {
				if (folderOn) FolderCard(card, entries[sel], u, open, t);
				else if (song != null) OpenCard(card, song, entries[sel], u, open, t, leave);
				if (GUI.Button(card, GUIContent.none, GUIStyle.none) && leaveAt < 0f && spinGoal < 0) { Search(false); Activate(sel); }
			}
			// beside the list on a wide screen: the chosen song, large
			if (!tall && Skin.Current.Image("menu/navigator.png") == null)
				Showcase(new Rect(card.xMax + 40 * u, area.y + 10 * u, area.xMax - card.xMax - 80 * u, area.height - 20 * u), u, k, t, leave);
		}

		float CardHeight(Song s, float u, bool tall)
		{
			int charts = 3;
			if (s != null) {
				int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
				if (s.Info.HasChart(style * 4 + 3) || game.Info.Kind == GameKind.WaiWaiParty) charts = 4;
			}
			return tall ? (128f + charts * 70f + 18f) * u : (104f + charts * 56f + 14f) * u;
		}

		/// <summary>A song's row: a pale bar, the title in pink, a badge per chart with its rank.</summary>
		void SongBar(Rect r, Entry e, float u)
		{
			Song s = game.Songs[e.Song];
			Ui.HGrad(r, Theme.RowLeft, Theme.RowRight);
			Ui.Frame(r, Theme.RowFrame, Mathf.Max(1f, 1.5f * u));
			int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
			// the badges from the right
			float bh = r.height * 0.62f, bw = bh * 1.35f, bx = r.xMax - 12 * u;
			for (int d = 3; d >= 0; d--) {
				int slot = style * 4 + d;
				if (!s.Info.HasChart(slot)) continue;
				if (d == 3 && game.Info.Kind != GameKind.WaiWaiParty) continue;          // the arcade's EXTRA: the tag above
				bx -= bw - 2 * u;
				ChartRecord cr = rec.Get(game, s, slot);
				string rank = cr != null && cr.score > 0 ? Records.Rank(cr.score) : "--";
				bool lit = e.Slot < 0 || e.Slot == slot;
				Ui.HexBadge(new Rect(bx, r.center.y - bh * 0.5f, bw, bh), Theme.A(Ui.DiffColor(d), lit ? 0.95f : 0.4f), rank,
				            rank == "--" ? Theme.A(Theme.CardTextDim, 0.8f) : Theme.RowText, u);
			}
			if (rec.IsFavorite(game, s)) {
				bx -= 30 * u;
				Ui.Text(new Rect(bx, r.y, 28 * u, r.height), "★", r.height * 0.5f, Theme.Favourite, TextAnchor.MiddleCenter, true, 1.5f * u, Theme.RankRim);
			}
			Ui.Fit(new Rect(r.x + 14 * u, r.y, bx - r.x - 22 * u, r.height), OneLine(s.Title), r.height * 0.56f, Theme.RowText, TextAnchor.MiddleLeft, false, 1.6f * u, Theme.RowTextRim);
			if (s.Info.HasChart(style * 4 + 3)) ExtraTag(new Vector2(r.x + r.width * 0.22f, r.y - 2 * u), style, u);
		}

		/// <summary>The little black EXTRA (MASTER) tag over a row.</summary>
		void ExtraTag(Vector2 at, int style, float u)
		{
			string tag = style == 0 && game.Info.Kind == GameKind.WaiWaiParty ? "MASTER" : "EXTRA";
			Rect xr = new Rect(at.x, at.y - 9 * u, 66 * u, 17 * u);
			Ui.Fill(xr, new Color(0.05f, 0.04f, 0.08f, 0.92f));
			Ui.Frame(xr, Theme.A(Color.white, 0.7f), Mathf.Max(1f, u));
			Ui.Text(xr, tag, 12 * u, Color.white, TextAnchor.MiddleCenter, true);
		}

		/// <summary>A folder's row: a dark rounded bar edged in gold, its name in the middle.</summary>
		void FolderBar(Rect r, Entry e, float u)
		{
			Ui.RoundRect(r, r.height * 0.3f, Theme.FolderLeft, Theme.FolderRight);
			if (Theme.FolderFrame.a > 0.003f) Ui.RoundFrame(r, r.height * 0.3f, Theme.FolderFrame, 2f * u);
			Ui.Fit(new Rect(r.x + 20 * u, r.y, r.width - 40 * u, r.height), e.Folder, r.height * 0.5f, Theme.FolderText, TextAnchor.MiddleCenter, true, 1.2f * u, Theme.FolderTextRim);
			Ui.Text(new Rect(r.x, r.y, r.width - 16 * u, r.height), e.Count.ToString(), r.height * 0.32f, Theme.A(Theme.FolderText, 0.6f), TextAnchor.MiddleRight);
		}

		/// <summary>GC4's open card: the jacket in its hexagon on a cream block, the title strip, the charts.</summary>
		void OpenCard(Rect c, Song s, Entry e, float u, float open, float t, float leave)
		{
			bool tall = Ui.Tall;
			float pad = (tall ? 30f : 22f) * u, js = Mathf.Min(c.height - pad * 2f - 26 * u, (tall ? 300f : 230f) * u);
			Rect block = new Rect(c.x, c.y, js + pad * 2f, c.height);
			Rect jr = new Rect(block.x + pad, c.y + pad, js, js);
			// the hexagon round the jacket, reaching above and below the card, the chevrons at its points
			Vector2 hc = new Vector2(block.center.x, c.center.y);
			float hr = c.height * 0.5f + (tall ? 44f : 32f) * u, hw = block.width * 0.5f + 6 * u;
			Vector2[] hx = { new Vector2(hc.x, hc.y - hr), new Vector2(hc.x + hw, hc.y - hr * 0.55f), new Vector2(hc.x + hw, hc.y + hr * 0.55f),
			                 new Vector2(hc.x, hc.y + hr), new Vector2(hc.x - hw, hc.y + hr * 0.55f), new Vector2(hc.x - hw, hc.y - hr * 0.55f) };
			Ui.Triangle(hx[0], hx[1], hx[5], Theme.A(Theme.CardTop, 0.35f));
			Ui.Triangle(hx[3], hx[4], hx[2], Theme.A(Theme.CardTop, 0.35f));
			for (int i = 0; i < 6; i++) Ui.Line(hx[i], hx[(i + 1) % 6], Theme.A(Theme.CardFrame, 0.9f), 3f * u);
			float bob = Mathf.Sin(t * 5f) * 4f * u;
			Ui.Chevron(new Vector2(hc.x, c.y - (tall ? 22f : 16f) * u - bob), 64 * u, 18 * u, true, Theme.Chevron, 4f * u);
			Ui.Chevron(new Vector2(hc.x, c.yMax + (tall ? 22f : 16f) * u + bob), 64 * u, 18 * u, false, Theme.Chevron, 4f * u);

			// the cream: the block and the title strip, unfolding to the right from the jacket
			using (Ui.Layer(1f, Vector2.zero, new Vector2(Mathf.Lerp(0.25f, 1f, open), 1f), new Vector2(c.x, c.y))) {
				float stripH = (tall ? 112f : 92f) * u;
				Ui.VGrad(block, Theme.CardTop, Theme.CardBottom);
				Ui.HGrad(new Rect(block.xMax, c.y, c.xMax - block.xMax, stripH), Theme.CardTop, Theme.A(Theme.CardBottom, 0.92f));
				Ui.Fill(new Rect(block.xMax, c.y + stripH - 2 * u, c.xMax - block.xMax, 2 * u), Theme.A(Theme.CardFrame, 0.5f));
				using (Ui.Fade(open)) {
					float tx = block.xMax + 16 * u, tw = c.xMax - tx - 20 * u;
					Ui.Fit(new Rect(tx, c.y + 4 * u, tw, stripH * 0.42f), OneLine(s.Title), stripH * 0.32f, Theme.CardTitle, TextAnchor.MiddleLeft, false, 1.2f * u, Theme.CardTitleRim);
					Ui.Fit(new Rect(tx, c.y + stripH * 0.44f, tw, stripH * 0.3f), OneLine(s.Artist), stripH * 0.22f, Theme.CardText, TextAnchor.MiddleLeft);
					string info = GenreName(s.Info.Genre) + (string.IsNullOrEmpty(s.Duration) ? "" : "   " + s.Duration) + "   " + rec.Plays(game, s) + (rec.Plays(game, s) == 1 ? " play" : " plays");
					Ui.Fit(new Rect(tx, c.y + stripH * 0.72f, tw, stripH * 0.24f), info, stripH * 0.16f, Theme.CardTextDim, TextAnchor.MiddleLeft);
					// the charts
					int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
					float rh = (tall ? 58f : 48f) * u, rp = (tall ? 70f : 56f) * u, ry = c.y + stripH + 14 * u;
					int row = 0;
					for (int d = 0; d < 4; d++) {
						int slot = style * 4 + d;
						if (d == 3 && !s.Info.HasChart(slot) && game.Info.Kind != GameKind.WaiWaiParty) continue;
						ChartBar(new Rect(tx - 4 * u, ry + row * rp, c.xMax - tx - 30 * u, rh), s, slot, e.Slot == slot, u);
						row++;
					}
				}
			}
			// the jacket, popping in
			float jp = Motion.Pop(Mathf.Max(0f, open), 0f, 1f, 1.2f);
			using (Ui.Pop(Mathf.Clamp01(open * 3f), Mathf.Lerp(0.8f, 1f, jp), jr.center)) {
				Ui.Fill(new Rect(jr.x - 3 * u, jr.y - 3 * u, jr.width + 6 * u, jr.height + 6 * u), Theme.JacketFrame);
				Jackets.Draw(jr, s, true);
			}
			DotFont.Draw(jr.xMax, jr.yMax + 15 * u, 17 * u, "BPM " + s.Bpm, Theme.CardText, DotFont.Style.Dots, TextAnchor.MiddleRight);
			if (s.Info.HasStyle(1) && s.Info.HasStyle(0))
				Prompts.Draw(new Rect(block.x + pad, jr.yMax + 4 * u, js * 0.6f, 24 * u), (Style == 0 ? "STANDARD" : "ACTIVE") + "  [F2|]", 16 * u, Theme.CardTextDim);
			Ui.Flash(c, leave * 1.4f);
		}

		/// <summary>A chart on the open card: its colour, name and level, the high score, the clear and the rank.</summary>
		void ChartBar(Rect r, Song s, int slot, bool lit, float u)
		{
			bool has = s.Info.HasChart(slot);
			Color dc = Ui.DiffColor(slot & 3);
			float a = has ? 0.95f : 0.35f;
			Ui.HGrad(r, Theme.A(dc, a), Theme.A(Color.Lerp(dc, Color.white, 0.55f), a * 0.75f));
			if (lit) Ui.Frame(r, Theme.Accent, 2.5f * u);
			float nameW = r.width * 0.2f;
			Ui.Fit(new Rect(r.x + 10 * u, r.y, nameW, r.height), DiffName(slot), r.height * 0.4f, Color.white, TextAnchor.MiddleLeft, true, 1.4f * u, Theme.A(Color.Lerp(dc, Color.black, 0.45f), 0.9f));
			if (!has) {
				Ui.Text(new Rect(r.x + nameW + 20 * u, r.y, r.width * 0.5f, r.height), "--", r.height * 0.4f, Theme.A(Color.white, 0.7f), TextAnchor.MiddleLeft, true);
				return;
			}
			float lx = r.x + nameW + 20 * u;
			DotFont.Draw(lx + 2 * u, r.center.y + 2 * u, r.height * 0.72f, s.Info.Level(slot).ToString(), Theme.A(Color.Lerp(dc, Color.black, 0.5f), 0.7f), DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			DotFont.Draw(lx, r.center.y, r.height * 0.72f, s.Info.Level(slot).ToString(), Color.white, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			ChartRecord cr = rec.Get(game, s, slot);
			float sx = lx + r.height * 1.5f;
			Ui.Text(new Rect(sx, r.y + r.height * 0.04f, 200 * u, r.height * 0.34f), "HIGH SCORE", r.height * 0.2f, Theme.A(Theme.CardText, 0.8f), TextAnchor.MiddleLeft, true);
			DotFont.Draw(sx, r.y + r.height * 0.66f, r.height * 0.36f, cr != null && cr.score > 0 ? Ui.Grouped(cr.score) : "-----", Theme.CardText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			float bh = r.height * 0.72f, bw = bh * 1.3f;
			Rect rb = new Rect(r.xMax - bw - 8 * u, r.center.y - bh * 0.5f, bw, bh);
			Ui.HexBadge(rb, Theme.A(Color.white, 0.85f), cr != null && cr.score > 0 ? Records.Rank(cr.score) : "--", cr != null && cr.score > 0 ? Theme.RowText : Theme.CardTextDim, u);
			if (cr != null && cr.clear > 0) {
				float cw = Mathf.Min(130 * u, r.width * 0.2f);
				Ui.ClearBadge(new Rect(rb.x - cw - 10 * u, r.center.y - r.height * 0.22f, cw, r.height * 0.44f), (Clear)cr.clear, u);
			}
		}

		/// <summary>GC4's folder card: dark, the folder's picture where the jacket goes, its name.</summary>
		void FolderCard(Rect c, Entry e, float u, float open, float t)
		{
			bool tall = Ui.Tall;
			float pad = (tall ? 28f : 20f) * u, js = c.height - pad * 2f;
			Vector2 hc = new Vector2(c.x + js * 0.5f + pad, c.center.y);
			float bob = Mathf.Sin(t * 5f) * 4f * u;
			Ui.Chevron(new Vector2(hc.x, c.y - (tall ? 22f : 16f) * u - bob), 60 * u, 16 * u, true, Theme.Chevron, 4f * u);
			Ui.Chevron(new Vector2(hc.x, c.yMax + (tall ? 22f : 16f) * u + bob), 60 * u, 16 * u, false, Theme.Chevron, 4f * u);
			using (Ui.Layer(1f, Vector2.zero, new Vector2(Mathf.Lerp(0.3f, 1f, open), 1f), new Vector2(c.x, c.y))) {
				Ui.HGrad(c, Theme.FolderLeft, Theme.A(Theme.FolderRight, 0.75f));
				Ui.Fill(new Rect(c.x, c.y, c.width, 2 * u), Theme.A(Theme.FolderFrame, 0.8f));
				Ui.Fill(new Rect(c.x, c.yMax - 2 * u, c.width, 2 * u), Theme.A(Theme.FolderFrame, 0.8f));
				Rect jr = new Rect(c.x + pad, c.y + pad, js, js);
				Ui.Fill(jr, new Color(0.06f, 0.08f, 0.16f, 0.95f));
				Ui.Frame(jr, new Color(0.35f, 0.75f, 0.85f), 3f * u);
				Ui.FolderIcon(new Rect(jr.x + js * 0.14f, jr.y + js * 0.16f, js * 0.72f, js * 0.68f), u);
				using (Ui.Fade(open)) {
					float tx = jr.xMax + 28 * u, tw = c.xMax - tx - 120 * u;
					Ui.Text(new Rect(tx, c.y + pad, tw, 40 * u), "Folder :  Select a song from", 26 * u, Theme.Chevron, TextAnchor.MiddleLeft);
					Ui.Fit(new Rect(tx, c.y + pad + 40 * u, tw, 64 * u), e.Folder, 48 * u, Theme.FolderText, TextAnchor.MiddleLeft, true, 1.5f * u, Theme.FolderTextRim);
					Ui.Text(new Rect(tx, c.y + pad + 108 * u, tw, 34 * u), e.Count + (e.Count == 1 ? " song" : " songs") + (IsOpen(e.Folder) ? "   (open)" : ""), 22 * u,
					        Theme.A(Theme.FolderText, 0.75f), TextAnchor.MiddleLeft);
					Prompts.Draw(new Rect(c.xMax - 120 * u, c.y + pad, 100 * u, 60 * u), "[Enter|South]", 34 * u, Theme.FolderText, TextAnchor.MiddleCenter);
				}
			}
		}

		/// <summary>Beside GC4's list on a wide screen: the chosen song's jacket, large, floating, with its title.</summary>
		void Showcase(Rect r, float u, float k, float t, float leave)
		{
			if (r.width < 240 * u) return;
			float a = Motion.Out(k, 0.2f, 0.35f) * (1f - Mathf.Clamp01(leave * 2f));
			Song s = Selected;
			bool folder = sel >= 0 && sel < entries.Count && entries[sel].Kind == 1;
			float js = Mathf.Min(r.width * 0.72f, r.height * 0.6f);
			float fl = Mathf.Sin(t * 1.3f) * 7f * u;
			Rect jr = new Rect(r.center.x - js * 0.5f, r.y + r.height * 0.06f + fl, js, js);
			using (Ui.Layer(a, new Vector2((1f - a) * 50f * u, 0f))) {
				Ui.Glow(jr.center, js * 0.8f, Theme.A(Theme.Wash, 0.28f), Theme.A(Theme.Wash, 0f));
				if (folder) {
					Ui.FolderIcon(new Rect(jr.x + js * 0.1f, jr.y + js * 0.15f, js * 0.8f, js * 0.7f), u);
					Ui.Fit(new Rect(r.x, jr.yMax + 24 * u, r.width, 60 * u), entries[sel].Folder, 46 * u, Theme.Text, TextAnchor.MiddleCenter, true, 2f * u, Theme.TextShadow);
					return;
				}
				if (s == null) return;
				Ui.Fill(new Rect(jr.x + 10 * u, jr.y + 14 * u, js, js), Theme.A(Theme.TextShadow, 0.6f));
				Ui.Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, js + 8 * u, js + 8 * u), Theme.A(Color.white, 0.9f));
				Jackets.Draw(jr, s, true);
				Ui.Fit(new Rect(r.x, jr.yMax + 24 * u, r.width, 56 * u), OneLine(s.Title), 40 * u, Theme.Text, TextAnchor.MiddleCenter, true, 2f * u, Theme.A(Theme.CardTitle, 0.9f));
				Ui.Fit(new Rect(r.x, jr.yMax + 82 * u, r.width, 36 * u), OneLine(s.Artist), 26 * u, Theme.TextDim, TextAnchor.MiddleCenter);
				Ui.Text(new Rect(r.x, jr.yMax + 122 * u, r.width, 30 * u), "BPM " + s.Bpm + (string.IsNullOrEmpty(s.Duration) ? "" : "      " + s.Duration), 22 * u,
				        Theme.TextDim, TextAnchor.MiddleCenter, true);
			}
		}

		// ---- GC3: the list and the card beside it ------------------------------------------------------

		void DrawList(Rect area, float u, float dt, float k, float leave)
		{
			float rowH = 62 * u, gap = 8 * u;
			int visible = Mathf.Max(1, (int)(area.height / (rowH + gap)));
			float target = Mathf.Clamp(sel - visible * 0.42f, 0, Mathf.Max(0, entries.Count - visible));
			scroll = spinGoal >= 0 ? target : Motion.Toward(scroll, target, dt, 0.06f);
			if (Mathf.Abs(scroll - target) < 0.002f) scroll = target;

			UnityEngine.Event ev = UnityEngine.Event.current;
			if (ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition) && leaveAt < 0f && spinGoal < 0) {
				Move(ev.delta.y > 0 ? 1 : -1);
				ev.Use();
			}
			if (entries.Count == 0) {
				Ui.Text(area, Mode == Sort.Favorites && query.Length == 0 ? "No favourites yet. Press Ctrl+D (or Y) on a song to add it." : "No songs found.",
				        26 * u, Ui.Ink, TextAnchor.MiddleCenter);
				return;
			}
			int first = Mathf.Max(0, (int)scroll - 1), last = Mathf.Min(entries.Count, (int)scroll + visible + 2);
			for (int i = first; i < last; i++) {
				Rect r = new Rect(area.x, area.y + (i - scroll) * (rowH + gap) + gap, area.width - 10 * u, rowH);
				if (r.y < area.y - 1f || r.yMax > area.yMax + 1f) continue;          // the shapes are not clipped: whole rows only
				Entry e = entries[i];
				bool on = i == sel;
				float ra = Motion.Row(k, Mathf.Abs(i - sel));
				using (Ui.Layer(ra * (on ? 1f : 1f - Mathf.Clamp01(leave * 2.5f)), new Vector2((1f - ra) * 60f * u, 0f))) {
					if (e.Kind == 1) FolderRow(r, e, on, u);
					else SongRow(r, e, on, u);
					if (on) Ui.Flash(r, leave * 1.4f);
					if (GUI.Button(r, GUIContent.none, GUIStyle.none) && leaveAt < 0f && spinGoal < 0) {
						Search(false);
						if (on) Activate(i);
						else SetCursor(i);
					}
				}
			}
		}

		void FolderRow(Rect r, Entry e, bool on, float u)
		{
			Rect g = r;
			Rect b = new Rect(g.x, g.y + 8 * u, g.width * 0.8f, g.height - 16 * u);
			Ui.HGrad(b, Theme.FolderLeft, Theme.FolderRight);
			if (Theme.FolderFrame.a > 0.003f) Ui.Frame(b, Theme.FolderFrame, 2f * u);
			if (on) Ui.Frame(b, Ui.Orange, 3f * u);
			bool isOpen = IsOpen(e.Folder);
			Ui.Text(new Rect(r.x + 18 * u, r.y, r.width, r.height), (isOpen ? "▼ " : "▶ ") + e.Folder + "   (" + e.Count + ")", 26 * u, Theme.FolderText,
			        TextAnchor.MiddleLeft, true, 1.5f * u, Theme.FolderTextRim);
		}

		void SongRow(Rect r, Entry e, bool on, float u)
		{
			Song s = game.Songs[e.Song];
			Rect g = r;
			if (on) {
				Ui.HGrad(new Rect(g.x - 4 * u, g.y - 4 * u, g.width + 8 * u, g.height + 8 * u), Theme.RowGlow, Theme.A(Theme.RowGlow, 0.35f));
				Ui.HGrad(g, Theme.RowOnLeft, Theme.RowOnRight);
			} else {
				Ui.HGrad(g, Theme.RowLeft, Theme.RowRight);
			}
			Ui.Frame(g, on ? Theme.RowOnFrame : Theme.RowFrame, 2f * u);
			float js = r.height - 10 * u;
			Jackets.Draw(new Rect(g.x + 5 * u, g.y + 5 * u, js, js), s);

			// the squares from the right: each chart's level in its difficulty's colour, with its rank
			// (or the one chart of a LEVEL folder)
			int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
			float bs = r.height - 18 * u, bx = r.xMax - 10 * u;
			for (int d = 3; d >= 0; d--) {
				int slot = style * 4 + d;
				if (e.Slot >= 0 && slot != e.Slot) continue;
				if (!s.Info.HasChart(slot)) continue;
				bx -= bs + 4 * u;
				ChartRecord cr = rec.Get(game, s, slot);
				LevelSquare(new Rect(bx, r.y + 9 * u, bs, bs), d, s.Info.Level(slot), cr != null ? Records.Rank(cr.score) : "", u);
			}
			if (e.Slot >= 0) {
				Rect dr = new Rect(bx - 116 * u, r.y + 12 * u, 108 * u, r.height - 24 * u);
				Ui.Slant(dr, 10 * u, Ui.DiffColor(e.Slot & 3), Color.Lerp(Ui.DiffColor(e.Slot & 3), Color.white, 0.5f));
				Ui.Fit(dr, DiffName(e.Slot), 20 * u, Ui.Ink, TextAnchor.MiddleCenter, true);          // (the level is in its square)
				bx = dr.x;
			}
			if (rec.IsFavorite(game, s)) {
				bx -= 34 * u;
				Ui.Text(new Rect(bx, r.y, 30 * u, r.height), "★", 28 * u, Theme.Favourite, TextAnchor.MiddleCenter, true, 1.5f * u, Theme.RankRim);
			}
			Rect tr = new Rect(r.x + js + 20 * u, r.y, bx - (r.x + js + 28 * u), r.height);
			Ui.Fit(tr, OneLine(s.Title), 28 * u, Theme.RowText, TextAnchor.MiddleLeft, false, 1.6f * u, Theme.RowTextRim);
			if (e.Slot < 0 && s.Info.HasChart(style * 4 + 3)) {
				Rect xr = new Rect(r.x + js + 18 * u, r.y - 9 * u, 64 * u, 16 * u);
				Ui.Fill(xr, Theme.BadgeTop);
				Ui.Text(xr, style == 0 && game.Info.Kind == GameKind.WaiWaiParty ? "MASTER" : "EXTRA", 12 * u, Theme.BadgeText, TextAnchor.MiddleCenter, true);
			}
		}

		/// <summary>A chart's square: its level on its difficulty's colour, its rank in the corner.</summary>
		static void LevelSquare(Rect r, int d, int level, string rank, float u)
		{
			Color dc = Ui.DiffColor(d);
			Ui.VGrad(r, Color.Lerp(dc, Color.white, 0.35f), Color.Lerp(dc, Color.black, 0.18f));
			Ui.Frame(r, Theme.BadgeFrame, Mathf.Max(1f, 1.5f * u));
			float h = r.height * (level >= 10 ? 0.5f : 0.58f);
			float cx = r.x + r.width * (rank.Length > 0 ? 0.42f : 0.5f), cy = r.y + r.height * 0.5f;
			DotFont.Draw(cx + h * 0.07f, cy + h * 0.07f, h, level.ToString(), Theme.TextShadow, DotFont.Style.Blocks, TextAnchor.MiddleCenter);
			DotFont.Draw(cx, cy, h, level.ToString(), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleCenter);
			if (rank.Length > 0)
				Ui.Text(new Rect(r.x + r.width * 0.5f, r.y + r.height * 0.52f, r.width * 0.5f, r.height * 0.46f), rank, r.height * 0.3f, Theme.Rank,
				        TextAnchor.MiddleCenter, true, 1.2f * u, Theme.RankRim);
		}

		public string DiffName(int slot)
		{
			bool wwp = game.Info.Kind == GameKind.WaiWaiParty;
			string[] n = wwp ? new[] { "EASY", "NORMAL", "HARD", "MASTER" } : new[] { "SIMPLE", "NORMAL", "HARD", "EXTRA" };
			return n[slot & 3];
		}

		void DrawCard(Rect c, float u, float t, float now)
		{
			Song s = Selected;
			bool folder = sel >= 0 && sel < entries.Count && entries[sel].Kind == 1;
			// the orange card
			Ui.HGrad(new Rect(c.x - 6 * u, c.y - 6 * u, c.width + 12 * u, c.height + 12 * u), Theme.A(Theme.CardFrame, 0.25f), Theme.A(Theme.CardTop, 0.1f));
			Ui.VGrad(c, Theme.CardTop, Theme.CardBottom);
			Ui.Frame(c, Theme.CardFrame, 3f * u);
			// its content changing: the new one fading and sliding in
			float open = Motion.Out(now - cardAt, 0f, 0.18f);
			using (Ui.Layer(open, new Vector2((1f - open) * 24f * u, 0f))) {
				if (folder) {
					Entry e = entries[sel];
					Ui.Shadowed(new Rect(c.x, c.y, c.width, c.height * 0.5f), e.Folder, 56 * u, Theme.CardTitle, TextAnchor.LowerCenter, true);
					Prompts.Draw(new Rect(c.x, c.y + c.height * 0.5f, c.width, 60 * u), e.Count + (e.Count == 1 ? " song" : " songs") + "   ·   [Enter|South] " + (IsOpen(e.Folder) ? "to close" : "to open"),
					             26 * u, Theme.CardText, TextAnchor.MiddleCenter);
					return;
				}
				if (s == null) return;
				float pad = 24 * u;
				bool wide = c.width > c.height * 1.3f;           // the tall screen's card: the charts beside the jacket
				float js = wide ? Mathf.Min(c.height - 2 * pad - 40 * u, c.width * 0.3f) : Mathf.Min(c.width * 0.42f, c.height * 0.4f);
				Rect jr = new Rect(c.x + pad, c.y + pad, js, js);
				Ui.Fill(new Rect(jr.x - 4 * u, jr.y - 4 * u, jr.width + 8 * u, jr.height + 8 * u), Theme.A(Theme.JacketBack, 0.8f));
				Jackets.Draw(jr, s, true);
				float tx = jr.xMax + 24 * u, tw = c.xMax - tx - pad;
				Ui.Fit(new Rect(tx, c.y + pad, tw, 56 * u), OneLine(s.Title), 42 * u, Theme.CardTitle, TextAnchor.MiddleLeft, true, 2f * u, Theme.CardTitleRim);
				Ui.Fill(new Rect(tx, c.y + pad + 60 * u, tw, 2 * u), Theme.A(Theme.CardTitle, 0.8f));
				Ui.Fit(new Rect(tx, c.y + pad + 66 * u, tw, 40 * u), OneLine(s.Artist), 26 * u, Theme.CardText, TextAnchor.MiddleLeft);
				string info = GenreName(s.Info.Genre) + "   ·   " + rec.Plays(game, s) + (rec.Plays(game, s) == 1 ? " play" : " plays") + (rec.IsFavorite(game, s) ? "   ·   ★" : "");
				Ui.Fit(new Rect(tx, c.y + pad + 108 * u, tw, 30 * u), info, 20 * u, Theme.CardTextDim, TextAnchor.MiddleLeft);
				Ui.Text(new Rect(tx, c.y + pad + 140 * u, tw, 30 * u), "BPM " + s.Bpm + (string.IsNullOrEmpty(s.Duration) ? "" : "      " + s.Duration), 22 * u,
				        Theme.CardText, TextAnchor.MiddleLeft, true);

				// the charts
				int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
				float rx = wide ? tx : c.x + pad, ry = wide ? c.y + pad + 206 * u : jr.yMax + 50 * u;
				float rw = c.xMax - pad - rx, rh = Mathf.Min(84 * u, (c.yMax - pad - ry) / 4f - 8 * u);
				if (s.Info.HasStyle(1)) {
					Prompts.Draw(new Rect(rx, ry - 32 * u, rw, 28 * u), (style == 0 ? "STANDARD" : "ACTIVE") + (s.Info.HasStyle(1 - style) ? "   [F2|] " + (style == 0 ? "ACTIVE" : "STANDARD") : ""),
					             20 * u, Theme.CardText, TextAnchor.MiddleLeft, true);
				}
				for (int d = 0; d < 4; d++) {
					Rect r = new Rect(rx, ry + d * (rh + 8 * u), rw, rh);
					ChartRow(r, s, style * 4 + d, u);
				}
			}
		}

		void ChartRow(Rect r, Song s, int slot, float u)
		{
			bool has = s.Info.HasChart(slot);
			Color dc = Ui.DiffColor(slot & 3);
			float nameW = r.width * 0.34f;
			Rect nr = new Rect(r.x, r.y, nameW + 20 * u, r.height);
			Ui.Slant(nr, 14 * u, has ? dc : Theme.A(Theme.TabOffTop, 0.5f), has ? Color.Lerp(dc, Color.white, 0.55f) : Theme.A(Theme.TabOffTop, 0.4f));
			Rect dark = new Rect(r.x + nameW, r.y, r.width - nameW, r.height);
			Ui.Slant(dark, 14 * u, Theme.A(Theme.PanelTop, has ? 1f : 0.45f), Theme.A(Theme.PanelBottom, has ? 1f : 0.45f));
			Ui.Shadowed(new Rect(r.x + 16 * u, r.y, nameW * 0.62f, r.height), DiffName(slot), r.height * 0.34f, Color.white, TextAnchor.MiddleLeft, true);
			if (!has) return;
			ModeSelect.Level(r.x + nameW - 6 * u, r.center.y, r.height * 0.6f, s.Info.Level(slot));
			ChartRecord cr = rec.Get(game, s, slot);
			float x = dark.x + 30 * u;
			Ui.Text(new Rect(x, r.y + r.height * 0.08f, 200 * u, r.height * 0.32f), "HIGH SCORE", r.height * 0.2f, Theme.PanelLabel, TextAnchor.MiddleLeft, true);
			DotFont.Draw(x, r.y + r.height * 0.64f, r.height * 0.36f, Ui.Grouped(cr != null ? cr.score : 0), Theme.PanelText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			float bw = Mathf.Min(150 * u, dark.width * 0.3f), rs = r.height - 16 * u;
			Rect rb = new Rect(r.xMax - rs - 10 * u, r.y + 8 * u, rs, rs);
			Ui.RankBadge(rb, cr != null ? Records.Rank(cr.score) : "", u);
			if (cr != null) Ui.ClearBadge(new Rect(rb.x - bw - 10 * u, r.center.y - 14 * u, bw, 28 * u), (Clear)cr.clear, u);
		}
	}
}
