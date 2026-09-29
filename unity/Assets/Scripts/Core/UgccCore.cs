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
		public bool IsAdlib { get { return (Flags & 2) != 0; } }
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
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_config_line([MarshalAs(UnmanagedType.LPStr)] string line);

		[DllImport(Dll, CallingConvention = CC)] public static extern IntPtr ugcc_chart_load([MarshalAs(UnmanagedType.LPStr)] string path);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_chart_free(IntPtr c);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_chart_info(IntPtr c, out ChartInfo info);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_notes(IntPtr c, int first, int count, [Out] Note[] outNotes);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_duals(IntPtr c, int first, int count, [Out] Note[] outNotes);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_rail(IntPtr c, int first, int count, [Out] RailPoint[] outRail);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_chart_rail_at(IntPtr c, int tMs, [Out] float[] xyz);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_chart_bpm_at(IntPtr c, int tMs);
		[DllImport(Dll, CallingConvention = CC)] public static extern float ugcc_chart_beat_at(IntPtr c, int tMs);

		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_camera_at(IntPtr c, int tMs, out Camera cam);

		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_play_begin(IntPtr c, int difficulty, int autoplay);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_update(int judgeMs, ref Input input);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_update(int judgeMs, IntPtr nothingHeld);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_update_replay(ref ReplayRecord rec);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_play_events([Out] Event[] outEvents, int max);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_state(out PlayState state);
		[DllImport(Dll, CallingConvention = CC)] public static extern int ugcc_play_marks(int first, int count, [Out] MarkState[] outMarks);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_finish(int judgeMs, out Result result);
		[DllImport(Dll, CallingConvention = CC)] public static extern void ugcc_play_end();

		public const int ApiVersion = 1;

		public static string LastError { get { return Marshal.PtrToStringAnsi(ugcc_last_error()) ?? ""; } }

		/// <summary>Null if the DLL is the one these bindings describe, else what differs.</summary>
		public static string Check()
		{
			int v = ugcc_api_version();
			if (v != ApiVersion) return "ugcc_core API " + v + ", the bindings are for " + ApiVersion;
			Type[] types = { typeof(ChartInfo), typeof(Note), typeof(RailPoint), typeof(Camera), typeof(Input),
			                 typeof(ReplayRecord), typeof(Event), typeof(MarkState), typeof(PlayState), typeof(Result) };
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

		Chart(IntPtr handle) { h = handle; Native.ugcc_chart_info(h, out Info); }

		public static Chart Load(string wchPath)
		{
			IntPtr p = Native.ugcc_chart_load(wchPath);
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

		public Camera CameraAt(int judgeMs)
		{
			Camera c;
			Native.ugcc_camera_at(h, judgeMs, out c);
			return c;
		}

		public void Dispose()
		{
			if (h != IntPtr.Zero) { Native.ugcc_chart_free(h); h = IntPtr.Zero; }
		}
	}
}
