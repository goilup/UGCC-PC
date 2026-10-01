// Motion.cs -- the menus' timing: easing curves and the steps of a screen's
// entrance, after the arcade's (GROOVE COASTER 4's pages come up out of white,
// the title band wipes in, the chosen song's card pops, the rows follow one by
// one, the controls last).  Everything takes `k`, the seconds since the screen
// opened, so a screen's look at any moment is a pure function of its clock.
using UnityEngine;

namespace Ugcc
{
	public static class Motion
	{
		/// <summary>0 .. 1 over [start, start + dur] (clamped).</summary>
		public static float Lin(float k, float start, float dur) { return dur <= 0f ? (k >= start ? 1f : 0f) : Mathf.Clamp01((k - start) / dur); }

		/// <summary>Ease out (cubic): fast, then settling.</summary>
		public static float Out(float k, float start, float dur) { float x = 1f - Lin(k, start, dur); return 1f - x * x * x; }

		/// <summary>Ease in and out (smoothstep).</summary>
		public static float InOut(float k, float start, float dur) { float x = Lin(k, start, dur); return x * x * (3f - 2f * x); }

		/// <summary>Ease out with an overshoot (a pop): passes 1 a little, then comes back.</summary>
		public static float Pop(float k, float start, float dur, float over = 1.7f)
		{
			float x = Lin(k, start, dur) - 1f;
			return 1f + x * x * ((over + 1f) * x + over);
		}

		/// <summary>An exponential approach of `cur` to `target` with a time constant of `tau` seconds.</summary>
		public static float Toward(float cur, float target, float dt, float tau)
		{
			if (tau <= 0f) return target;
			return Mathf.Lerp(cur, target, 1f - Mathf.Exp(-dt / tau));
		}

		// ---- a screen's entrance (both looks use the same steps) ------------------------------

		/// <summary>The page coming up out of the wash colour.</summary>
		public static float Wash(float k) { return 1f - Out(k, 0f, 0.42f); }
		/// <summary>The title band.</summary>
		public static float Band(float k) { return Out(k, 0.03f, 0.26f); }
		/// <summary>The title's words, after the band.</summary>
		public static float Title(float k) { return Out(k, 0.14f, 0.22f); }
		/// <summary>The tabs.</summary>
		public static float Tabs(float k) { return Out(k, 0.12f, 0.24f); }
		/// <summary>The main card.</summary>
		public static float Card(float k) { return Out(k, 0.06f, 0.24f); }
		/// <summary>A row `away` steps from the chosen one: each a little after the one before.</summary>
		public static float Row(float k, int away) { return Out(k, 0.16f + 0.028f * Mathf.Min(away, 12), 0.2f); }
		/// <summary>The help and the controls at the bottom.</summary>
		public static float Help(float k) { return Out(k, 0.1f, 0.3f); }
	}
}
