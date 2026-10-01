// ArcadeSets.cs -- the arcade's tap sound sets.  Each set is three sounds, as
// Wai Wai Party's first three of a set (ADLIB, RTAP, LTAP; wwp3ds audio.md
// 5.1, 8.1): the ad-lib's, the right side's and the left side's free tap (a
// press that hits no mark).  The marks themselves sound through the song's hit
// track (_SHOT.wav).  GC4MAX lists 25 sets in boot/se.dat ("Ver.3 Set", "Ver.2
// Set", "Latin Percussion" ...):
//   u16 count; count x { u32 id; str key, name, line1, line2; str adlib, rtap,
//                        ltap; u8; str desc_jp, desc_en }  (str = u8 length + UTF-8;
//                        line1 / line2: the name in two lines for the menu)
// sound/<name>.wav, volumes in sound/SEList.csv.  GC1EX has no list, only the
// first set's files (SE_ARRANGE, TAP_SE1, TAP_SE2).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Ugcc.Core;

namespace Ugcc
{
	public static class ArcadeSets
	{
		public sealed class Set
		{
			public string Key, Name, Adlib, RTap, LTap;       // Key: se0000 ... (its icon, 2d_boost/se/<key>)
		}

		static Game cachedFor;
		static List<Set> cached = new List<Set>();

		/// <summary>The game's sets (empty when it has none: Wai Wai Party, or no tap sounds on disk).</summary>
		public static List<Set> Of(Game g)
		{
			if (g == cachedFor) return cached;
			cachedFor = g;
			cached = new List<Set>();
			if (g == null || g.Info.Kind == GameKind.WaiWaiParty) return cached;
			string p = g.Find("boot/se.dat");
			if (!string.IsNullOrEmpty(p)) {
				try { cached = Parse(File.ReadAllBytes(p)); } catch (Exception e) { UnityEngine.Debug.LogWarning("se.dat: " + e.Message); cached = new List<Set>(); }
			}
			if (cached.Count == 0 && !string.IsNullOrEmpty(g.Find("sound/TAP_SE1.wav")))
				cached.Add(new Set { Name = "STANDARD", Adlib = "SE_ARRANGE", RTap = "TAP_SE1", LTap = "TAP_SE2" });
			return cached;
		}

		static List<Set> Parse(byte[] b)
		{
			List<Set> l = new List<Set>();
			int p = 0;
			Func<int> u8 = () => b[p++];
			Func<string> str = () => { int n = b[p++]; string v = Encoding.UTF8.GetString(b, p, n); p += n; return v; };
			int count = (b[0] << 8) | b[1];
			p = 2;
			for (int i = 0; i < count && p < b.Length; i++) {
				p += 4;                                    // id
				string key = str();                        // se0000 ...: its icon's name
				string name = str();
				str();                                     // the name in two lines
				str();
				Set s = new Set { Key = key, Name = name, Adlib = str(), RTap = str(), LTap = str() };
				u8();
				str();                                     // the descriptions
				str();
				l.Add(s);
			}
			return l;
		}
	}
}
