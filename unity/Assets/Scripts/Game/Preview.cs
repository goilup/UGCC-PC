// Preview.cs -- the chosen song's preview in SELECT MUSIC and SELECT MODE, as
// the arcade plays it: the song list's preview window (start / end ms; 20 s
// from 30 % in when a song has none), looped with fades at both ends.  A
// choice has to settle for a moment before its audio is read, so scrolling
// through the list stays smooth; the window is decoded a quarter second at
// a time (Opus seeks by packet in the core), well ahead of the playback.
// The arcade's songs come in two tracks, the BGM and the hit track (_SHOT.wav,
// which carries parts of the song itself -- a lead, a drum part); the preview
// mixes the hit track in, sample for sample, as the play does.
using System;
using UnityEngine;
using Ugcc.Core;

namespace Ugcc
{
	public sealed class Preview : IDisposable
	{
		const float Settle = 0.3f, Edge = 0.6f, MaxSeconds = 30f, OutSeconds = 0.15f, InSeconds = 0.3f;

		readonly AudioSource src;
		Song want, playing;
		float wantSince, gain;
		AudioDecoder dec, shot;
		AudioClip clip;
		int rate, channels, shotChannels, total, decoded;
		float[] buf, shotBuf;

		/// <summary>The difficulty whose hit track is mixed in (0..3: the one last played).</summary>
		public int Slot;
		/// <summary>The hit track's gain against the BGM (the hit sound volume over the music volume).</summary>
		public float ShotGain = 1f;

		public Preview(GameObject host)
		{
			src = host.AddComponent<AudioSource>();
			src.playOnAwake = false;
			src.loop = true;
		}

		/// <summary>The song to preview now (null: none).</summary>
		public void Want(Song s)
		{
			if (s == want) return;
			want = s;
			wantSince = Time.unscaledTime;
		}

		public void Update(float volume)
		{
			float dt = Time.unscaledDeltaTime;
			if (playing != want) {
				// the old one fades out quickly; the new one starts once the choice has settled
				if (clip != null && src.isPlaying && gain > 0.01f) {
					gain = Mathf.MoveTowards(gain, 0f, dt / OutSeconds);
					src.volume = volume * gain;
					return;
				}
				Release();
				if (want != null && Time.unscaledTime - wantSince >= Settle) Begin(want);
				return;
			}
			if (dec != null) Pump(2);
			if (clip == null) return;
			if (!src.isPlaying && decoded >= Math.Min(total, rate * 3 / 2)) src.Play();
			if (src.isPlaying) {
				float pos = src.time, len = clip.length;
				float env = Mathf.Clamp01(pos / Edge) * Mathf.Clamp01((len - pos) / Edge);
				gain = Mathf.MoveTowards(gain, 1f, dt / InSeconds);
				src.volume = volume * env * gain;
			}
		}

		void Begin(Song s)
		{
			playing = s;
			gain = 0f;
			if (string.IsNullOrEmpty(s.MusicPath)) return;
			try {
				dec = new AudioDecoder(s.MusicPath);
			} catch (Exception e) {
				Debug.LogWarning("preview: " + e.Message);
				dec = null;
				return;
			}
			AudioInfo ai = dec.Info;
			rate = ai.Rate;
			channels = ai.Channels;
			if (rate <= 0 || channels <= 0 || ai.Frames <= 0) { Release(); playing = s; return; }
			long start = s.Info.PreviewStartMs, end = s.Info.PreviewEndMs;
			if (end <= start + 1000) {
				start = (long)(ai.Frames * 1000.0 / rate * 0.3);
				end = start + 20000;
			}
			int f0 = (int)Math.Min(Math.Max(0L, start * rate / 1000), ai.Frames - 1);
			int f1 = (int)Math.Min(Math.Max(f0 + 1L, end * rate / 1000), ai.Frames);
			f1 = Math.Min(f1, f0 + (int)(MaxSeconds * rate));
			dec.Seek(f0);
			OpenShot(s, f0);
			total = f1 - f0;
			decoded = 0;
			clip = AudioClip.Create("preview", total, channels, rate, false);
			src.clip = clip;
			src.volume = 0f;
			buf = new float[(rate / 4) * channels];
		}

		/// <summary>Decode up to `chunks` quarter seconds into the clip.</summary>
		void Pump(int chunks)
		{
			for (int k = 0; k < chunks && decoded < total; k++) {
				int n = Math.Min(rate / 4, total - decoded);
				int got = dec.Read(buf, n);
				if (got <= 0) { total = decoded; break; }
				if (shot != null) MixShot(got);
				if (got * channels == buf.Length) {
					clip.SetData(buf, decoded);
				} else {
					float[] exact = new float[got * channels];
					Array.Copy(buf, exact, exact.Length);
					clip.SetData(exact, decoded);
				}
				decoded += got;
			}
			if (decoded >= total) {
				dec.Dispose();
				dec = null;
				if (shot != null) { shot.Dispose(); shot = null; }
			}
		}

		/// <summary>The song's hit track (the chosen difficulty's, else any chart's) from frame f0, if it has one
		/// at the BGM's rate.</summary>
		void OpenShot(Song s, int f0)
		{
			string path = "";
			if (s.HitTrack != null) {
				int k0 = Mathf.Clamp(Slot, 0, s.HitTrack.Length - 1);
				path = s.HitTrack[k0];
				for (int k = 0; string.IsNullOrEmpty(path) && k < s.HitTrack.Length; k++) path = s.HitTrack[k];
			}
			if (string.IsNullOrEmpty(path)) return;
			try {
				shot = new AudioDecoder(path);
			} catch (Exception e) {
				Debug.LogWarning("preview hit track: " + e.Message);
				shot = null;
				return;
			}
			if (shot.Info.Rate != rate || shot.Info.Channels <= 0) { shot.Dispose(); shot = null; return; }
			shotChannels = shot.Info.Channels;
			shot.Seek(f0);
			shotBuf = new float[(rate / 4) * shotChannels];
		}

		/// <summary>Add the hit track's next `frames` frames into buf (a mono track to every channel, a stereo
		/// one to a mono BGM as their mean).</summary>
		void MixShot(int frames)
		{
			int got = shot.Read(shotBuf, frames);
			for (int f = 0; f < got; f++)
				for (int c = 0; c < channels; c++) {
					float v = shotChannels == channels ? shotBuf[f * shotChannels + c]
					        : shotChannels == 1 ? shotBuf[f]
					        : 0.5f * (shotBuf[f * shotChannels] + shotBuf[f * shotChannels + 1]);
					buf[f * channels + c] += v * ShotGain;
				}
		}

		void Release()
		{
			src.Stop();
			src.clip = null;
			if (clip != null) UnityEngine.Object.Destroy(clip);
			clip = null;
			if (dec != null) { dec.Dispose(); dec = null; }
			if (shot != null) { shot.Dispose(); shot = null; }
			playing = null;
		}

		public void Dispose() { Release(); }
	}
}
