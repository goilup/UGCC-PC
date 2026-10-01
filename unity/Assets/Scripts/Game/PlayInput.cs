// PlayInput.cs -- the player's two sides from the Input System, every change
// with the timestamp of the event that caused it (docs/PLAN.md 2): the play
// feeds each one to the judge at its own time, so a press is judged when it
// happened whatever the frame rate.
//
// The controls are Wai Wai Party's (Controls.cs): per side a press made of
// many buttons, four direction buttons and a stick, one button free to be a
// press and a direction at once (the d-pad, the face buttons).  A side's
// direction is its held direction buttons (two make a diagonal, opposites
// cancel), else its stick past half way.  The stick has the game's chatter
// guard (LeverChatteringTime, 100 ms: wwp3ds game-rules.md 8.1): for 100 ms
// after it leaves a direction, the opposite way and its two neighbours are
// not taken, so a stick springing back past the centre is not a flick.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using CoreInput = Ugcc.Core.Input;

namespace Ugcc
{
	public sealed class PlayInput : IDisposable
	{
		public struct Change
		{
			public double Real;            // Time.realtimeSinceStartupAsDouble timeline
			public CoreInput State;
		}

		public readonly List<Change> Changes = new List<Change>();
		public CoreInput State;

		/// <summary>The stick's chatter guard (s): the game's LeverChatteringTime (100 ms in every one read).</summary>
		public double GuardSeconds = 0.1;
		const float StickOn = 0.5f;        // a stick points once it is past half way

		InputActionMap map;
		List<string>[] bindings;
		readonly InputAction[] press = new InputAction[2], stick = new InputAction[2];
		readonly InputAction[,] dir = new InputAction[2, 4];
		readonly HashSet<InputControl>[] down = { new HashSet<InputControl>(), new HashSet<InputControl>() };
		readonly HashSet<InputControl>[,] dirDown = new HashSet<InputControl>[2, 4];
		readonly Dictionary<InputControl, Vector2>[] stickAt = { new Dictionary<InputControl, Vector2>(), new Dictionary<InputControl, Vector2>() };
		readonly float[] stickSector = { float.NaN, float.NaN }, guardDeg = new float[2];
		readonly double[] guardUntil = new double[2];
		double inputToReal;                // realtime - InputState time

		public PlayInput(List<string>[] b)
		{
			for (int s = 0; s < 2; s++)
				for (int k = 0; k < 4; k++) dirDown[s, k] = new HashSet<InputControl>();
			Apply(b);
			SyncTimebase();
		}

		/// <summary>The bindings in use (a copy).</summary>
		public List<string>[] Bindings { get { return Controls.Copy(bindings); } }

		/// <summary>New bindings: the actions made again (enabled again if they were).</summary>
		public void Apply(List<string>[] b)
		{
			bool was = map != null && map.enabled;
			if (map != null) map.Dispose();
			bindings = Controls.Copy(b);
			map = new InputActionMap("Play");
			string[] side = { "Left", "Right" }, way = { "Up", "Down", "Left", "Right" };
			for (int s = 0; s < 2; s++) {
				int si = s, r0 = s * Controls.PerSide;
				press[s] = map.AddAction(side[s] + "Press", InputActionType.PassThrough);
				foreach (string p in bindings[r0]) press[s].AddBinding(p);
				press[s].performed += ctx => OnPress(si, ctx);
				press[s].canceled += ctx => OnPress(si, ctx);
				for (int k = 0; k < 4; k++) {
					int ki = k;
					dir[s, k] = map.AddAction(side[s] + way[k], InputActionType.PassThrough);
					foreach (string p in bindings[r0 + 1 + k]) dir[s, k].AddBinding(p);
					dir[s, k].performed += ctx => OnDirButton(si, ki, ctx);
					dir[s, k].canceled += ctx => OnDirButton(si, ki, ctx);
				}
				stick[s] = map.AddAction(side[s] + "Stick", InputActionType.PassThrough, expectedControlLayout: "Vector2");
				foreach (string p in bindings[r0 + 5]) stick[s].AddBinding(p);
				stick[s].performed += ctx => OnStick(si, ctx);
				stick[s].canceled += ctx => OnStick(si, ctx);
			}
			Clear();
			if (was) map.Enable();
		}

		void Clear()
		{
			State = new CoreInput();
			for (int s = 0; s < 2; s++) {
				down[s].Clear();
				for (int k = 0; k < 4; k++) dirDown[s, k].Clear();
				stickAt[s].Clear();
				stickSector[s] = float.NaN;
				guardUntil[s] = 0;
			}
		}

		/// <summary>The keyboard controls in one line ("LEFT  F / Space + W A S D  ...").</summary>
		public string Summary()
		{
			string[] sideName = { "LEFT", "RIGHT" };
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			for (int s = 0; s < 2; s++) {
				if (s > 0) sb.Append("        ");
				sb.Append(sideName[s]).Append("   ");
				bool first = true;
				foreach (string p in bindings[s * Controls.PerSide]) {
					if (!p.StartsWith("<Keyboard>")) continue;
					if (!first) sb.Append(" / ");
					sb.Append(Controls.Name(p, 0));
					first = false;
				}
				sb.Append("  +  ");
				for (int k = 0; k < 4; k++)
					foreach (string p in bindings[s * Controls.PerSide + 1 + k])
						if (p.StartsWith("<Keyboard>")) { sb.Append(Controls.Name(p, 0)).Append(k < 3 ? " " : ""); break; }
			}
			return sb.ToString();
		}

