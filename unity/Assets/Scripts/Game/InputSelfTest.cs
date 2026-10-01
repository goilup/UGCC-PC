// InputSelfTest.cs -- the autotest's check of the play's controls (-inputtest):
// a virtual gamepad is added to the Input System (no real device or the OS's
// input is touched) and fed states as they happen, one step a frame, and
// PlayInput's state is compared with what Wai Wai Party's button mode gives:
// the d-pad presses the left side and points it, a face button presses the
// right side and points it by where it sits, a trigger only presses, a stick
// only points -- and the stick's chatter guard keeps a spring-back past the
// centre out for 100 ms, then takes a stick still held there.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using CoreInput = Ugcc.Core.Input;

namespace Ugcc
{
	public sealed class InputSelfTest
	{
		struct Step
		{
			public string What;
			public GamepadState? State;   // null: no new state (the step only waits)
			public double Wait;           // how long after it to look (s; at least the next frame)
			public Func<CoreInput, bool> Expect;
		}

		readonly List<Step> steps = new List<Step>();
		Gamepad pad;
		int at = -1, failed;
		double checkAt;
		public int Failed { get { return failed; } }

		public InputSelfTest()
		{
			Add("d-pad up: LEFT press + up", Pad(GamepadButton.DpadUp), 0, s => s.Held0 == 1 && s.DirValid0 == 1 && Near(s.DirDeg0, 0f) && s.Held1 == 0);
			Add("d-pad up + right: LEFT press + up-right", Pad(GamepadButton.DpadUp, GamepadButton.DpadRight), 0, s => s.Held0 == 1 && s.DirValid0 == 1 && Near(s.DirDeg0, 45f));
			Add("all let go", Pad(), 0, s => s.Held0 == 0 && s.DirValid0 == 0 && s.Held1 == 0 && s.DirValid1 == 0);
			Add("face button east: RIGHT press + right", Pad(GamepadButton.East), 0, s => s.Held1 == 1 && s.DirValid1 == 1 && Near(s.DirDeg1, 90f) && s.Held0 == 0);
			Add("face button south: RIGHT press + down", Pad(GamepadButton.South), 0, s => s.Held1 == 1 && s.DirValid1 == 1 && Near(s.DirDeg1, 180f));
			Add("left trigger: LEFT press only", Trigger(1f), 0, s => s.Held0 == 1 && s.DirValid0 == 0 && s.Held1 == 0);
			Add("all let go", Pad(), 0, s => s.Held0 == 0 && s.DirValid0 == 0);
			// the stick: right, back to the centre, a spring-back left 40 ms later -- refused -- and, held there
			// past the 100 ms, taken
			Add("left stick right: LEFT right, no press", Stick(1f, 0f), 0, s => s.DirValid0 == 1 && Near(s.DirDeg0, 90f) && s.Held0 == 0);
			Add("left stick back to the centre", Stick(0f, 0f), 0, s => s.DirValid0 == 0);
			Add("left stick springs back left within 100 ms: refused", Stick(-1f, 0f), 0, s => s.DirValid0 == 0);
			Add("... still left once the guard has run out: taken", null, 0.15, s => s.DirValid0 == 1 && Near(s.DirDeg0, 270f));
			Add("right stick up: RIGHT up", RightStick(0f, 1f), 0, s => s.DirValid1 == 1 && Near(s.DirDeg1, 0f) && s.Held1 == 0);
			Add("all let go", new GamepadState(), 0, s => s.Held0 == 0 && s.Held1 == 0 && s.DirValid1 == 0);
		}

		void Add(string what, GamepadState? st, double wait, Func<CoreInput, bool> expect)
		{
			steps.Add(new Step { What = what, State = st, Wait = wait, Expect = expect });
		}

		static bool Near(float a, float b) { return Mathf.Abs(Mathf.DeltaAngle(a, b)) < 1f; }

		static GamepadState Pad(params GamepadButton[] buttons)
		{
			GamepadState s = new GamepadState();
			foreach (GamepadButton b in buttons) s = s.WithButton(b, true);
			return s;
		}

		static GamepadState Trigger(float v) { GamepadState s = new GamepadState(); s.leftTrigger = v; return s; }
		static GamepadState Stick(float x, float y) { GamepadState s = new GamepadState(); s.leftStick = new Vector2(x, y); return s; }
		static GamepadState RightStick(float x, float y) { GamepadState s = new GamepadState(); s.rightStick = new Vector2(x, y); return s; }

		/// <summary>One frame: check the last step's result, queue the next; true when all are done.</summary>
		public bool Frame(PlayInput input, Action<string> log)
		{
			double now = Time.realtimeSinceStartupAsDouble;
			if (at < 0) {
				pad = InputSystem.AddDevice<Gamepad>("UGCC test pad");
				input.Enable();
				log("input test: a virtual gamepad, " + steps.Count + " steps");
			} else if (now < checkAt) {
				input.SyncTimebase();
				return false;
			} else {
				// the state the step's event made, before the frame's tick (which lets a run-out guard go)
				Step s = steps[at];
				CoreInput st = input.State;
				bool ok = s.Expect(st);
				if (!ok) failed++;
				log(string.Format("  {0} {1}  (L held {2} dir {3} {4:F0}  R held {5} dir {6} {7:F0})", ok ? "ok  " : "FAIL", s.What,
				                  st.Held0, st.DirValid0, st.DirDeg0, st.Held1, st.DirValid1, st.DirDeg1));
				input.SyncTimebase();
			}
			at++;
			if (at >= steps.Count) {
				input.Disable();
				InputSystem.RemoveDevice(pad);
				log("input test: " + (failed == 0 ? "all passed" : failed + " failed"));
				return true;
			}
			if (steps[at].State.HasValue) InputSystem.QueueStateEvent(pad, steps[at].State.Value);
			checkAt = now + steps[at].Wait;
			return false;
		}
	}
}
