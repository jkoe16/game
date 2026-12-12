using System;
using System.Linq;
using NUnit.Framework;
using PartyWorld.Sound;

namespace PartyWorld.Tests
{
    /// <summary>코드로 만든 소리: 들리는지, 찢어지지 않는지(±1 이내), 반복·끝에서 '틱' 소리가 없는지</summary>
    public class SynthTests
    {
        [Test]
        public void EverySoundIsAudibleAndClean([Values] Sfx kind)
        {
            float[] d = Synth.Make(kind);
            float peak = d.Max(v => Math.Abs(v));
            Assert.Greater(peak, 0.02f, "들리는 크기");
            Assert.LessOrEqual(peak, 1f, "찢어지지 않음");
            Assert.Less(Math.Abs(d[d.Length - 1]), 0.01f, "끝이 부드러움");
            Assert.Less(d.Length / (float)Synth.Rate, 1.5f, "짧음");
        }

        [Test]
        public void MusicLoopsCleanly()
        {
            foreach (Synth.Song song in new[] { Synth.Plaza, Synth.Race })
            {
                Assert.AreEqual(song.Melody.Length, song.Chords.Length);
                Assert.IsTrue(song.Melody.All(b => b.Length == 8));
                var buf = new float[song.Length];
                foreach (int _ in Synth.Render(song, buf)) { }
                float peak = buf.Max(v => Math.Abs(v));
                Assert.Greater(peak, 0.2f);
                Assert.LessOrEqual(peak, 1f);
                Assert.Less(Math.Abs(buf[0] - buf[buf.Length - 1]), 0.05f, "처음과 끝이 이어짐");
            }
        }

        [Test]
        public void NoticeSounds()
        {
            Assert.IsNull(GameAudio.ForNotice("아직 열리지 않은 게임이에요"));
            Assert.IsNull(GameAudio.ForNotice("!완주! 2등"));
            Assert.AreEqual(Sfx.Coin, GameAudio.ForNotice("!+5점!"));
            Assert.AreEqual(Sfx.Checkpoint, GameAudio.ForNotice("!2바퀴째"));
            Assert.AreEqual(Sfx.Checkpoint, GameAudio.ForNotice("!1번 문 열림! 다음 방으로"));
            Assert.AreEqual(Sfx.Hit, GameAudio.ForNotice("!토끼의 번개에 맞았다!"));
            Assert.AreEqual(Sfx.Notice, GameAudio.ForNotice("!보너스 타임! 이제부터 점수 2배"));
        }
    }
}
