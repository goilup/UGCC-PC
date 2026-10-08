// UgccCore.cs -- the C# side of core/include/ugcc_core.h (P/Invoke).
//
// Kept to C# 5 syntax on purpose: tools/bindings_test compiles this same file
// with the .NET Framework compiler and runs it against the real DLL, so the
// struct layouts are checked outside Unity too. Every struct is blittable and
// its size is checked against the core's own sizeof at start-up (Check()).
using System;
using System.Runtime.InteropServices;

namespace Ugcc.Core
{
	[StructLayout(LayoutKind.Sequential)]
	public struct ChartInfo
	{
		public int NoteCount, DualCount, RailCount, BpmCount;
		public int LastNoteMs, RailEndMs, EndMs;
		public int SrcVersion, MaxChainRef, CamKeyCount;
		public float CamDistScale;
		// char[32], as ints so nothing forces 8-byte alignment (the C struct has none)
		public int Stem0, Stem1, Stem2, Stem3, Stem4, Stem5, Stem6, Stem7;

		public string Stem
		{
			get
			{
				int[] w = { Stem0, Stem1, Stem2, Stem3, Stem4, Stem5, Stem6, Stem7 };
				byte[] b = new byte[32];
				for (int i = 0; i < 8; i++) Buffer.BlockCopy(BitConverter.GetBytes(w[i]), 0, b, i * 4, 4);
				int n = Array.IndexOf(b, (byte)0);
				return System.Text.Encoding.ASCII.GetString(b, 0, n < 0 ? 32 : n);
			}
		}
	}

