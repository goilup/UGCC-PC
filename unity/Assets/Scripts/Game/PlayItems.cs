// PlayItems.cs -- the play items, as the games have them (docs/items.md; read
// from Wai Wai Party's code and both games' boot/item.dat):
//   * the arcade: one item a play, from its sixteen (the two EXP boosters,
//     which only change the arcade's currency, are left out);
//   * Wai Wai Party: one "slot" item (NONE, SAFE, EASY TARGET, SUPER SAFE,
//     ONE HAND, PERFECT PLAYER, BREAK, VISIBLE) and any of the free on / off
//     items (MIRROR, NO WAY, REVERSE, HIDDEN, SUDDEN, JUST, STEALTH), some of
//     which switch others off; MUSIC PLAYER and NO INFO are options there
//     (Options -> Gameplay here, for both games).
// The ids are boot/item.dat's (the core's Item / ItemToggles).  Chosen on
// SELECT MODE's ITEM tab; a play takes a snapshot of what they do (Mods).
using System;
using System.Collections.Generic;
using Ugcc.Core;

namespace Ugcc
{
	public static class PlayItems
	{
		public const int None = 0, Safe = 1, EasyTarget = 2, MusicPlayer = 3, Mirror = 4, NoWay = 5, Reverse = 6, Hidden = 7,
		                 Sudden = 8, Just = 9, Stealth = 10, SuperSafe = 11, Nothing = 12, Impossible = 13, GcBooster = 14,
		                 MaxBooster = 15, Alone = 16, OneHand = 17, PerfectPlayer = 18, NoInfo = 19, Break = 20, Visible = 21, Count = 22;

		static readonly string[] Names = {
			"NONE", "SAFE", "EASY TARGET", "MUSIC PLAYER", "MIRROR", "NO WAY", "REVERSE", "HIDDEN", "SUDDEN", "JUST", "STEALTH",
			"SUPER SAFE", "NOTHING", "IMPOSSIBLE", "GC BOOSTER", "MAX BOOSTER", "ALONE", "ONE HAND", "PERFECT PLAYER", "NO INFO",
			"BREAK", "VISIBLE"
		};

		/// <summary>boot/item.dat's names: the icons' file names (2d_boost/item(_small)/&lt;key&gt;).</summary>
		public static readonly string[] Keys = {
			"none", "safe", "easytarget", "musicplayer", "mirror", "noway", "reverse", "hidden", "sudden", "just", "stealth",
			"supersafe", "nothing", "impossible", "expbooster", "maxbooster", "alone", "onehand", "perfectplayer", "noinfo",
			"break", "visible"
		};

		// UGCC's own lines, for a game whose boot/item.dat has none (GameText reads the game's first)
		static readonly string[] Notes = {
			"Play without an item.",
			"Up to 10 MISSes count as GOODs instead.",
			"Turns tricky notes into HITs, HOLDs and CRITICALs.",
			"The song plays in full, however you play.",
			"Flips the screen left to right.",
			"Hides the rail.",
			"Turns the screen upside down.",
			"Notes disappear just before they reach you.",
			"Notes show up at the last moment.",
			"Anything less than a GREAT is a MISS.",
			"Every note is invisible.",
			"Up to 20 MISSes count as GOODs instead.",
			"No rail, no notes.",
			"No notes, and anything less than a GREAT is a MISS.",
			"Arcade only.", "Arcade only.", "Multiplayer only.",
			"Every note can be played with one hand.",
			"The song plays in full, ad-libs and all, however you play.",
			"Hides the score, the gauge and the judgements.",
			"The song ends after 10 MISSes.",
			"Shows where the ad-libs are."
		};

		static readonly int[] ArcadeItems = { None, Safe, EasyTarget, MusicPlayer, Mirror, NoWay, Reverse, Hidden, Sudden, Just, Stealth, SuperSafe, Nothing, Impossible };
		// the later arcade versions' (GC4MAX's boot/item.dat adds ONE HAND, PERFECT PLAYER, NO INFO, BREAK and VISIBLE)
		static readonly int[] ArcadeItemsLater = { None, Safe, EasyTarget, MusicPlayer, Mirror, NoWay, Reverse, Hidden, Sudden, Just, Stealth, SuperSafe, Nothing, Impossible,
		                                           OneHand, PerfectPlayer, NoInfo, Break, Visible };
		static readonly int[] WwpSlots = { None, Safe, EasyTarget, SuperSafe, OneHand, PerfectPlayer, Break, Visible };
		static readonly int[] WwpToggles = { Mirror, NoWay, Reverse, Hidden, Sudden, Just, Stealth };
		static readonly int[] NoIds = new int[0];

