using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Modes;
using UnityEngine;

namespace PartyWorld.Tests
{
    /// <summary>결과 화면 하이라이트: 누가 가장 멀리 날았나, 가장 많이 넘어졌나, 다이브 왕은 누구인가</summary>
    public class RoundHighlightsTests
    {
        static readonly Dictionary<int, string> Names = new Dictionary<int, string> { { 1, "토끼" }, { 2, "곰" }, { 3, "여우" } };

        static string Name(int id) => Names[id];

        /// <summary>id 가 from 에서 넘어져 날아가다 to 에 떨어진다</summary>
        static void Fly(RoundHighlights h, int id, Vector3 from, Vector3 to)
        {
            h.Track(id, from, false, true, 0f);
            for (int i = 1; i <= 10; i++) h.Track(id, Vector3.Lerp(from, to, i / 10f) + Vector3.up, true, false, 0f);
            h.Track(id, to, true, true, 0f);
            h.Track(id, to, false, true, 0f);
        }

        static void Dive(RoundHighlights h, int id)
        {
            h.Track(id, Vector3.zero, false, true, 0f);
            h.Track(id, Vector3.zero, false, false, 1.4f);
            h.Track(id, Vector3.zero, false, true, -0.5f);
            h.Track(id, Vector3.zero, false, true, 0f);
        }

        [Test]
        public void FarthestFlightGoesFromTheKnockToTheLanding()
        {
            var h = new RoundHighlights();
            Fly(h, 1, Vector3.zero, new Vector3(4f, 0f, 0f));
            Fly(h, 2, new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 7.5f));
            Fly(h, 1, Vector3.zero, new Vector3(0f, 0f, 3f));
            List<string> lines = h.Build(Name);
            CollectionAssert.Contains(lines, "가장 멀리 날아간 사람: 곰 (7.5m)");
        }

        [Test]
        public void MostKnockdownsAndDiveKing()
        {
            var h = new RoundHighlights();
            for (int i = 0; i < 3; i++) Fly(h, 3, Vector3.zero, Vector3.right);
            Fly(h, 1, Vector3.zero, Vector3.right);
            for (int i = 0; i < 4; i++) Dive(h, 1);
            Dive(h, 2);
            List<string> lines = h.Build(Name);
            CollectionAssert.Contains(lines, "가장 많이 넘어진 사람: 여우 (3번)");
            CollectionAssert.Contains(lines, "다이브 왕: 토끼 (4번)");
        }

        [Test]
        public void SmallMomentsAndRespawnsAreNotHighlights()
        {
            var h = new RoundHighlights();
            Fly(h, 1, Vector3.zero, new Vector3(1.5f, 0f, 0f)); // 짧게 날았다, 한 번 넘어졌다
            Dive(h, 2);
            Dive(h, 2); // 다이브 두 번
            // 떨어져서 체크포인트로 순간이동: 날아간 거리로 치지 않는다
            h.Track(3, Vector3.zero, true, false, 0f);
            h.Track(3, new Vector3(0f, 0f, 80f), true, true, 0f);
            CollectionAssert.IsEmpty(h.Build(Name), "보여 줄 만한 일이 없으면 하이라이트도 없다");
        }

        [Test]
        public void ResetStartsANewRound()
        {
            var h = new RoundHighlights();
            Fly(h, 2, Vector3.zero, new Vector3(6f, 0f, 0f));
            Assert.IsNotEmpty(h.Build(Name));
            h.Reset();
            CollectionAssert.IsEmpty(h.Build(Name));
        }
    }
}