	public static class NoteType
	{
		public const int Hit = 1, Slide = 2, Hold = 3, Scratch = 4, Beat = 5, Multi = 6,
			Critical = 9, SlideHold = 10, DualHold = 15;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Note
	{
		public int TimeMs, EndMs, Type, Flags, Dual;
		public float DirDeg, ThetaDeg;
		public float X, Y, Z;
		public int AppearMs, VanishMs;   // the mark's time on screen (its approach length in beats; its window + 4 beats)
		// the hit effect the chart asks for (docs/hit-effects.md): a GOOD / COOL / GREAT plays clip FxClip
		// over sprite list FxList, tinted FxRgba; a held mark throws SparkClip / SparkList sparks
		public short FxList, FxClip, FxDir, SparkList, SparkClip;
		public short Guide;              // 1: the guide line shows while the mark waits (flag_26; not a SLIDE HOLD's or an AD-LIB's)
		public uint Rgba, FxRgba;        // 0xRRGGBBAA
		// the fly-in (flag_25): the head is drawn at (X, Y, Z) + Fly x (1 - p), p going 0 -> 1 from FlyFromMs to FlyToMs
		public float FlyX, FlyY, FlyZ;
		public int FlyFromMs, FlyToMs;
		// the bounce (GC4MAX's BOUND notes): the head bounces along Fly, at (X, Y, Z) + Fly x (BounceA - |sin(BouncePh x p)|)
		// -- waiting BounceA of the way out, hopping, landing on the rail at p = 1; BouncePh 0: no bounce
		public float BounceA, BouncePh;
		// the guide line: from (X, Y, Z) + Arrow x GuideReach to the rail point, or to the head of a bouncing mark (Arrow:
		// the arrow vector, which is Fly on a mark that flies in, and there on every mark)
		public float ArrowX, ArrowY, ArrowZ;
		public float GuideReach;
		public bool IsAdlib { get { return Flags != 0; } }      // any flag: an AD-LIB (the games: flags != 0; bit 1 on most, bit 0 on a few)
		public bool FliesIn { get { return FlyX != 0f || FlyY != 0f || FlyZ != 0f; } }
		public bool Bounces { get { return FliesIn && BouncePh != 0f; } }

		/// <summary>How far off the rail the head still is at nowMs, as a part of Fly: 1 - p of the fly-in, or the bounce's
		/// BounceA - |sin(BouncePh x p)| (game.decrypted.exe 0x5e8f40); 0 on the rail.</summary>
		public float FlyLeft(int nowMs)
		{
			if (!FliesIn) return 0f;
			float p = FlyToMs <= FlyFromMs || nowMs >= FlyToMs ? 1f : nowMs <= FlyFromMs ? 0f : (nowMs - FlyFromMs) / (float)(FlyToMs - FlyFromMs);
			if (BouncePh != 0f) return BounceA - (float)System.Math.Abs(System.Math.Sin(BouncePh * p));
			return 1f - p;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct RailPoint
	{
		public int TimeMs;
		public float X, Y, Z, CumLen;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Camera
	{
		public float EyeX, EyeY, EyeZ;
		public float TargetX, TargetY, TargetZ;
		public float UpX, UpY, UpZ;
		public float Persp, FovyDeg, NearZ, FarZ, FrameAspect;
	}

	/// <summary>A camera key as the charts store it (60 bytes): Place 0 follow, 1 fixed, 2 hold, 3 tripod, 4 free,
	/// 5 free_eye, 6 free_target; Blend into the next key 0 cut, 1 poses, 2 params; E0..E2 the free target, E3..E5
	/// the free eye, E6 the roll.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct CameraKey
	{
		public int TimeMs;
		public byte Place, Blend, Persp, Pad;
		public float Dist, YawDeg, ElevDeg;
		public float Off0, Off1, Off2;
		public float E0, E1, E2, E3, E4, E5, E6;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Input
	{
		public byte Held0, Held1, DirValid0, DirValid1;
		public float DirDeg0, DirDeg1;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct ReplayRecord
	{
		public int JudgeTimeMs;
		public uint HeldMask;
		public sbyte Lx, Ly, Rx, Ry;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Event
	{
		public int Note, Result, Kind, DeltaMs, Side, Adlib;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct MarkState
	{
		public byte Result, Kind;
		public short DeltaMs;
		public int TimeMs;
		public byte TicksDone, TicksTotal, Open, Held;
		public bool Judged { get { return Result != 255; } }
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct PlayState
	{
		public int JudgeMs;
		public float Score;
		public int Chain, MaxChain;
		public float Gauge;
		public int Miss, Good, Cool, Great;
		public int NextUnjudged, Open, SustainActive, SustainType, ItemLeft, EventsDropped;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Result
	{
		public float Total, Base, ChainScore, ClearBonus, Gauge;
		public int Cleared, NoMiss, FullChain, Perfect;
		public int Miss, Good, Cool, Great;
		public int MaxChain, MaxChainPct, TheoMaxChain;
		public int AdlibHit, AdlibTotal, AdlibPct;
		public int RankIdx, RankSS, Medal, ScoreSaved;
	}

	public static class GameKind
	{
		public const int None = 0, Arcade = 1, WaiWaiParty = 2, Ugcc = 3;    // Ugcc: no game's data, UGCC's own songs only (Game.OpenNone)
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct GameInfo
	{
		public int Kind, SongCount, Skipped, Layers;
		public int FxSkinCount;    // the effect skins of boot/skin.dat (ids 0 .. count-1)
		// the game's own timing (its system.cfg): judge = game time + JudgTimeOffsetMs (the arcade -32: the
		// picture 32 ms ahead of the judge; Wai Wai Party 0), game time = the sound + GameTimeOffsetMs; the
		// stick's chatter guard (LeverChatteringTime)
		public int JudgTimeOffsetMs, GameTimeOffsetMs, LeverChatteringMs;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct SongInfo
	{
		public int Id, Genre;
		// chart slots: style * 4 + difficulty (style 0 Standard, 1 Active -- Wai Wai Party's second set)
		public int Level0, Level1, Level2, Level3, Level4, Level5, Level6, Level7;
		public int HasChart0, HasChart1, HasChart2, HasChart3, HasChart4, HasChart5, HasChart6, HasChart7;
		public int PreviewStartMs, PreviewEndMs, HasJacket;
		public float CamDistScale;
		public int SeSet;          // Wai Wai Party's judgement sound set 1..8, 0 in the arcade
		public int FxSkin;         // the song's effect skin (boot/skin.dat id: 1 BASIC ...; 0 none)

		public const int Slots = 8;

		public int Level(int slot)
		{
			switch (slot) {
			case 0: return Level0; case 1: return Level1; case 2: return Level2; case 3: return Level3;
			case 4: return Level4; case 5: return Level5; case 6: return Level6; case 7: return Level7;
			default: return 0;
			}
		}

		public bool HasChart(int slot)
		{
			switch (slot) {
			case 0: return HasChart0 != 0; case 1: return HasChart1 != 0; case 2: return HasChart2 != 0; case 3: return HasChart3 != 0;
			case 4: return HasChart4 != 0; case 5: return HasChart5 != 0; case 6: return HasChart6 != 0; case 7: return HasChart7 != 0;
			default: return false;
			}
		}

		/// <summary>True if any chart of `style` (0 Standard, 1 Active) is there.</summary>
		public bool HasStyle(int style) { for (int d = 0; d < 4; d++) if (HasChart(style * 4 + d)) return true; return false; }

		/// <summary>(A song made here, not read from a game) a Standard chart's level and presence.</summary>
		public void SetChart(int slot, int level, bool has)
		{
			int h = has ? 1 : 0;
			switch (slot) {
			case 0: Level0 = level; HasChart0 = h; break;
			case 1: Level1 = level; HasChart1 = h; break;
			case 2: Level2 = level; HasChart2 = h; break;
			case 3: Level3 = level; HasChart3 = h; break;
			}
		}
	}

	public static class SongText
	{
		public const int Title = 0, Artist = 1, Sort = 2, Short = 3, Bpm = 4, Duration = 5, MusicPath = 6,
			JacketPath = 7, ChartPath = 8, ChartStem = 16, HitTrack = 24,   // + slot
			StartPath = 32, CustomDir = 33;
		/// <summary>A custom song's genre (unless its song.ini names one).</summary>
		public const int GenreCustom = 99;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct AudioInfo
	{
		public int Rate, Channels, Frames;
	}

	/// <summary>The stage build's options (ugcc_project_build).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct BuildOptions
	{
		public int CheckOnly;          // build and check, write nothing
		public int LinkMedia;          // song.ini names the project's music and jacket where they are (no copies)
		public int OnlyDiff;           // -1 every chart, else 0..3
		public int GameModels;         // 1: the game's models the stage uses are copied into the song (the author accepted)
		public double FromBeat;        // a playtest from this beat (NaN: every note)
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct BuildResult
	{
		public int Ok, Errors, Warnings, Issues;
		public int GameLimits;         // the real games' limits the project breaks (0: they would take it)
		public int Reserved;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 1024)] public byte[] Folder;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct Issue
	{
		public int Severity;           // 0 note, 1 warning, 2 error
		public int HasBeat;
		public double Beat;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)] public byte[] File;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 240)] public byte[] Text;
	}

	/// <summary>An export to a real game (ugcc_project_export).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct ExportResult
	{
		public int Ok, Errors, Warnings, Issues, Files, Reserved;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 1100)] public byte[] Root;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct ExportFile
	{
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 400)] public byte[] Rel;
		public int Kind, Diff, Slot, Written;
	}

	/// <summary>A model file made into the games' .tumo (ugcc_model_convert).</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct ModelReport
	{
		public int Ok, Vertices, Triangles, Segments, Edges, Bytes;
		public int GameLimits;         // the real games' limits it breaks (0: they would take it)
		public int Issues;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public float[] BboxMin;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public float[] BboxMax;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 200)] public byte[] Error;
	}

	/// <summary>A picture made into flat colour models (ugcc_picture_convert): a model and an object per colour.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct PictureReport
	{
		public int Ok, Width, Height;   // the pixels it is made of (cropped to its opaque part, scaled down to fit)
		public int Colors, Triangles, MaxVertices, Bytes;
		public int Fits;                // within its triangles (else the smallest it could be made)
		public int GameLimits, Issues;
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 200)] public byte[] Error;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct ImageInfo
	{
		public int Width, Height;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct StageInfo
	{
		public int ObjectCount, ModelCount, ModelsLoaded;
		public float EndS;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct ModelInfo
	{
		public int Ok, VertexCount, TriIndexCount, LineIndexCount, EdgeIndexCount;
		public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct StageItem
	{
		public int Model, Wire;
		public float M00, M01, M02, M03, M10, M11, M12, M13, M20, M21, M22, M23, M30, M31, M32, M33;   // row-major: world = M . v
		public float R, G, B, A;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct StageEnv
	{
		public int HasBg;
		public float Bg00, Bg01, Bg02, Bg03, Bg10, Bg11, Bg12, Bg13, Bg20, Bg21, Bg22, Bg23, Bg30, Bg31, Bg32, Bg33;   // TL TR BL BR
		public int BgGrid;                                   // 1: the 3 x 3 grid, with the middles below
		public float BgC0, BgC1, BgC2, BgC3, BgT0, BgT1, BgT2, BgT3, BgB0, BgB1, BgB2, BgB3, BgL0, BgL1, BgL2, BgL3, BgR0, BgR1, BgR2, BgR3;   // centre, top, bottom, left, right
		public int FogOn;
		public float FogDensity, FogR, FogG, FogB, FogA;
		public float Pulse;
		public int WayBehindFrom, WayBehindTo, WayAheadFrom, WayAheadTo;
		public float AheadR, AheadG, AheadB, AheadA, BehindR, BehindG, BehindB, BehindA;
		public float AlphaNow, AlphaAheadFar, AlphaBehindFar;
		public int FxKind;                                   // the screen effect now (section 6): 0 none, 1..7
		public float FxR, FxG, FxB, FxA;                     // its colour, the alpha with its one-beat fades
		public float BeatMs, BeatPhase;                      // a beat's length at t; where t is in its beat, 0..1
		public int FxRailFromMs, FxRailToMs;                 // kind 3's direction: the rail from .. to
	}

	/// <summary>A spawner record (section 5): from TimeMs on, every EveryBeats spawn effect Res in
	/// Mode (0 none, 1 scattered, 2, 3 a ring over Arc degrees), colour, drifting per beat, living LifeBeats.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct Spawner
	{
		public int TimeMs, A, Mode, Res;
		public float R, G, B, Alpha;
		public float DriftX, DriftY, DriftZ;
		public float EveryBeats, LifeBeats;
		public int Arc;
	}

	public static class Judgement
	{
		public const int Miss = 0, Good = 1, Cool = 2, Great = 3, None = 255;
	}

	public static class Native
	{
		const string Dll = "ugcc_core";
		const CallingConvention CC = CallingConvention.Cdecl;

		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_api_version();
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_last_error();
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_struct_size(int which);

		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_config_reset();
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_config_line(byte[] utf8Line);

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_chart_load(byte[] utf8Path);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_chart_free(IntPtr c);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_chart_info(IntPtr c, out ChartInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_image(IntPtr c, byte[] outBytes, int cap);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_camera_image(IntPtr c, byte[] outBytes, int cap);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_notes(IntPtr c, int first, int count, [Out] Note[] outNotes);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_duals(IntPtr c, int first, int count, [Out] Note[] outNotes);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_rail(IntPtr c, int first, int count, [Out] RailPoint[] outRail);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_chart_rail_at(IntPtr c, int tMs, [Out] float[] xyz);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_bpm_at(IntPtr c, int tMs);
		[DllImport(Dll, CallingConvention = CC)] public static extern float ugcc_chart_beat_at(IntPtr c, int tMs);

		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_camera_at(IntPtr c, int tMs, out Camera cam);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_camera_eval([In] CameraKey[] keys, int keyCount, [In] RailPoint[] rail, int railCount,
		                                                                       float distScale, [In] int[] times, int count, [Out] Camera[] cams);

		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_play_begin(IntPtr c, int difficulty, int autoplay);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_update(int judgeMs, ref Input input);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_update(int judgeMs, IntPtr nothingHeld);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_update_replay(ref ReplayRecord rec);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_play_events([Out] Event[] outEvents, int max);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_state(out PlayState state);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_play_marks(int first, int count, [Out] MarkState[] outMarks);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_finish(int judgeMs, out Result result);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_end();

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_open(byte[] utf8Folder);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_open_none();
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_game_close(IntPtr g);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_game_info(IntPtr g, out GameInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_game_add_songs(IntPtr g, byte[] utf8Folder);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_root(IntPtr g);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_layer(IntPtr g, int index);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_game_note_count(IntPtr g);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_note(IntPtr g, int index);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_game_song(IntPtr g, int index, out SongInfo song);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_song_text(IntPtr g, int index, int which);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_chart_load(IntPtr g, int index, int slot);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_find(IntPtr g, byte[] utf8Rel);
		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_fx_skin(IntPtr g, int id, int which);

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_audio_open(byte[] utf8Path);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_audio_info(IntPtr a, out AudioInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_audio_read(IntPtr a, [Out] float[] outFrames, int frames);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_audio_seek(IntPtr a, int frame);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_audio_close(IntPtr a);

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_stage_load(IntPtr game, IntPtr chart);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_stage_free(IntPtr s);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_stage_info(IntPtr s, out StageInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_stage_model_info(IntPtr s, int model, out ModelInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_stage_model_data(IntPtr s, int model, [Out] float[] verts, [Out] int[] tris, [Out] int[] lines, [Out] int[] edges);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_stage_eval(IntPtr s, int tMs, [Out] StageItem[] items, int max);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_stage_env(IntPtr s, int tMs, out StageEnv env);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_stage_spawners(IntPtr s, [Out] Spawner[] outList, int max);

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_image_load(byte[] utf8Path);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_image_info(IntPtr im, out ImageInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_image_pixels(IntPtr im, byte[] outRgba, int cap, int bottomUp);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_image_free(IntPtr im);

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_game_chart_load_path(IntPtr g, byte[] utf8Path, float camDistScale);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_project_build(byte[] utf8Project, byte[] utf8SongsDir, ref BuildOptions opt, IntPtr modelsFrom, out BuildResult result);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_project_issue(int index, out Issue issue);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_project_import(IntPtr game, int index, int style, byte[] utf8ProjectsDir, byte[] utf8Name, int replace, out BuildResult result);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_project_export(byte[] utf8Project, IntPtr g, int songId, byte[] utf8OutDir, int checkOnly, byte[] jacketRgba, int jacketW, int jacketH, IntPtr modelsFrom, out ExportResult result);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_project_export_file(int index, out ExportFile file);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_game_song_replaceable(IntPtr g, int index, [Out] byte[] why, int whyN);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_wav_write(byte[] utf8Path, float[] pcm, int frames, int channels, int rate);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_rate(byte[] utf8Path, int diff, [Out] float[] result);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_model_convert(byte[] utf8Src, float scale, int zUp, int mirror, byte[] utf8Dst, out ModelReport report);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_picture_convert(byte[] utf8Src, int colors, int triangles, int pixels, int oneSide, float scale, byte[] rgba, int rgbaCap, out PictureReport report);

		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_game_model_info(IntPtr g, byte[] utf8Name, out ModelInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_game_model_data(IntPtr g, byte[] utf8Name, [Out] float[] verts, [Out] int[] tris, [Out] int[] lines, [Out] int[] edges);

		public const int ApiVersion = 20;

		public static string LastError { get { return Utf8(ugcc_last_error()); } }

		/// <summary>A NUL-terminated UTF-8 copy of s (the core takes UTF-8 paths on every platform).</summary>
		public static byte[] Utf8Z(string s)
		{
			byte[] b = System.Text.Encoding.UTF8.GetBytes(s ?? "");
			byte[] z = new byte[b.Length + 1];
			Buffer.BlockCopy(b, 0, z, 0, b.Length);
			return z;
		}

		/// <summary>A NUL-terminated UTF-8 buffer of a struct as text.</summary>
		public static string Utf8(byte[] b)
		{
			if (b == null) return "";
			int n = 0;
			while (n < b.Length && b[n] != 0) n++;
			return System.Text.Encoding.UTF8.GetString(b, 0, n);
		}

		/// <summary>The core's UTF-8 text at p ("" for NULL).</summary>
		public static string Utf8(IntPtr p)
		{
			if (p == IntPtr.Zero) return "";
			int n = 0;
			while (Marshal.ReadByte(p, n) != 0) n++;
			byte[] b = new byte[n];
			Marshal.Copy(p, b, 0, n);
			return System.Text.Encoding.UTF8.GetString(b);
		}

		/// <summary>Null if the DLL is the one these bindings describe, else what differs.</summary>
		public static string Check()
		{
			int v = ugcc_api_version();
			if (v != ApiVersion) return "ugcc_core API " + v + ", the bindings are for " + ApiVersion;
			Type[] types = { typeof(ChartInfo), typeof(Note), typeof(RailPoint), typeof(Camera), typeof(Input),
			                 typeof(ReplayRecord), typeof(Event), typeof(MarkState), typeof(PlayState), typeof(Result),
			                 typeof(GameInfo), typeof(SongInfo), typeof(AudioInfo), typeof(ImageInfo), typeof(StageInfo), typeof(ModelInfo),
			                 typeof(StageItem), typeof(StageEnv), typeof(Spawner), typeof(BuildOptions), typeof(BuildResult), typeof(Issue),
			                 typeof(ExportResult), typeof(ExportFile), typeof(ModelReport), typeof(CameraKey), typeof(PictureReport) };
			for (int i = 0; i < types.Length; i++) {
				int native = ugcc_struct_size(i), managed = Marshal.SizeOf(types[i]);
				if (native != managed) return types[i].Name + ": " + managed + " bytes here, " + native + " in the core";
			}
			return null;
		}
	}

	/// <summary>A loaded chart (+ its camera track). Dispose it.</summary>
	public sealed class Chart : IDisposable
	{
		IntPtr h;
		public ChartInfo Info;

		internal Chart(IntPtr handle) { h = handle; Native.ugcc_chart_info(h, out Info); }

		/// <summary>How hard the chart file at path plays as a chart of slot diff: the level Wai Wai Party, GC1EX
		/// and GC4MAX would list ([0..2]), its notes a second ([3]) and over its densest 5 s ([4]); null if it does not read.</summary>
		public static float[] Rate(string path, int diff)
		{
			float[] r = new float[5];
			return Native.ugcc_chart_rate(Native.Utf8Z(path), diff, r) != 0 ? r : null;
		}

		public static Chart Load(string wchPath)
		{
			IntPtr p = Native.ugcc_chart_load(Native.Utf8Z(wchPath));
			if (p == IntPtr.Zero) throw new InvalidOperationException("chart: " + Native.LastError);
			return new Chart(p);
		}

		public IntPtr Handle { get { return h; } }

		public Note[] Notes()
		{
			Note[] a = new Note[Info.NoteCount];
			Native.ugcc_chart_notes(h, 0, a.Length, a);
			return a;
		}

		public Note[] Duals()
		{
			Note[] a = new Note[Info.DualCount];
			if (a.Length > 0) Native.ugcc_chart_duals(h, 0, a.Length, a);
			return a;
		}

		public RailPoint[] Rail()
		{
			RailPoint[] a = new RailPoint[Info.RailCount];
			Native.ugcc_chart_rail(h, 0, a.Length, a);
			return a;
		}

		/// <summary>The BPM in force at tMs.</summary>
		public int BpmAt(int tMs) { return Native.ugcc_chart_bpm_at(h, tMs); }
		/// <summary>Beats since the chart's start at t (fractional).</summary>
		public float BeatAt(int tMs) { return Native.ugcc_chart_beat_at(h, tMs); }

		public Camera CameraAt(int judgeMs)
		{
			Camera c;
			Native.ugcc_camera_at(h, judgeMs, out c);
			return c;
		}

		/// <summary>The chart's camera keys (its .wcam track) and the song's distance multiplier on them.</summary>
		public CameraKey[] CameraKeys(out float distScale)
		{
			byte[] b = new byte[Native.ugcc_chart_camera_image(h, null, 0)];
			Native.ugcc_chart_camera_image(h, b, b.Length);
			distScale = b.Length >= 16 ? BitConverter.ToSingle(b, 12) : 1f;
			int size = Marshal.SizeOf(typeof(CameraKey)), n = Math.Max(0, (b.Length - 16) / size);
			CameraKey[] k = new CameraKey[n];
			GCHandle pin = GCHandle.Alloc(b, GCHandleType.Pinned);
			try {
				IntPtr at = pin.AddrOfPinnedObject();
				for (int i = 0; i < n; i++) k[i] = (CameraKey)Marshal.PtrToStructure(new IntPtr(at.ToInt64() + 16 + (long)i * size), typeof(CameraKey));
			} finally { pin.Free(); }
			return k;
		}

		/// <summary>The camera of `keys` over the course `rail` at each of `times`, with the song's distance multiplier
		/// (what CameraAt gives for a chart built from them).</summary>
		public static Camera[] Eval(CameraKey[] keys, RailPoint[] rail, float distScale, int[] times)
		{
			Camera[] c = new Camera[times.Length];
			if (rail == null || rail.Length == 0 || times.Length == 0) return c;
			Native.ugcc_camera_eval(keys, keys != null ? keys.Length : 0, rail, rail.Length, distScale, times, times.Length, c);
			return c;
		}

		/// <summary>The chart as a .wch file (what the 3DS port loads).</summary>
		public byte[] WchImage()
		{
			byte[] b = new byte[Native.ugcc_chart_image(h, null, 0)];
			Native.ugcc_chart_image(h, b, b.Length);
			return b;
		}

		public void Dispose()
		{
			if (h != IntPtr.Zero) { Native.ugcc_chart_free(h); h = IntPtr.Zero; }
		}
	}
}

namespace Ugcc.Core
{
	/// <summary>A song of a game folder: its list entry and its files.</summary>
	public sealed class Song
	{
		public int Index;
		public SongInfo Info;
		public string Title, Artist, Sort, Short, Bpm, Duration, MusicPath, JacketPath;
		public string StartPath;                                   // the title card shown as a play starts, "" when none
		public string CustomDir;                                   // a custom song's folder (the stage editor's), "" for the game's own
		public bool IsCustom { get { return !string.IsNullOrEmpty(CustomDir); } }
		public string[] ChartStem = new string[SongInfo.Slots];
		public string[] ChartPath = new string[SongInfo.Slots];   // the chart files (a song not in the list, Index -1, is loaded from these)
		public string[] HitTrack = new string[SongInfo.Slots];   // the arcade's _SHOT.wav per chart, "" when none
	}

	/// <summary>A game's own data folder, read as it ships (arcade / Wai Wai Party). Dispose it.</summary>
	public sealed class Game : IDisposable
	{
		IntPtr h;
		public GameInfo Info;
		public string Root;
		public string[] Layers;         // the data roots read (romfs: update, DLC packs, base ...)
		public string[] Notes;          // what reading left out or found odd, a line each (for the log: why a song is not listed)
		public Song[] Songs;

		Game(IntPtr handle)
		{
			h = handle;
			Native.ugcc_game_info(h, out Info);
			Root = Native.Utf8(Native.ugcc_game_root(h));
			Layers = new string[Info.Layers];
			for (int i = 0; i < Layers.Length; i++) Layers[i] = Native.Utf8(Native.ugcc_game_layer(h, i));
			Notes = new string[Native.ugcc_game_note_count(h)];
			for (int i = 0; i < Notes.Length; i++) Notes[i] = Native.Utf8(Native.ugcc_game_note(h, i));
			Songs = new Song[Info.SongCount];
			for (int i = 0; i < Songs.Length; i++) {
				Song s = new Song();
				s.Index = i;
				Native.ugcc_game_song(h, i, out s.Info);
				s.Title = Text(i, SongText.Title);
				s.Artist = Text(i, SongText.Artist);
				s.Sort = Text(i, SongText.Sort);
				s.Short = Text(i, SongText.Short);
				s.Bpm = Text(i, SongText.Bpm);
				s.Duration = Text(i, SongText.Duration);
				s.MusicPath = Text(i, SongText.MusicPath);
				s.JacketPath = Text(i, SongText.JacketPath);
				s.StartPath = Text(i, SongText.StartPath);
				s.CustomDir = Text(i, SongText.CustomDir);
				for (int k = 0; k < SongInfo.Slots; k++) {
					s.ChartStem[k] = Text(i, SongText.ChartStem + k);
					s.ChartPath[k] = Text(i, SongText.ChartPath + k);
					s.HitTrack[k] = Text(i, SongText.HitTrack + k);
				}
				Songs[i] = s;
			}
		}

		string Text(int i, int which) { return Native.Utf8(Native.ugcc_game_song_text(h, i, which)); }

		public IntPtr Handle { get { return h; } }

		/// <summary>The game in `folder`, with the custom songs of each of `songFolders` (folders of
		/// song folders, the stage editor's output) after its own.</summary>
		public static Game Open(string folder, params string[] songFolders)
		{
			IntPtr p = Native.ugcc_game_open(Native.Utf8Z(folder));
			if (p == IntPtr.Zero) throw new InvalidOperationException(Native.LastError);
			return WithSongs(p, songFolders);
		}

		/// <summary>No game's data: only the custom songs of `songFolders` (UGCC's own and the player's),
		/// under UGCC's default rules.</summary>
		public static Game OpenNone(params string[] songFolders)
		{
			IntPtr p = Native.ugcc_game_open_none();
			if (p == IntPtr.Zero) throw new InvalidOperationException(Native.LastError);
			return WithSongs(p, songFolders);
		}

		static Game WithSongs(IntPtr p, string[] songFolders)
		{
			if (songFolders != null)
				foreach (string f in songFolders)
					if (!string.IsNullOrEmpty(f)) Native.ugcc_game_add_songs(p, Native.Utf8Z(f));
			return new Game(p);
		}

		/// <summary>A real game's data is open (false: UGCC's own songs only, Game.OpenNone).</summary>
		public bool HasData { get { return Info.Kind != GameKind.Ugcc; } }

		public string KindName
		{
			get {
				return Info.Kind == GameKind.Arcade ? "GROOVE COASTER (arcade)" : Info.Kind == GameKind.WaiWaiParty ? "Groove Coaster Wai Wai Party" :
				       Info.Kind == GameKind.Ugcc ? "No game data (UGCC's songs)" : "?";
			}
		}

		/// <summary>A file of the game by its path under a data root, or "".</summary>
		public string Find(string rel) { return Native.Utf8(Native.ugcc_game_find(h, Native.Utf8Z(rel))); }

		/// <summary>The models of the game (model/*.tumo in every data root), by name, sorted.</summary>
		public string[] ModelNames()
		{
			System.Collections.Generic.SortedSet<string> names = new System.Collections.Generic.SortedSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string root in Layers) {
				string dir = System.IO.Path.Combine(root, "model");
				if (!System.IO.Directory.Exists(dir)) continue;
				foreach (string f in System.IO.Directory.GetFiles(dir, "*.tumo")) names.Add(System.IO.Path.GetFileNameWithoutExtension(f));
			}
			string[] a = new string[names.Count];
			names.CopyTo(a);
			return a;
		}

		/// <summary>A model of the game by name: its counts and bounds (false: not there or not readable).</summary>
		public bool ModelInfo(string name, out ModelInfo info) { return Native.ugcc_game_model_info(h, Native.Utf8Z(name), out info) != 0; }

		/// <summary>A .tumo file by its path (the stage editor's own models): its counts and bounds.</summary>
		public static bool FileModelInfo(string path, out ModelInfo info) { return Native.ugcc_game_model_info(IntPtr.Zero, Native.Utf8Z(path), out info) != 0; }

		/// <summary>... and its vertices and index lists.</summary>
		public static bool FileModelData(string path, float[] verts, int[] tris, int[] lines, int[] edges)
		{
			return Native.ugcc_game_model_data(IntPtr.Zero, Native.Utf8Z(path), verts, tris, lines, edges) != 0;
		}

		/// <summary>Its vertices (xyz) and index lists (arrays sized from ModelInfo; any may be null).</summary>
		public bool ModelData(string name, float[] verts, int[] tris, int[] lines, int[] edges)
		{
			return Native.ugcc_game_model_data(h, Native.Utf8Z(name), verts, tris, lines, edges) != 0;
		}

		/// <summary>An effect skin's name (BASIC ...), or "".</summary>
		public string FxSkinName(int id) { return Native.Utf8(Native.ugcc_game_fx_skin(h, id, 0)); }
		/// <summary>An effect skin's sprite sheet (skin/&lt;dir&gt;/img.dat), or "".</summary>
		public string FxSkinSheet(int id) { return Native.Utf8(Native.ugcc_game_fx_skin(h, id, 1)); }
		/// <summary>An effect skin's key (basic ...: its icon is 2d_boost/skin/&lt;key&gt;), or "".</summary>
		public string FxSkinKey(int id) { return Native.Utf8(Native.ugcc_game_fx_skin(h, id, 2)); }

		/// <summary>The chart in `slot` (style * 4 + difficulty); play it at difficulty slot &amp; 3.</summary>
		public Chart LoadChart(Song s, int slot)
		{
			IntPtr p = s.Index >= 0 ? Native.ugcc_game_chart_load(h, s.Index, slot)
			                        : Native.ugcc_game_chart_load_path(h, Native.Utf8Z(s.ChartPath[slot]), s.Info.CamDistScale > 0f ? s.Info.CamDistScale : 1f);
			if (p == IntPtr.Zero) throw new InvalidOperationException("chart: " + Native.LastError);
			return new Chart(p);
		}

		/// <summary>Whether the stage editor can export in place of this song, and why not.</summary>
		public bool Replaceable(Song s, out string why)
		{
			byte[] b = new byte[400];
			bool ok = s.Index >= 0 && Native.ugcc_game_song_replaceable(h, s.Index, b, b.Length) != 0;
			why = s.Index >= 0 ? Native.Utf8(b) : "it is not one of the game's songs";
			return ok;
		}

		public void Dispose()
		{
			if (h != IntPtr.Zero) { Native.ugcc_game_close(h); h = IntPtr.Zero; }
		}
	}

	/// <summary>A check's finding from a stage build.</summary>
	public struct BuildIssue
	{
		public int Severity;          // 0 note, 1 warning, 2 error
		public bool HasBeat;
		public double Beat;
		public string File, Text;
	}

	/// <summary>A stage project built (docs/stage-project.md): what was made and what the checks said.</summary>
	public sealed class BuildReport
	{
		public bool Ok;
		public int Errors, Warnings;
		public int GameLimits;            // the real games' limits the project breaks (0: they would take it)
		public string Folder = "";
		public readonly System.Collections.Generic.List<BuildIssue> Issues = new System.Collections.Generic.List<BuildIssue>();

		/// <summary>modelsFrom: the game whose models opt.GameModels copies into the song (null: none).</summary>
		public static BuildReport Run(string project, string songsDir, BuildOptions opt, Game modelsFrom = null)
		{
			BuildResult r;
			BuildReport rep = new BuildReport();
			rep.Ok = Native.ugcc_project_build(Native.Utf8Z(project), Native.Utf8Z(songsDir), ref opt, modelsFrom != null ? modelsFrom.Handle : IntPtr.Zero, out r) != 0;
			rep.Errors = r.Errors;
			rep.Warnings = r.Warnings;
			rep.GameLimits = r.GameLimits;
			rep.Folder = Native.Utf8(r.Folder);
			for (int i = 0; i < r.Issues; i++) {
				Issue x;
				if (Native.ugcc_project_issue(i, out x) == 0) break;
				rep.Issues.Add(new BuildIssue { Severity = x.Severity, HasBeat = x.HasBeat != 0, Beat = x.Beat, File = Native.Utf8(x.File), Text = Native.Utf8(x.Text) });
			}
			return rep;
		}

		/// <summary>A song of the game made into a stage project (core importer.h) in projectsDir: Folder is the
		/// project made; style 0 Standard, 1 Active (Wai Wai Party); name null: the song's short name.</summary>
		public static BuildReport Import(Game g, int index, int style, string projectsDir, string name = null, bool replace = false)
		{
			BuildResult r;
			BuildReport rep = new BuildReport();
			rep.Ok = Native.ugcc_project_import(g.Handle, index, style, Native.Utf8Z(projectsDir), name != null ? Native.Utf8Z(name) : null, replace ? 1 : 0, out r) != 0;
			rep.Errors = r.Errors;
			rep.Warnings = r.Warnings;
			rep.Folder = Native.Utf8(r.Folder);
			for (int i = 0; i < r.Issues; i++) {
				Issue x;
				if (Native.ugcc_project_issue(i, out x) == 0) break;
				rep.Issues.Add(new BuildIssue { Severity = x.Severity, HasBeat = x.HasBeat != 0, Beat = x.Beat, File = Native.Utf8(x.File), Text = Native.Utf8(x.Text) });
			}
			return rep;
		}
	}

	/// <summary>A file an export made (or left to the caller: the arcade's hit track).</summary>
	public struct ExportedFile
	{
		public string Rel, Path;
		public int Kind, Diff, Slot;      // Kind: 0 chart, 1 sidecar, 2 clip, 3 music, 4 jacket, 5 hit track
		public bool Written;
	}

	/// <summary>A stage project exported in place of a song of a real game (core export.h).</summary>
	public sealed class ExportReport
	{
		public const int KindChart = 0, KindSidecar = 1, KindClip = 2, KindMusic = 3, KindJacket = 4, KindHitTrack = 5;
		public bool Ok;
		public int Errors, Warnings;
		public string Root = "";
		public readonly System.Collections.Generic.List<BuildIssue> Issues = new System.Collections.Generic.List<BuildIssue>();
		public readonly System.Collections.Generic.List<ExportedFile> Files = new System.Collections.Generic.List<ExportedFile>();

		/// <summary>jacket: w x h RGBA8, top row first (null: the game's stays); modelsFrom: a game whose models are copied in
		/// where `game` has not got one the stage uses (null: none).</summary>
		public static ExportReport Run(string project, Game game, int songId, string outDir, bool checkOnly, byte[] jacket, int w, int h, Game modelsFrom = null)
		{
			ExportResult r;
			ExportReport rep = new ExportReport();
			rep.Ok = Native.ugcc_project_export(Native.Utf8Z(project), game.Handle, songId, Native.Utf8Z(outDir), checkOnly ? 1 : 0, jacket, jacket != null ? w : 0, jacket != null ? h : 0,
			                                     modelsFrom != null ? modelsFrom.Handle : IntPtr.Zero, out r) != 0;
			rep.Errors = r.Errors;
			rep.Warnings = r.Warnings;
			rep.Root = Native.Utf8(r.Root);
			for (int i = 0; i < r.Issues; i++) {
				Issue x;
				if (Native.ugcc_project_issue(i, out x) == 0) break;
				rep.Issues.Add(new BuildIssue { Severity = x.Severity, HasBeat = x.HasBeat != 0, Beat = x.Beat, File = Native.Utf8(x.File), Text = Native.Utf8(x.Text) });
			}
			for (int i = 0; i < r.Files; i++) {
				ExportFile f;
				if (Native.ugcc_project_export_file(i, out f) == 0) break;
				string rel = Native.Utf8(f.Rel);
				rep.Files.Add(new ExportedFile { Rel = rel, Path = System.IO.Path.Combine(rep.Root, rel), Kind = f.Kind, Diff = f.Diff, Slot = f.Slot, Written = f.Written != 0 });
			}
			return rep;
		}

		/// <summary>Interleaved float samples as a PCM16 WAV file (the arcade's hit track).</summary>
		public static bool WriteWav(string path, float[] pcm, int channels, int rate)
		{
			return Native.ugcc_wav_write(Native.Utf8Z(path), pcm, pcm.Length / channels, channels, rate) != 0;
		}
	}

	/// <summary>A model of the author's own (.obj .gltf .glb .tumo) made into the games' .tumo, and what the checks say.</summary>
	public sealed class ModelImport
	{
		public bool Ok;
		public ModelReport Report;
		public string Error = "";
		public readonly System.Collections.Generic.List<BuildIssue> Issues = new System.Collections.Generic.List<BuildIssue>();
		public bool FitsGames { get { return Ok && Report.GameLimits == 0; } }

		/// <summary>dst the .tumo to write (null: none).</summary>
		public static ModelImport Run(string src, double scale, bool zUp, bool mirror, string dst)
		{
			ModelImport m = new ModelImport();
			m.Ok = Native.ugcc_model_convert(Native.Utf8Z(src), (float)scale, zUp ? 1 : 0, mirror ? 1 : 0, dst != null ? Native.Utf8Z(dst) : null, out m.Report) != 0;
			m.Error = Native.Utf8(m.Report.Error);
			for (int i = 0; i < m.Report.Issues; i++) {
				Issue x;
				if (Native.ugcc_project_issue(i, out x) == 0) break;
				m.Issues.Add(new BuildIssue { Severity = x.Severity, HasBeat = x.HasBeat != 0, Beat = x.Beat, File = Native.Utf8(x.File), Text = Native.Utf8(x.Text) });
			}
			return m;
		}
	}

	/// <summary>A picture made into flat colour models as the build makes them (ugcc_picture_convert): the numbers, the
	/// checks, and the picture as the games will draw it (Rgba, Report.Width x Report.Height from the top).</summary>
	public sealed class PictureImport
	{
		public bool Ok;
		public PictureReport Report;
		public string Error = "";
		public byte[] Rgba;
		public readonly System.Collections.Generic.List<BuildIssue> Issues = new System.Collections.Generic.List<BuildIssue>();
		public bool FitsGames { get { return Ok && Report.GameLimits == 0; } }

		public static PictureImport Run(string src, int colors, int triangles, int pixels, bool oneSide, double scale)
		{
			PictureImport m = new PictureImport();
			byte[] buf = new byte[512 * 512 * 4];
			m.Ok = Native.ugcc_picture_convert(Native.Utf8Z(src), colors, triangles, pixels, oneSide ? 1 : 0, (float)scale, buf, buf.Length, out m.Report) != 0;
			m.Error = Native.Utf8(m.Report.Error);
			for (int i = 0; i < m.Report.Issues; i++) {
				Issue x;
				if (Native.ugcc_project_issue(i, out x) == 0) break;
				m.Issues.Add(new BuildIssue { Severity = x.Severity, HasBeat = x.HasBeat != 0, Beat = x.Beat, File = Native.Utf8(x.File), Text = Native.Utf8(x.Text) });
			}
			if (m.Ok && m.Report.Width > 0 && m.Report.Height > 0) {
				m.Rgba = new byte[m.Report.Width * m.Report.Height * 4];
				Array.Copy(buf, m.Rgba, m.Rgba.Length);
			}
			return m;
		}
	}

	/// <summary>A music file decoded to float PCM. Dispose it.</summary>
	public sealed class AudioDecoder : IDisposable
	{
		IntPtr h;
		public AudioInfo Info;

		public AudioDecoder(string path)
		{
			h = Native.ugcc_audio_open(Native.Utf8Z(path));
			if (h == IntPtr.Zero) throw new InvalidOperationException("audio: " + Native.LastError);
			Native.ugcc_audio_info(h, out Info);
		}

		/// <summary>Up to `frames` frames, interleaved, into buf; returns the count.</summary>
		public int Read(float[] buf, int frames) { return Native.ugcc_audio_read(h, buf, frames); }
		public bool Seek(int frame) { return Native.ugcc_audio_seek(h, frame) != 0; }

		public void Dispose()
		{
			if (h != IntPtr.Zero) { Native.ugcc_audio_close(h); h = IntPtr.Zero; }
		}
	}

	/// <summary>A picture decoded to RGBA8.</summary>
	public static class ImageDecoder
	{
		/// <summary>RGBA8 pixels (bottom row first when bottomUp), or null.</summary>
		public static byte[] Load(string path, bool bottomUp, out int width, out int height)
		{
			width = height = 0;
			IntPtr im = Native.ugcc_image_load(Native.Utf8Z(path));
			if (im == IntPtr.Zero) return null;
			ImageInfo info;
			Native.ugcc_image_info(im, out info);
			byte[] px = new byte[Native.ugcc_image_pixels(im, null, 0, 0)];
			Native.ugcc_image_pixels(im, px, px.Length, bottomUp ? 1 : 0);
			Native.ugcc_image_free(im);
			width = info.Width;
			height = info.Height;
			return px;
		}
	}
}

namespace Ugcc.Core
{
	/// <summary>A chart's 3D stage (its scene, models, background, fog, way). Dispose it before the chart.</summary>
	public sealed class Stage : IDisposable
	{
		IntPtr h;
		public StageInfo Info;
		public int ModelCount;

		Stage(IntPtr handle) { h = handle; Native.ugcc_stage_info(h, out Info); }

		/// <summary>The stage of a chart loaded from `game`, or null (with the reason in Native.LastError).</summary>
		public static Stage Load(Game game, Chart chart)
		{
			IntPtr p = Native.ugcc_stage_load(game.Handle, chart.Handle);
			return p == IntPtr.Zero ? null : new Stage(p);
		}

		public bool Model(int i, out ModelInfo info) { return Native.ugcc_stage_model_info(h, i, out info) != 0; }

		public bool ModelData(int i, float[] verts, int[] tris, int[] lines, int[] edges)
		{
			return Native.ugcc_stage_model_data(h, i, verts, tris, lines, edges) != 0;
		}

		public int Eval(int tMs, StageItem[] items) { return Native.ugcc_stage_eval(h, tMs, items, items.Length); }

		public StageEnv Env(int tMs)
		{
			StageEnv e;
			Native.ugcc_stage_env(h, tMs, out e);
			return e;
		}

		/// <summary>The chart's spawner records (section 5).</summary>
		public Spawner[] Spawners()
		{
			int n = Native.ugcc_stage_spawners(h, null, 0);
			Spawner[] a = new Spawner[Math.Max(0, n)];
			if (n > 0) Native.ugcc_stage_spawners(h, a, n);
			return a;
		}

		public void Dispose()
		{
			if (h != IntPtr.Zero) { Native.ugcc_stage_free(h); h = IntPtr.Zero; }
		}
	}
}
