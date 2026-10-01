// SongSelect.cs -- SELECT MUSIC, after the arcade's: sort tabs across the top
// (new, genre, level, title, artist, score, play count, favourites) and RANDOM,
// which is not a sort but the arcade's gacha: it picks a song from those listed
// and goes straight on with it (SELECT MODE),
// the songs in folders under light-blue headers -- closed to begin with, one
// open at a time (Enter opens or closes one, Esc / B closes the one you are
// in, Shift+up / down and Q / E jump folder to folder) -- each row a pink bar
// with the jacket, the title and a square per chart with its level (in the
// difficulty's colour) and rank, and the chosen song's card beside the list
// (below it on a tall screen) with its charts' levels, high scores, clears
// and ranks.  Typing searches the titles, artists and readings (every folder
// open); Ctrl+D (a pad's Y) marks a favourite.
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

		static readonly string[] SortNames = { "NEW", "GENRE", "LEVEL", "TITLE", "ARTIST", "SCORE", "PLAYS", "FAVORITES", "RANDOM" };
		static readonly string[] GenresArcade = { "OTHER", "ANIME / POP", "VOCALOID", "GAME", "VARIETY", "ORIGINAL" };
		static readonly string[] GenresArcadeLater = { "OTHER", "ANIME / POP", "VOCALOID", "MUSIC GAME", "GAME", "VARIETY", "ORIGINAL", "TOUHOU" };
		static readonly string[] GenresWwp = { "OTHER", "ANIME / POP", "VOCALOID", "VARIETY", "GAME", "MUSIC GAME", "ORIGINAL", "TOUHOU" };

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
		bool listening, searching;
		readonly System.Random rng = new System.Random();
		static readonly CompareInfo Cmp = CultureInfo.InvariantCulture.CompareInfo;
		const CompareOptions CmpOpt = CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

		public Sort Mode { get { return (Sort)Mathf.Clamp(st.sortMode, 0, Sorts - 1); } }
		public Song Selected { get { return songSel >= 0 && game != null ? game.Songs[songSel] : null; } }

		public void Open(Game g, Records r, Settings s, int song)
		{
			rec = r;
			st = s;
			if (game != g) { openFolder = null; arcadeGenres = null; }
			game = g;
			songSel = Mathf.Clamp(song, 0, g.Songs.Length - 1);
			Rebuild();
			scroll = Mathf.Max(0, sel - 4);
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
				foreach (Song s in game.Songs) max = Math.Max(max, s.Info.Genre);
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

		void LevelFolders(List<int> songs)
		{
			songs.Sort(ByTitle);
			SortedDictionary<int, List<Entry>> by = new SortedDictionary<int, List<Entry>>();
			foreach (int i in songs) {
				Song s = game.Songs[i];
				int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
				for (int d = 0; d < 4; d++) {
					int slot = style * 4 + d;
					if (!s.Info.HasChart(slot)) continue;
					int lv = s.Info.Level(slot);
					List<Entry> l;
					if (!by.TryGetValue(lv, out l)) by[lv] = l = new List<Entry>();
					l.Add(new Entry { Kind = 0, Song = i, Slot = slot });
				}
			}
			int want = songSel >= 0 && songSel < game.Songs.Length ? PreferredSlot(game.Songs[songSel]) : -1;
			foreach (KeyValuePair<int, List<Entry>> kv in by) {
				string f = "LEVEL " + kv.Key;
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
			st.sortMode = ((m % Sorts) + Sorts) % Sorts;
			openFolder = null;
			Rebuild();
		}

		/// <summary>RANDOM, the arcade's gacha: a song drawn from those listed, its folder opened on it, and
		/// straight on to SELECT MODE with it (its last-played difficulty), as if it had been chosen.</summary>
		public void PickRandom()
		{
			List<int> songs = Listed();
			if (songs.Count == 0) return;
			songSel = songs[rng.Next(songs.Count)];
			Rebuild();
			if (songFolder != null) { openFolder = songFolder; Rebuild(); }
			if (Decide != null) Decide(game.Songs[songSel], -1);
		}

		void SetSort(int d) { SetMode((((int)Mode + d) % Sorts + Sorts) % Sorts); }

		/// <summary>Open a folder (closing the one that was open), or close it if it is the open one.</summary>
		void Fold(int k)
		{
			Entry e = entries[k];
			openFolder = openFolder == e.Folder ? null : e.Folder;
			int keep = songSel;
			Rebuild();
			// stay on the header
			for (int i = 0; i < entries.Count; i++) if (entries[i].Kind == 1 && entries[i].Folder == e.Folder) { sel = i; break; }
			songSel = keep;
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
			songSel = e.Song;
			if (Decide != null) Decide(game.Songs[e.Song], e.Slot);
		}

		void Move(int d)
		{
			if (entries.Count == 0) return;
			sel = Mathf.Clamp(sel + d, 0, entries.Count - 1);
			SyncSong();
		}

		void Step(int d, bool byFolder) { if (byFolder) Page(d); else Move(d); }

		/// <summary>Jump to the previous / next folder header (or 10 rows).</summary>
		void Page(int d)
		{
			for (int k = sel + d; k >= 0 && k < entries.Count; k += d)
				if (entries[k].Kind == 1) { sel = k; SyncSong(); return; }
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
				if (kb.homeKey.wasPressedThisFrame) { sel = 0; SyncSong(); }
				if (kb.endKey.wasPressedThisFrame) { sel = entries.Count - 1; SyncSong(); }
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

		public void Draw(float t, float dt)
		{
			if (game == null) return;
			float u = Ui.Unit, W = Screen.width, H = Screen.height;
			Ui.Page(t);
			float y = Ui.Header("SELECT MUSIC", game.KindName.ToUpperInvariant(), u);

			// the sort tabs, and the search box at their end
			bool tall = H > W * 1.1f;
			float searchW = tall ? W - 60 * u : Mathf.Min(460 * u, W * 0.26f);
			float tabsW = tall ? W - 40 * u : W - searchW - 70 * u;
			float tw = tabsW / (int)Sort.Count;
			float ty = y + 14 * u, th = 44 * u;
			for (int i = 0; i < (int)Sort.Count; i++) {
				Rect r = new Rect(20 * u + i * tw, ty, tw - 6 * u, th);
				if (i == (int)Sort.Random) {
					// RANDOM: a button, not a sort -- a click draws a song and goes on with it
					Ui.Hex(r, 16 * u, Theme.RandomLeft, Theme.RandomRight);
					Ui.Fit(new Rect(r.x + 14 * u, r.y, r.width - 28 * u, r.height), "? " + SortNames[i], 20 * u, Theme.RowText, TextAnchor.MiddleCenter, true);
					if (GUI.Button(r, GUIContent.none, GUIStyle.none)) PickRandom();
					continue;
				}
				bool on = i == (int)Mode;
				if (on) Ui.Hex(r, 16 * u, Theme.TabOnTop, Theme.TabOnBottom);
				else Ui.Hex(r, 16 * u, Theme.TabOffTop, Theme.TabOffBottom);
				Ui.Fit(new Rect(r.x + 14 * u, r.y, r.width - 28 * u, r.height), (on ? "« " : "") + SortNames[i] + (on ? " »" : ""), 20 * u,
				       on ? Theme.TabOnText : Theme.TabOffText, TextAnchor.MiddleCenter, true);
				if (GUI.Button(r, GUIContent.none, GUIStyle.none) && i != (int)Mode) SetMode(i);
			}
			Rect sr = tall ? new Rect(30 * u, ty + th + 12 * u, searchW, 46 * u) : new Rect(W - searchW - 30 * u, ty, searchW, th);
			if (searching) Ui.Fill(new Rect(sr.x - 3 * u, sr.y - 3 * u, sr.width + 6 * u, sr.height + 6 * u), Theme.A(Theme.Accent, 0.35f));
			Ui.Fill(sr, Theme.SearchBack);
			Ui.Frame(sr, searching || query.Length > 0 ? Ui.Orange : Theme.SearchFrame, (searching ? 3f : 2f) * u);
			bool blink = (t % 1.0f) < 0.55f;
			string shown = searching ? query + (blink ? "|" : "") : query.Length > 0 ? query : "search  (click, Ctrl+F or /)";
			Ui.Fit(new Rect(sr.x + 44 * u, sr.y, sr.width - 56 * u, sr.height), shown, 22 * u, searching || query.Length > 0 ? Ui.Ink : Theme.SearchIcon, TextAnchor.MiddleLeft);
			if (GUI.Button(sr, GUIContent.none, GUIStyle.none)) Search(true);
			Ui.Ring(new Vector2(sr.x + 22 * u, sr.center.y - 2 * u), 8 * u, 2.5f * u, Theme.SearchIcon);
			Ui.Line(new Vector2(sr.x + 28 * u, sr.center.y + 4 * u), new Vector2(sr.x + 34 * u, sr.center.y + 10 * u), Theme.SearchIcon, 3f * u);
			string help = searching ? "Type to search titles, artists and readings   [↑↓|] move through the results   [Enter|] done   [Esc|] clear"
			                        : "[↑↓ W S|DPadUD] select   [Shift+↑↓|LT RT] folder to folder   [←→ A D|LB RB] sort   [Enter F J|South] decide / open   [Esc|East] close / back   [R|R3] random   [/|] search   [Ctrl+D|North] favourite   [Tab|West] autoplay   [O|View] options";
			float top = (tall ? sr.yMax : ty + th) + 18 * u, bottom = Ui.HelpBarTop(help, u) - 14 * u;

			// the list and the card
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
			DrawList(list, u, dt);
			DrawCard(card, u, t);

			int found = 0;
			foreach (Entry e in entries) if (e.Kind == 0) found++;
			string count = query.Length > 0 ? found + (found == 1 ? " song" : " songs") + " found" : "";
			Ui.HelpBar("Choose a song to play." + (count.Length > 0 ? "   (" + count + ")" : "") + (Status.Length > 0 ? "      " + Status : ""), help, u);
		}

		void DrawList(Rect area, float u, float dt)
		{
			float rowH = 62 * u, gap = 8 * u;
			int visible = Mathf.Max(1, (int)(area.height / (rowH + gap)));
			float target = Mathf.Clamp(sel - visible * 0.42f, 0, Mathf.Max(0, entries.Count - visible));
			scroll = Mathf.Lerp(scroll, target, 1f - Mathf.Exp(-dt * 16f));
			if (Mathf.Abs(scroll - target) < 0.002f) scroll = target;

			UnityEngine.Event ev = UnityEngine.Event.current;
			if (ev.type == EventType.ScrollWheel && area.Contains(ev.mousePosition)) {
				Move(ev.delta.y > 0 ? 1 : -1);
				ev.Use();
			}
			if (entries.Count == 0) {
				Ui.Text(area, Mode == Sort.Favorites && query.Length == 0 ? "No favourites yet: Ctrl+D (or Y) marks the song you are on." : "No songs found.",
				        26 * u, Ui.Ink, TextAnchor.MiddleCenter);
				return;
			}
			int first = Mathf.Max(0, (int)scroll - 1), last = Mathf.Min(entries.Count, (int)scroll + visible + 2);
			for (int k = first; k < last; k++) {
				Rect r = new Rect(area.x, area.y + (k - scroll) * (rowH + gap) + gap, area.width - 10 * u, rowH);
				if (r.y < area.y - 1f || r.yMax > area.yMax + 1f) continue;          // the shapes are not clipped: whole rows only
				Entry e = entries[k];
				bool on = k == sel;
				if (e.Kind == 1) FolderRow(r, e, on, u);
				else SongRow(r, e, on, u);
				if (GUI.Button(r, GUIContent.none, GUIStyle.none)) {
					Search(false);
					if (on) Activate(k);
					else { sel = k; SyncSong(); }
				}
			}
		}

		void FolderRow(Rect r, Entry e, bool on, float u)
		{
			Rect g = r;
			Rect b = new Rect(g.x, g.y + 8 * u, g.width * 0.8f, g.height - 16 * u);
			Ui.HGrad(b, Theme.FolderLeft, Theme.FolderRight);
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

		void DrawCard(Rect c, float u, float t)
		{
			Song s = Selected;
			bool folder = sel >= 0 && sel < entries.Count && entries[sel].Kind == 1;
			// the orange card
			Ui.HGrad(new Rect(c.x - 6 * u, c.y - 6 * u, c.width + 12 * u, c.height + 12 * u), Theme.A(Theme.CardFrame, 0.25f), Theme.A(Theme.CardTop, 0.1f));
			Ui.VGrad(c, Theme.CardTop, Theme.CardBottom);
			Ui.Frame(c, Theme.CardFrame, 3f * u);
			if (folder) {
				Entry e = entries[sel];
				Ui.Shadowed(new Rect(c.x, c.y, c.width, c.height * 0.5f), e.Folder, 56 * u, Theme.RowText, TextAnchor.LowerCenter, true);
				Prompts.Draw(new Rect(c.x, c.y + c.height * 0.5f, c.width, 60 * u), e.Count + (e.Count == 1 ? " song" : " songs") + "   ·   [Enter|South] " + (IsOpen(e.Folder) ? "closes" : "opens") + " it",
				             26 * u, Ui.Ink, TextAnchor.MiddleCenter);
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
			Ui.Fit(new Rect(tx, c.y + pad, tw, 56 * u), OneLine(s.Title), 42 * u, Theme.RowText, TextAnchor.MiddleLeft, true, 2f * u, Theme.CardTitleRim);
			Ui.Fill(new Rect(tx, c.y + pad + 60 * u, tw, 2 * u), Theme.A(Theme.RowText, 0.8f));
			Ui.Fit(new Rect(tx, c.y + pad + 66 * u, tw, 40 * u), OneLine(s.Artist), 26 * u, Theme.CardText, TextAnchor.MiddleLeft);
			string info = GenreName(s.Info.Genre) + "   ·   plays " + rec.Plays(game, s) + (rec.IsFavorite(game, s) ? "   ·   ★ favourite" : "");
			Ui.Fit(new Rect(tx, c.y + pad + 108 * u, tw, 30 * u), info, 20 * u, Theme.CardTextDim, TextAnchor.MiddleLeft);
			Ui.Text(new Rect(tx, c.y + pad + 140 * u, tw, 30 * u), "BPM " + s.Bpm + (string.IsNullOrEmpty(s.Duration) ? "" : "      " + s.Duration), 22 * u,
			        Theme.CardText, TextAnchor.MiddleLeft, true);

			// the charts
			int style = s.Info.HasStyle(Style) ? Style : (s.Info.HasStyle(0) ? 0 : 1);
			float rx = wide ? tx : c.x + pad, ry = wide ? c.y + pad + 190 * u : jr.yMax + 50 * u;
			float rw = c.xMax - pad - rx, rh = Mathf.Min(84 * u, (c.yMax - pad - ry) / 4f - 8 * u);
			if (s.Info.HasStyle(1)) {
				Ui.Text(new Rect(rx, ry - 34 * u, rw, 30 * u), (style == 0 ? "STANDARD" : "ACTIVE") + (s.Info.HasStyle(1 - style) ? "   (F2: " + (style == 0 ? "ACTIVE" : "STANDARD") + ")" : ""),
				        20 * u, Theme.CardText, TextAnchor.MiddleLeft, true);
			}
			for (int d = 0; d < 4; d++) {
				Rect r = new Rect(rx, ry + d * (rh + 8 * u), rw, rh);
				ChartRow(r, s, style * 4 + d, u);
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
			Ui.Shadowed(new Rect(r.x + 16 * u, r.y, nameW * 0.62f, r.height), DiffName(slot), r.height * 0.34f, Theme.RowText, TextAnchor.MiddleLeft, true);
			if (!has) return;
			ModeSelect.Level(r.x + nameW - 6 * u, r.center.y, r.height * 0.6f, s.Info.Level(slot));
			ChartRecord cr = rec.Get(game, s, slot);
			float x = dark.x + 30 * u;
			Ui.Text(new Rect(x, r.y + r.height * 0.08f, 200 * u, r.height * 0.32f), "HIGH SCORE", r.height * 0.2f, Theme.PanelLabel, TextAnchor.MiddleLeft, true);
			DotFont.Draw(x, r.y + r.height * 0.64f, r.height * 0.36f, Ui.Grouped(cr != null ? cr.score : 0), Theme.RowText, DotFont.Style.Blocks, TextAnchor.MiddleLeft);
			float bw = Mathf.Min(150 * u, dark.width * 0.3f), rs = r.height - 16 * u;
			Rect rb = new Rect(r.xMax - rs - 10 * u, r.y + 8 * u, rs, rs);
			Ui.RankBadge(rb, cr != null ? Records.Rank(cr.score) : "", u);
			if (cr != null) Ui.ClearBadge(new Rect(rb.x - bw - 10 * u, r.center.y - 14 * u, bw, 28 * u), (Clear)cr.clear, u);
		}
	}
}