		public static string Name(int id) { return id >= 0 && id < Count ? Names[id] : "?"; }
		public static string Note(int id) { return id >= 0 && id < Count ? Notes[id] : ""; }

		/// <summary>The game's own line for an item (boot/item.dat), else UGCC's.</summary>
		public static string Note(Game g, int id) { return GameText.Item(g, id) ?? Note(id); }

		static bool Wwp(Game g) { return g != null && g.Info.Kind == GameKind.WaiWaiParty; }

		/// <summary>The one-a-play items of this game, in its order (NONE first): Wai Wai Party's slot items; the arcade's,
		/// with the later versions' when its boot/item.dat has them (VISIBLE among them); with no game data, all of UGCC's.</summary>
		public static int[] Slots(Game g) { return Wwp(g) ? WwpSlots : g == null || !g.HasData || GameText.Item(g, Visible) != null ? ArcadeItemsLater : ArcadeItems; }
		/// <summary>This game's free on / off items (none in the arcade).</summary>
		public static int[] Toggles(Game g) { return Wwp(g) ? WwpToggles : NoIds; }

		/// <summary>The toggles switched off when `id` is switched on (Wai Wai Party's .rodata 0x508220).</summary>
		public static int[] Excludes(int id)
		{
			switch (id) {
			case Mirror: return new[] { Reverse };
			case Reverse: return new[] { Mirror };
			case NoWay: return new[] { Nothing };
			case Nothing: return new[] { NoWay };
			case Hidden: return new[] { Sudden, Stealth };
			case Sudden: return new[] { Hidden, Stealth };
			case Stealth: return new[] { Hidden, Sudden };
			default: return NoIds;
			}
		}

		/// <summary>The slot item in force for this game (NONE when the saved one is not one of its).</summary>
		public static int Slot(Game g, Settings st) { return Array.IndexOf(Slots(g), st.item) >= 0 ? st.item : None; }

		/// <summary>The on / off items in force for this game, a bit per id.</summary>
		public static int ToggleMask(Game g, Settings st)
		{
			int m = 0;
			foreach (int id in Toggles(g)) m |= 1 << id;
			return st.itemToggles & m;
		}

		public static bool IsOn(Game g, Settings st, int id) { return Slot(g, st) == id || (ToggleMask(g, st) & (1 << id)) != 0; }

		/// <summary>Switch a toggle, switching off the ones it excludes.</summary>
		public static void Toggle(Settings st, int id)
		{
			if ((st.itemToggles & (1 << id)) != 0) { st.itemToggles &= ~(1 << id); return; }
			st.itemToggles |= 1 << id;
			foreach (int x in Excludes(id)) st.itemToggles &= ~(1 << x);
		}

		/// <summary>The tab's label: the slot item, and how many toggles are on.</summary>
		public static string Label(Game g, Settings st)
		{
			int slot = Slot(g, st), n = 0;
			int m = ToggleMask(g, st);
			for (int i = 0; i < Count; i++) if ((m & (1 << i)) != 0) n++;
			return n == 0 ? Name(slot) : (slot == None ? "" : Name(slot) + " + ") + (n == 1 ? Name(FirstBit(m)) : n + " ON");
		}

		static int FirstBit(int m) { for (int i = 0; i < Count; i++) if ((m & (1 << i)) != 0) return i; return 0; }

		/// <summary>What the items do to one play (a snapshot as it starts).</summary>
		public struct Mods
		{
			public int Slot, Toggles;
			public bool Mirror, Reverse, Hidden, Sudden, HideAll, NoWay, Visible, NoInfo, AutoSe, AutoAdlibSe, Break;
			public bool Any { get { return Slot != None || Toggles != 0; } }
		}

		public static Mods For(Game g, Settings st)
		{
			Mods m = new Mods { Slot = Slot(g, st), Toggles = ToggleMask(g, st) };
			Func<int, bool> on = id => m.Slot == id || (m.Toggles & (1 << id)) != 0;
			m.Mirror = on(Mirror);
			m.Reverse = on(Reverse) && !m.Mirror;                  // (the game: mirror wins when both are set)
			m.Hidden = on(Hidden);
			m.Sudden = on(Sudden);
			m.HideAll = on(Stealth) || on(Nothing) || on(Impossible);
			m.NoWay = on(NoWay) || on(Nothing);
			m.Visible = on(Visible);
			m.NoInfo = on(NoInfo) || !st.showGameInfo;
			m.AutoAdlibSe = on(PerfectPlayer);
			m.AutoSe = on(MusicPlayer) || on(PerfectPlayer) || st.autoSongPlayback;
			m.Break = m.Slot == Break;
			return m;
		}
	}
}
