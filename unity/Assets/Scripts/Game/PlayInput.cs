// PlayInput.cs -- the player's two sides from the Input System, every change
// with the timestamp of the event that caused it (docs/PLAN.md 2): the play
// feeds each one to the judge at its own time, so a press is judged when it
// happened whatever the frame rate.
//
// The controls are one action map; every key / button slot below can be
// rebound from the options (Bindings), and the overrides are kept in the
// settings as JSON.  Defaults:
//   left  press  F, Space, left shoulder, left trigger     direction  W A S D, left stick, d-pad
//   right press  J, Enter, right shoulder, right trigger,  direction  arrow keys, right stick
//                pad A, pad B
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

		/// <summary>One rebindable slot for the options' control list.</summary>
		public struct Binding
		{
			public string Label;
			public InputAction Action;
			public int Index;
			public bool Gamepad;
		}

		public readonly List<Change> Changes = new List<Change>();
		public readonly List<Binding> Bindings = new List<Binding>();
		public CoreInput State;

		readonly InputActionMap map = new InputActionMap("Play");
		readonly InputAction[] press = new InputAction[2];
		readonly InputAction[] dir = new InputAction[2];
		readonly HashSet<InputControl>[] down = { new HashSet<InputControl>(), new HashSet<InputControl>() };
		double inputToReal;                // realtime - InputState time
		InputActionRebindingExtensions.RebindingOperation rebinding;

		public PlayInput()
		{
			press[0] = map.AddAction("LeftPress", InputActionType.PassThrough);
			press[1] = map.AddAction("RightPress", InputActionType.PassThrough);
			string[][] pressPaths = {
				new[] { "<Keyboard>/f", "<Keyboard>/space", "<Gamepad>/leftShoulder", "<Gamepad>/leftTrigger" },
				new[] { "<Keyboard>/j", "<Keyboard>/enter", "<Gamepad>/rightShoulder", "<Gamepad>/rightTrigger",
				        "<Gamepad>/buttonSouth", "<Gamepad>/buttonEast" }
			};
			string[] sideName = { "Left", "Right" };
			for (int s = 0; s < 2; s++) {
				int keys = 0, pads = 0;
				for (int b = 0; b < pressPaths[s].Length; b++) {
					string p = pressPaths[s][b];
					press[s].AddBinding(p);
					bool pad = p.StartsWith("<Gamepad>");
					Bindings.Add(new Binding {
						Label = sideName[s] + " press  " + (pad ? "pad " + (++pads) : "key " + (++keys)),
						Action = press[s], Index = b, Gamepad = pad
					});
				}
			}
			dir[0] = map.AddAction("LeftDirection", InputActionType.Value, expectedControlLayout: "Vector2");
			dir[0].AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
				.With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
			dir[0].AddBinding("<Gamepad>/leftStick");
			dir[0].AddBinding("<Gamepad>/dpad");
			dir[1] = map.AddAction("RightDirection", InputActionType.Value, expectedControlLayout: "Vector2");
			dir[1].AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
				.With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
			dir[1].AddBinding("<Gamepad>/rightStick");
			string[] parts = { "up", "down", "left", "right" };
			for (int s = 0; s < 2; s++)
				for (int k = 0; k < 4; k++)
					Bindings.Add(new Binding { Label = sideName[s] + " " + parts[k] + "  key", Action = dir[s], Index = 1 + k, Gamepad = false });

			for (int s = 0; s < 2; s++) {
				int side = s;
				press[s].performed += ctx => OnPress(side, ctx);
				press[s].canceled += ctx => OnPress(side, ctx);
				dir[s].performed += ctx => OnDirection(side, ctx);
				dir[s].canceled += ctx => OnDirection(side, ctx);
			}
			SyncTimebase();
		}

		// ---- bindings ----------------------------------------------------------------------------

		public string Describe(Binding b) { return b.Action.GetBindingDisplayString(b.Index); }

		/// <summary>The keyboard controls in one line ("LEFT  F / Space + W A S D  ...").</summary>
		public string Summary()
		{
			string[] sideName = { "LEFT", "RIGHT" };
			System.Text.StringBuilder sb = new System.Text.StringBuilder();
			for (int s = 0; s < 2; s++) {
				if (s > 0) sb.Append("        ");
				sb.Append(sideName[s]).Append("   ");
				bool first = true;
				for (int b = 0; b < press[s].bindings.Count; b++) {
					string p = press[s].bindings[b].effectivePath ?? "";
					if (!p.StartsWith("<Keyboard>")) continue;
					if (!first) sb.Append(" / ");
					sb.Append(press[s].GetBindingDisplayString(b));
					first = false;
				}
				sb.Append("  +  ");
				for (int k = 1; k <= 4; k++) sb.Append(dir[s].GetBindingDisplayString(k)).Append(k < 4 ? " " : "");
			}
			return sb.ToString();
		}

		public bool Rebinding { get { return rebinding != null; } }

		/// <summary>Listen for the next key / button for slot b (Escape cancels); done(true)
		/// once bound.</summary>
		public void Rebind(Binding b, Action<bool> done)
		{
			CancelRebind();
			bool was = map.enabled;
			map.Disable();
			rebinding = b.Action.PerformInteractiveRebinding(b.Index)
				.WithControlsHavingToMatchPath(b.Gamepad ? "<Gamepad>" : "<Keyboard>")
				.WithCancelingThrough("<Keyboard>/escape")
				.WithMatchingEventsBeingSuppressed()
				.OnComplete(op => { Finish(); if (was) map.Enable(); if (done != null) done(true); })
				.OnCancel(op => { Finish(); if (was) map.Enable(); if (done != null) done(false); })
				.Start();
		}

		void Finish()
		{
			if (rebinding != null) { rebinding.Dispose(); rebinding = null; }
		}

		public void CancelRebind() { if (rebinding != null) rebinding.Cancel(); }

		public string SaveOverrides() { return map.SaveBindingOverridesAsJson(); }

		public void LoadOverrides(string json)
		{
			if (string.IsNullOrEmpty(json)) return;
			try { map.LoadBindingOverridesFromJson(json); } catch (Exception e) { Debug.LogWarning("bindings: " + e.Message); }
		}

		public void ResetOverrides() { map.RemoveAllBindingOverrides(); }

		// ---- play ----------------------------------------------------------------------------------

		public void Enable()
		{
			Changes.Clear();
			State = new CoreInput();
			down[0].Clear();
			down[1].Clear();
			map.Enable();
		}

		public void Disable() { map.Disable(); }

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
			CancelRebind();
			map.Dispose();
		}
	}
}
