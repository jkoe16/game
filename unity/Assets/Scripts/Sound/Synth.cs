using System;
using System.Collections.Generic;

namespace PartyWorld.Sound
{
    /// <summary>효과음 종류</summary>
    public enum Sfx { Click, Step, Jump, Spring, Land, Hit, Boost, Coin, Notice, Checkpoint, Plate, Tick, Go, Finish, Out, Win, Lose, Shove, Bam, Boom, Splash, Slip, Item, Jelly, Yelp, Splat }

    /// <summary>
    /// 소리 파일 없이 코드로 만드는 효과음·배경음악 (내려받을 용량이 늘지 않고 저작권 걱정이 없다).
    /// Unity와 상관없는 순수 계산이라 테스트에서 그대로 확인한다. 결과는 모노, -1~1.
    /// </summary>
    public static class Synth
    {
        public const int Rate = 22050;

        // ------------------------------------------------------------------ 효과음

        public static float[] Make(Sfx kind)
        {
            switch (kind)
            {
                case Sfx.Click: return Sweep(0.06f, 900f, 700f, 0.35f);
                case Sfx.Step: return Noise(0.05f, 0.18f, 0.25f);
                case Sfx.Jump: return Sweep(0.18f, 320f, 720f, 0.4f);
                case Sfx.Spring: return Sweep(0.35f, 260f, 1100f, 0.45f, 18f);
                case Sfx.Land: return Mix(Noise(0.1f, 0.35f, 0.12f), Sweep(0.1f, 150f, 80f, 0.45f));
                case Sfx.Hit: return Mix(Noise(0.22f, 0.5f, 0.35f), Sweep(0.3f, 420f, 90f, 0.5f));
                case Sfx.Boost: return Mix(Noise(0.4f, 0.22f, 0.5f), Sweep(0.4f, 300f, 900f, 0.28f));
                case Sfx.Coin: return Notes(0.07f, 0.35f, 88, 93);
                case Sfx.Notice: return Notes(0.09f, 0.3f, 79, 84);
                case Sfx.Checkpoint: return Notes(0.08f, 0.35f, 76, 79, 84);
                case Sfx.Plate: return Notes(0.05f, 0.3f, 72, 76);
                case Sfx.Tick: return Notes(0.12f, 0.45f, 76);
                case Sfx.Go: return Notes(0.1f, 0.45f, 84, 88, 91);
                case Sfx.Finish: return Notes(0.1f, 0.42f, 79, 84, 88, 91);
                case Sfx.Out: return Notes(0.16f, 0.4f, 67, 63, 60);
                case Sfx.Win: return Notes(0.13f, 0.42f, 72, 76, 79, 84, 79, 84, 88);
                case Sfx.Lose: return Notes(0.2f, 0.36f, 72, 71, 67);
                case Sfx.Shove: return Mix(Noise(0.16f, 0.4f, 0.6f), Sweep(0.16f, 240f, 520f, 0.25f));
                case Sfx.Bam: return Mix(Noise(0.3f, 0.6f, 0.2f), Sweep(0.34f, 260f, 45f, 0.85f)); // 묵직하게 퍽
                case Sfx.Boom: return Mix(Noise(0.9f, 0.7f, 0.12f), Sweep(0.8f, 160f, 28f, 0.9f));
                case Sfx.Splash: return Mix(Noise(0.45f, 0.55f, 0.45f), Sweep(0.25f, 700f, 180f, 0.4f));
                case Sfx.Slip: return Sweep(0.4f, 1100f, 260f, 0.45f, 14f); // 주르륵
                case Sfx.Item: return Notes(0.06f, 0.35f, 76, 81, 88);
                case Sfx.Jelly: return Mix(Noise(0.1f, 0.3f, 0.3f), Sweep(0.26f, 240f, 980f, 0.5f, 22f)); // 뽁
                case Sfx.Yelp: return Sweep(0.22f, 620f, 1350f, 0.42f, 26f); // 으앗 (떨리며 올라가는 비명)
                case Sfx.Splat: return Mix(Noise(0.2f, 0.55f, 0.15f), Sweep(0.18f, 190f, 60f, 0.6f)); // 철퍽
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        static float Freq(int midi) => 440f * (float)Math.Pow(2.0, (midi - 69) / 12.0);

        /// <summary>from → to Hz로 미끄러지는 소리. wobble = 떨림(Hz)</summary>
        static float[] Sweep(float sec, float from, float to, float vol, float wobble = 0f)
        {
            var b = new float[(int)(sec * Rate)];
            double phase = 0;
            for (int i = 0; i < b.Length; i++)
            {
                float u = i / (float)b.Length;
                float f = from + (to - from) * u;
                if (wobble > 0f) f *= 1f + 0.12f * (float)Math.Sin(2 * Math.PI * wobble * i / Rate);
                phase += 2 * Math.PI * f / Rate;
                b[i] = vol * Envelope(i, b.Length) * Tone(phase);
            }
            return b;
        }

        /// <summary>쉭 소리. bright: 0(둔탁) ~ 1(날카로움)</summary>
        static float[] Noise(float sec, float vol, float bright)
        {
            var b = new float[(int)(sec * Rate)];
            var rng = new Random(7);
            float low = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                low += ((float)rng.NextDouble() * 2f - 1f - low) * bright;
                b[i] = vol * Envelope(i, b.Length) * low;
            }
            return b;
        }

        /// <summary>음을 차례로 (마지막 음은 길게 울린다)</summary>
        static float[] Notes(float step, float vol, params int[] midi)
        {
            float tail = 0.3f;
            var b = new float[(int)((midi.Length * step + tail) * Rate)];
            for (int k = 0; k < midi.Length; k++) AddNote(b, (int)(k * step * Rate), midi[k], k == midi.Length - 1 ? step + tail : step + 0.1f, vol, false);
            return b;
        }

        static float[] Mix(float[] a, float[] b)
        {
            var r = new float[Math.Max(a.Length, b.Length)];
            for (int i = 0; i < r.Length; i++) r[i] = (i < a.Length ? a[i] : 0f) + (i < b.Length ? b[i] : 0f);
            return r;
        }

        /// <summary>짧게 켜지고 서서히 작아져 끝에서 정확히 0 (끝에서 '틱' 소리가 나지 않게)</summary>
        static float Envelope(int i, int n)
        {
            float attack = Math.Min(1f, i / (0.004f * Rate));
            float rest = 1f - i / (float)n;
            return attack * rest * rest;
        }

        /// <summary>둥근 장난감 악기 같은 음색</summary>
        static float Tone(double phase) => (float)(0.78 * Math.Sin(phase) + 0.16 * Math.Sin(2 * phase) + 0.06 * Math.Sin(3 * phase));

        static void AddNote(float[] buf, int start, int midi, float sec, float vol, bool wrap)
        {
            int n = (int)(sec * Rate);
            double inc = 2 * Math.PI * Freq(midi) / Rate;
            for (int i = 0; i < n; i++)
            {
                int at = start + i;
                if (at >= buf.Length)
                {
                    if (!wrap) return;
                    at %= buf.Length; // 끝에서 울리는 음은 처음으로 이어져 끊김 없이 반복된다
                }
                buf[at] += vol * Envelope(i, n) * Tone(inc * i);
            }
        }

        // ------------------------------------------------------------------ 배경음악

        /// <summary>한 마디 = 8분음표 8칸. 0 = 쉼. 숫자는 MIDI 음높이.</summary>
        public class Song
        {
            public float Bpm;
            public int[][] Chords;
            public int[][] Melody;
            public bool Drums;

            public int StepSamples => (int)(Rate * 30f / Bpm);
            public int Length => Melody.Length * 8 * StepSamples;
        }

        static readonly int[] C = { 60, 64, 67 }, Em = { 64, 67, 71 }, F = { 60, 65, 69 }, G = { 59, 62, 67 }, Am = { 60, 64, 69 }, D = { 62, 66, 69 };

        /// <summary>메뉴·광장: 느긋한 곡</summary>
        public static readonly Song Plaza = new Song
        {
            Bpm = 104f,
            Chords = new[] { C, Am, F, G, C, Em, F, G, Am, F, C, G, F, G, C, C },
            Melody = new[]
            {
                new[] { 76, 0, 79, 0, 84, 0, 79, 0 }, new[] { 81, 0, 0, 79, 76, 0, 0, 0 }, new[] { 77, 0, 81, 0, 79, 0, 77, 0 }, new[] { 76, 0, 74, 0, 0, 0, 71, 0 },
                new[] { 76, 0, 79, 0, 84, 0, 86, 0 }, new[] { 83, 0, 0, 79, 76, 0, 0, 0 }, new[] { 77, 0, 76, 0, 74, 0, 77, 0 }, new[] { 74, 0, 79, 0, 0, 0, 0, 0 },
                new[] { 84, 0, 83, 0, 81, 0, 76, 0 }, new[] { 81, 0, 0, 77, 72, 0, 0, 0 }, new[] { 79, 0, 76, 0, 72, 0, 76, 0 }, new[] { 74, 0, 0, 0, 79, 0, 0, 0 },
                new[] { 81, 0, 79, 0, 77, 0, 76, 0 }, new[] { 79, 0, 77, 0, 74, 0, 71, 0 }, new[] { 72, 0, 76, 0, 79, 0, 76, 0 }, new[] { 72, 0, 0, 0, 0, 0, 0, 0 },
            },
        };

        /// <summary>미니게임: 빠른 곡</summary>
        public static readonly Song Race = new Song
        {
            Bpm = 148f,
            Drums = true,
            Chords = new[] { Em, C, G, D, Em, C, G, D, C, D, Em, G, C, D, G, G },
            Melody = new[]
            {
                new[] { 76, 0, 79, 76, 0, 79, 83, 0 }, new[] { 84, 0, 83, 79, 0, 76, 79, 0 }, new[] { 74, 0, 79, 74, 0, 79, 83, 0 }, new[] { 81, 0, 78, 74, 0, 78, 81, 0 },
                new[] { 76, 79, 83, 0, 83, 79, 76, 0 }, new[] { 84, 83, 79, 0, 76, 0, 79, 0 }, new[] { 83, 0, 83, 81, 79, 0, 74, 0 }, new[] { 78, 0, 81, 0, 74, 0, 0, 0 },
                new[] { 76, 0, 76, 79, 0, 84, 0, 83 }, new[] { 81, 0, 78, 0, 74, 0, 78, 0 }, new[] { 79, 0, 79, 83, 0, 88, 0, 83 }, new[] { 86, 0, 83, 0, 79, 0, 0, 0 },
                new[] { 84, 0, 79, 84, 0, 79, 76, 0 }, new[] { 81, 0, 78, 81, 0, 86, 81, 0 }, new[] { 83, 79, 74, 79, 83, 0, 86, 0 }, new[] { 79, 0, 0, 0, 79, 0, 0, 0 },
            },
        };

        /// <summary>한 마디씩 만든다: 웹은 스레드가 없어서 한꺼번에 만들면 화면이 멈춘다</summary>
        public static IEnumerable<int> Render(Song song, float[] buf)
        {
            int step = song.StepSamples;
            float[] kick = Sweep(0.14f, 140f, 50f, 0.34f), hat = Noise(0.04f, 0.1f, 0.9f), snare = Noise(0.12f, 0.17f, 0.6f);
            for (int bar = 0; bar < song.Melody.Length; bar++)
            {
                int at = bar * 8 * step;
                int[] chord = song.Chords[bar];
                for (int i = 0; i < 8; i++)
                {
                    int t = at + i * step;
                    if (song.Melody[bar][i] > 0) AddNote(buf, t, song.Melody[bar][i], 0.55f, 0.2f, true);
                    AddNote(buf, t, chord[i % 3], 0.3f, 0.055f, true); // 분산 화음
                    if (i % 4 == 0) AddNote(buf, t, chord[0] - 24 + (chord[0] < 62 ? 12 : 0), 0.5f, 0.17f, true);
                    if (!song.Drums) continue;
                    Add(buf, hat, t);
                    if (i % 4 == 0) Add(buf, kick, t);
                    if (i % 4 == 2) Add(buf, snare, t);
                }
                yield return bar;
            }
            // 곡마다 크기가 다르지 않게 가장 큰 곳을 0.9로 맞춘다
            float peak = 0.001f;
            foreach (float v in buf) peak = Math.Max(peak, Math.Abs(v));
            for (int i = 0; i < buf.Length; i++) buf[i] *= 0.9f / peak;
        }

        static void Add(float[] buf, float[] src, int start)
        {
            for (int i = 0; i < src.Length; i++) buf[(start + i) % buf.Length] += src[i];
        }
    }
}
