// PlayInput.cs -- the player's two sides from the Input System, every change
// with the timestamp of the event that caused it (docs/PLAN.md 2): the play
// feeds each one to the judge at its own time, so a press is judged when it
// happened whatever the frame rate.
//
// Default layout (key rebinding: M5):
//   left  press  F, Space, left shoulder / trigger      direction  W A S D, left stick, d-pad
//   right press  J, Enter, right shoulder / trigger,    direction  arrow keys, right stick
//                pad A / B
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

		readonly InputAction[] press = new InputAction[2];
		readonly InputAction[] dir = new InputAction[2];
		readonly HashSet<InputControl>[] down = { new HashSet<InputControl>(), new HashSet<InputControl>() };
		double inputToReal;                // realtime - InputState time

		public PlayInput()
		{
			press[0] = new InputAction("LeftPress", InputActionType.PassThrough);
			foreach (string p in new[] { "<Keyboard>/f", "<Keyboard>/space", "<Gamepad>/leftShoulder", "<Gamepad>/leftTrigger" })
				press[0].AddBinding(p);
			press[1] = new InputAction("RightPress", InputActionType.PassThrough);
			foreach (string p in new[] { "<Keyboard>/j", "<Keyboard>/enter", "<Keyboard>/numpadEnter", "<Gamepad>/rightShoulder",
			                             "<Gamepad>/rightTrigger", "<Gamepad>/buttonSouth", "<Gamepad>/buttonEast" })
				press[1].AddBinding(p);

			dir[0] = new InputAction("LeftDirection", InputActionType.Value, expectedControlType: "Vector2");
			dir[0].AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
				.With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
			dir[0].AddBinding("<Gamepad>/leftStick");
			dir[0].AddBinding("<Gamepad>/dpad");
			dir[1] = new InputAction("RightDirection", InputActionType.Value, expectedControlType: "Vector2");
			dir[1].AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
				.With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
			dir[1].AddBinding("<Gamepad>/rightStick");

			for (int s = 0; s < 2; s++) {
				int side = s;
				press[s].performed += ctx => OnPress(side, ctx);
				press[s].canceled += ctx => OnPress(side, ctx);
				dir[s].performed += ctx => OnDirection(side, ctx);
				dir[s].canceled += ctx => OnDirection(side, ctx);
			}
			SyncTimebase();
		}

		public void Enable()
		{
			Changes.Clear();
			State = new CoreInput();
			down[0].Clear();
			down[1].Clear();
			for (int s = 0; s < 2; s++) { press[s].Enable(); dir[s].Enable(); }
		}

		public void Disable()
		{
			for (int s = 0; s < 2; s++) { press[s].Disable(); dir[s].Disable(); }
		}

		/// <summary>Once per frame: the input timeline against the realtime one.</summary>
		public void SyncTimebase()
		{
			inputToReal = Time.realtimeSinceStartupAsDouble - InputState.currentTime;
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

		void OnDirection(int side, InputAction.CallbackContext ctx)
		{
			Vector2 v = ctx.phase == InputActionPhase.Canceled ? Vector2.zero : ctx.ReadValue<Vector2>();
			byte valid = (byte)(v.sqrMagnitude > 0.25f ? 1 : 0);
			float deg = 0f;
			if (valid != 0) {
				deg = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;   // 0 = up, clockwise
				if (deg < 0f) deg += 360f;
			}
			byte was = side == 0 ? State.DirValid0 : State.DirValid1;
			float wasDeg = side == 0 ? State.DirDeg0 : State.DirDeg1;
			if (valid == was && (valid == 0 || Mathf.Abs(Mathf.DeltaAngle(deg, wasDeg)) < 0.5f)) return;
			if (side == 0) { State.DirValid0 = valid; State.DirDeg0 = deg; }
			else { State.DirValid1 = valid; State.DirDeg1 = deg; }
			Push(ctx.time);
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
			for (int s = 0; s < 2; s++) { press[s].Dispose(); dir[s].Dispose(); }
		}
	}
}
