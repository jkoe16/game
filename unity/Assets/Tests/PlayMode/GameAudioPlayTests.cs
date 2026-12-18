using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Sound;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>내 캐릭터가 걷고, 뛰고, 부딪힐 때 맞는 효과음이 나는지 (오프라인 광장)</summary>
    public class GameAudioPlayTests
    {
        readonly List<Sfx> _played = new List<Sfx>();

        [SetUp]
        public void Listen() => GameAudio.Played += _played.Add;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameAudio.Played -= _played.Add;
            foreach (var go in Object.FindObjectsByType<GameObject>())
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        static IEnumerator Run(GameAudio audio, GameClient c, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
            {
                audio.Follow(c);
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator MovementMakesSounds()
        {
            Assert.Greater(GameAudio.SfxVolume, 0, "효과음이 켜져 있어야 확인할 수 있음");
            var audio = new GameObject("Audio").AddComponent<GameAudio>();
            var c = new GameObject("Offline").AddComponent<GameClient>();
            c.Offline = true;
            c.Nickname = "소리";
            c.OfflineModeId = "lobby";
            yield return Run(audio, c, 1.5f);
            _played.Clear();

            yield return Run(audio, c, 0.5f);
            CollectionAssert.IsEmpty(_played, "가만히 있으면 조용함");

            c.Controller.ExternalMove = Vector2.up;
            yield return Run(audio, c, 1f);
            c.Controller.ExternalMove = Vector2.zero;
            CollectionAssert.Contains(_played, Sfx.Step, "걸으면 발소리");
            CollectionAssert.DoesNotContain(_played, Sfx.Jump);

            _played.Clear();
            c.Controller.ExternalJump = true;
            yield return Run(audio, c, 1.3f);
            Assert.AreEqual(1, _played.FindAll(s => s == Sfx.Jump).Count, "한 번 뛰면 점프 소리 한 번: " + string.Join(",", _played));
            Assert.AreEqual(1, _played.FindAll(s => s == Sfx.Land).Count, "착지 소리 한 번");

            _played.Clear();
            c.LocalBody.Knock(new Vector3(3f, 7f, 0f), 0.7f);
            yield return Run(audio, c, 0.4f);
            CollectionAssert.AreEqual(new[] { Sfx.Hit, Sfx.Yelp }, _played, "맞으면 퍽 + 비명만 (점프 소리 아님)");
        }
    }
}
