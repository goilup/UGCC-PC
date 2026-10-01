// GameText.cs -- the games' own English lines for SELECT MODE's choices, read
// from their data as it is (nothing copied out):
//   boot/item.dat  u16 count; count x { u32 id; str key, name; props (the
//                  arcade 1 byte; Wai Wai Party 2, its update 6: u8 A, B, u32
//                  price); str desc_jp, desc_en }
//                  ("Converts a MISS to a GOOD up to 10 times.")
//   boot/skin.dat  the effect skins (gamedir.c): desc_en "Change the effect to BASIC"
//   boot/se.dat    the arcade's tap sets (ArcadeSets.cs): "Change the sound effect to ..."
// (str = u8 length + UTF-8, big-endian numbers.)  A line the data lacks is null:
// the callers fall back to UGCC's own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Ugcc.Core;

namespace Ugcc
{
	public static class GameText
	{
		static Game cachedFor;
		static Dictionary<int, string> items = new Dictionary<int, string>(), skins = new Dictionary<int, string>();
		static List<string> sets = new List<string>();

		/// <summary>An item's line (boot/item.dat id), or null.</summary>
		public static string Item(Game g, int id) { Load(g); string s; return items.TryGetValue(id, out s) ? s : null; }

		/// <summary>An effect skin's line (boot/skin.dat id; 0 DEFAULT), or null.</summary>
		public static string FxSkin(Game g, int id) { Load(g); string s; return skins.TryGetValue(id, out s) ? s : null; }

		/// <summary>An arcade tap set's line (boot/se.dat order), or null.</summary>
		public static string SoundSet(Game g, int index) { Load(g); return index >= 0 && index < sets.Count ? sets[index] : null; }

		static void Load(Game g)
		{
			if (g == cachedFor) return;
			cachedFor = g;
			items = new Dictionary<int, string>();
			skins = new Dictionary<int, string>();
			sets = new List<string>();
			if (g == null) return;
			bool wwp = g.Info.Kind == GameKind.WaiWaiParty;
			// the record's properties: the arcade 1 byte, Wai Wai Party 2 (A, B), its update 6 (A, B, u32 price)
			Read(g, "boot/item.dat", b => { foreach (int props in wwp ? new[] { 6, 2, 1 } : new[] { 1, 2, 6 }) if (Items(b, props)) break; });
			Read(g, "boot/skin.dat", b => { if (!Skins(b, wwp)) Skins(b, !wwp); });
			if (!wwp) Read(g, "boot/se.dat", Sets);
		}

		static void Read(Game g, string rel, Action<byte[]> parse)
		{
			string p = g.Find(rel);
			if (string.IsNullOrEmpty(p)) return;
			try { parse(File.ReadAllBytes(p)); } catch (Exception e) { UnityEngine.Debug.LogWarning(rel + ": " + e.Message); }
		}

		sealed class Rd
		{
			readonly byte[] b;
			int p;
			public bool Bad;
			public Rd(byte[] bytes) { b = bytes; }
			public int U8() { if (p + 1 > b.Length) { Bad = true; return 0; } return b[p++]; }
			public int U16() { int v = (U8() << 8) | U8(); return v; }
			public long U32() { return ((long)U16() << 16) | (long)U16(); }
			public string Str()
			{
				int n = U8();
				if (Bad || p + n > b.Length) { Bad = true; return ""; }
				string s = Encoding.UTF8.GetString(b, p, n);
				p += n;
				return s;
			}
			public void Skip(int n) { p += n; if (p > b.Length) Bad = true; }
		}

		/// <summary>One line of the game's text: its line breaks as spaces.</summary>
		static string Clean(string s)
		{
			s = s.Replace("\r", "").Replace("\n", " ").Trim();
			while (s.Contains("  ")) s = s.Replace("  ", " ");
			return s;
		}

		static bool Items(byte[] b, int props)
		{
			Rd r = new Rd(b);
			int count = r.U16();
			Dictionary<int, string> got = new Dictionary<int, string>();
			for (int i = 0; i < count && !r.Bad; i++) {
				int id = (int)r.U32();
				r.Str(); r.Str();
				r.Skip(props);
				r.Str();
				string en = r.Str();
				if (r.Bad) break;
				got[id] = Clean(en);
			}
			if (r.Bad || got.Count != count) return false;
			items = got;
			return true;
		}

		static bool Skins(byte[] b, bool wwp)
		{
			Rd r = new Rd(b);
			int count = r.U16();
			Dictionary<int, string> got = new Dictionary<int, string>();
			for (int i = 0; i < count && !r.Bad; i++) {
				int id = (int)r.U32();
				r.Str(); r.Str();
				if (wwp) r.Str();
				r.Str();
				r.Skip(wwp ? 3 : 1);
				r.Str();
				string en = r.Str();
				if (r.Bad) break;
				got[id] = Clean(en);
			}
			if (r.Bad || got.Count != count) return false;
			skins = got;
			return true;
		}

		static void Sets(byte[] b)
		{
			Rd r = new Rd(b);
			int count = r.U16();
			List<string> got = new List<string>();
			for (int i = 0; i < count && !r.Bad; i++) {
				r.U32();
				for (int k = 0; k < 7; k++) r.Str();           // key, name, the two lines, the three sounds
				r.Skip(1);
				r.Str();
				string en = r.Str();
				if (r.Bad) break;
				got.Add(Clean(en));
			}
			if (!r.Bad && got.Count == count) sets = got;
		}
	}
}
