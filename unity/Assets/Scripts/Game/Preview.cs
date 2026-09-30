// Preview.cs -- the chosen song's preview in SELECT MUSIC and SELECT MODE, as
// the arcade plays it: the song list's preview window (start / end ms; 20 s
// from 30 % in when a song has none), looped with fades at both ends.  A
// choice has to settle for a moment before its audio is read, so scrolling
// through the list stays smooth; the window is decoded a quarter second at
// a time (Opus seeks by packet in the core), well ahead of the playback.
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
		AudioDecoder dec;
		AudioClip clip;
		int rate, channels, total, decoded;
		float[] buf;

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
				if (got * channels == buf.Length) {
					clip.SetData(buf, decoded);
				} else {
					float[] exact = new float[got * channels];
					Array.Copy(buf, exact, exact.Length);
					clip.SetData(exact, decoded);
				}
				decoded += got;
			}
			if (decoded >= total) { dec.Dispose(); dec = null; }
		}

		void Release()
		{
			src.Stop();
			src.clip = null;
			if (clip != null) UnityEngine.Object.Destroy(clip);
			clip = null;
			if (dec != null) { dec.Dispose(); dec = null; }
			playing = null;
		}

		public void Dispose() { Release(); }
	}
}