		// ---- play ----------------------------------------------------------------------------------

		public void Enable()
		{
			Changes.Clear();
			Clear();
			map.Enable();
		}

		public void Disable() { map.Disable(); }

		/// <summary>Once per frame: the input timeline against the realtime one, and a stick held into a
		/// guarded way taken once the guard has run out.</summary>
		public void SyncTimebase()
		{
			inputToReal = Time.realtimeSinceStartupAsDouble - InputState.currentTime;
			double now = InputState.currentTime;
			for (int s = 0; s < 2; s++)
				if (guardUntil[s] > 0 && now >= guardUntil[s]) {
					double at = guardUntil[s];
					guardUntil[s] = 0;
					Evaluate(s, at);
				}
		}

		void OnPress(int side, InputAction.CallbackContext ctx)
		{
			bool isDown = ctx.phase != InputActionPhase.Canceled && ctx.ReadValue<float>() > 0.5f;
			if (isDown) down[side].Add(ctx.control);
			else down[side].Remove(ctx.control);
			byte held = (byte)(down[side].Count > 0 ? 1 : 0);
			if (side == 0 ? held == State.Held0 : held == State.Held1) return;
			if (side == 0) State.Held0 = held;
			else State.Held1 = held;
			Push(ctx.time);
		}

		void OnDirButton(int side, int k, InputAction.CallbackContext ctx)
		{
			bool isDown = ctx.phase != InputActionPhase.Canceled && ctx.ReadValue<float>() > 0.5f;
			if (isDown) dirDown[side, k].Add(ctx.control);
			else dirDown[side, k].Remove(ctx.control);
			Evaluate(side, ctx.time);
		}

		void OnStick(int side, InputAction.CallbackContext ctx)
		{
			stickAt[side][ctx.control] = ctx.phase == InputActionPhase.Canceled ? Vector2.zero : ctx.ReadValue<Vector2>();
			Evaluate(side, ctx.time);
		}

		/// <summary>The side's direction now: its direction buttons, else its stick (through the guard).</summary>
		void Evaluate(int side, double time)
		{
			Vector2 d = Vector2.zero;
			if (dirDown[side, 0].Count > 0) d.y += 1f;
			if (dirDown[side, 1].Count > 0) d.y -= 1f;
			if (dirDown[side, 2].Count > 0) d.x -= 1f;
			if (dirDown[side, 3].Count > 0) d.x += 1f;
			byte valid = 0;
			float deg = 0f;
			if (d != Vector2.zero) {
				valid = 1;
				deg = Deg(d);
			} else {
				Vector2 v = Vector2.zero;
				foreach (Vector2 x in stickAt[side].Values) if (x.sqrMagnitude > v.sqrMagnitude) v = x;
				float sector = float.NaN;
				if (v.sqrMagnitude > StickOn * StickOn) {
					deg = Deg(v);
					bool guarded = guardUntil[side] > 0 && time < guardUntil[side] && Mathf.Abs(Mathf.DeltaAngle(deg, guardDeg[side])) <= 67.5f;
					if (!guarded) { valid = 1; sector = Mathf.Repeat(Mathf.Round(deg / 45f) * 45f, 360f); }
				}
				// leaving a way arms the guard on its opposite and their neighbours (one 45-degree sector each side)
				if (!float.IsNaN(stickSector[side]) && !(sector == stickSector[side])) {
					guardDeg[side] = stickSector[side] + 180f;
					guardUntil[side] = time + GuardSeconds;
				}
				if (valid != 0 || float.IsNaN(sector)) stickSector[side] = sector;
			}
			byte was = side == 0 ? State.DirValid0 : State.DirValid1;
			float wasDeg = side == 0 ? State.DirDeg0 : State.DirDeg1;
			if (valid == was && (valid == 0 || Mathf.Abs(Mathf.DeltaAngle(deg, wasDeg)) < 0.5f)) return;
			if (side == 0) { State.DirValid0 = valid; State.DirDeg0 = deg; }
			else { State.DirValid1 = valid; State.DirDeg1 = deg; }
			Push(time);
		}

		/// <summary>A vector's screen angle: 0 = up, clockwise.</summary>
		static float Deg(Vector2 v)
		{
			float deg = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;
			return deg < 0f ? deg + 360f : deg;
		}

		void Push(double inputTime)
		{
			double real = inputTime + inputToReal;
			double now = Time.realtimeSinceStartupAsDouble;
			if (real > now || real < now - 1.0) real = now;       // a timestamp from another timeline: use now
			Change c;
			c.Real = real;
			c.State = State;
			Changes.Add(c);
		}

		public void Dispose()
		{
			if (map != null) map.Dispose();
		}
	}
}
