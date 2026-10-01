# Timing: the clock, the picture, the judge

How UGCC-PC turns the music's position into the picture and the judgement,
and where each game's own numbers come in.

## 1. The clock

`SongClock.cs`: the audio device's mixer position (`AudioSettings.dspTime`)
mapped onto the high-resolution timer, minus the output latency
(`SongClock.DeviceLatency()`: Unity's DSP buffer queue, ~21 ms at 48 kHz /
256 x 4) and the player's audio offset (Options -> Audio). That is the
**heard** time: the song as it is heard now.

Every press is placed on the same timeline by its input event's own
timestamp (`PlayInput.cs`), not by the frame that saw it. Gamepads are
polled, not evented, so the Input System polls them at 1000 Hz
(`GameMain.cs`); at its default 60 Hz a press would be stamped up to 16 ms
late.

## 2. The games' two offsets

Both games ship a `system.cfg` with two timing keys (Wai Wai Party's research:
wwp3ds game-rules.md 1.1, 3.1):

* `GameTimeOffset`: game time = the sound's time + this (the picture runs on
  game time);
* `JudgTimeOffset`: judge time = game time + this.

| | GameTimeOffset | JudgTimeOffset | judge vs the sound | the picture vs the judge |
|---|---|---|---|---|
| Wai Wai Party | -20 | 0 | -20 | 0 |
| arcade (GC1EX, GC4MAX) | +12 | -32 | -20 | 32 ms ahead |

(Wai Wai Party's own file keeps the arcade's values as comments: "AC の値".)
Both judge 20 ms behind their sound API's position -- that term is the
platform's output latency, which UGCC measures instead (section 1). What
differs is the picture: **the arcade draws 32 ms ahead of its judge**, so a
press made when a mark meets the rider on screen lands on time once the
monitor's own delay is counted. UGCC reads the offsets from the game's file
(core `rules.c`, `UgccGameInfo.judg_time_offset_ms`) and draws at the heard
time + `-JudgTimeOffset` (`PlaySession.VisualLeadMs`): 32 ms on arcade data,
none on Wai Wai Party's. The judge and the hit sounds stay on the heard time;
judgements are drawn on the picture's timeline (`PlaySession.JudgeToDrawMs`).

Before this, arcade data was drawn on the judge's time: every press made by
eye landed ~32 ms late -- SLOW, and at the narrow windows a MISS.

## 3. The judge's rules, per game

The core's judge (wwp3ds's, Wai Wai Party's rules) takes each game's own
values from its `system.cfg` when a play starts (`config_apply_rules`):

| key | Wai Wai Party (buttons) | GC1EX | GC4MAX |
|---|---|---|---|
| hit window, ms each side, SIMPLE / NORMAL / HARD / EXTRA | 120 x4 (`*TimingOverrideKey`) | the chart's own (no override) | 202 / 168 / 134 / 134 |
| GreatMinTime | 34 | 0 | 32 |
| ScratchEnableTime / BeatEnableTime | 300 / 250 | 250 / 200 | 250 / 200 |
| SlideOffsetTimingOverride | 34 | 0 = 0.2 beat | 34 |

Where a game sets no window (GC1EX), each chart carries its own: the four
timing lists (Miss, Unmute, Limit, Mute) after the BPM map in the chart's
section 0 (the `_ext` sidecar's are the dual-slide partner lane's), each
entry {time, kind, value}: kind 1 = ms, kind 3 = the gap to the next note,
otherwise beats. Wai Wai Party counts those beats at a fixed 170 BPM; the
arcade's program counts them at **the song's own tempo** at the mark (GC4MAX
`game.exe` 0x5eb46c..0x5eb487: the tempo table at the mark's time, 60000.0 /
BPM; then `MarkMissTime x` and `0.2 x` that beat for the miss lead and the
SLIDE widening; there is no 170.0 anywhere in it). Play merrily (180 BPM)
on GC1EX: EXTRA 0.3 beat = 100 ms, SIMPLE 0.45 = 150 ms.

The classifier is unchanged: GREAT / COOL / GOOD at 35 / 65 / 100 % of the
window (the arcade ships no `NormalMarkHitRate`), GREAT at least GreatMinTime.

## 4. What is left to the player

Options -> Audio: the **audio offset** moves when the music is heard (a slow
audio device), the **judge offset** when presses count (+ = later), and the
calibration (tap to clicks) sets the judge offset from the player's own taps.
A monitor or TV with more delay than the arcade's is the one case the game's
32 ms lead cannot know about.
