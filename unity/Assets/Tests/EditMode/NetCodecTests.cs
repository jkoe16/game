using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Net;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Tests
{
    /// <summary>입력·스냅샷·제어 메시지 형식과 서버 입력 검사</summary>
    public class NetCodecTests
    {
        [Test]
        public void InputRoundTripKeepsValuesAndSortsBySeq()
        {
            var inputs = new List<PlayerInputFrame>
            {
                new PlayerInputFrame { Seq = 11, MoveX = -127, MoveZ = 64, Jump = true, Dive = true },
                new PlayerInputFrame { Seq = 10, MoveX = 5, MoveZ = -3, Interact = true },
            };
            List<PlayerInputFrame> back = InputCodec.Decode(InputCodec.Encode(inputs, 0, 2));
            Assert.IsNotNull(back);
            Assert.AreEqual(2, back.Count);
            Assert.AreEqual(10, back[0].Seq);
            Assert.AreEqual(5, back[0].MoveX);
            Assert.AreEqual(-3, back[0].MoveZ);
            Assert.IsTrue(back[0].Interact);
            Assert.AreEqual(11, back[1].Seq);
            Assert.AreEqual(-127, back[1].MoveX);
            Assert.IsTrue(back[1].Jump);
            Assert.IsTrue(back[1].Dive, "다이브 입력도 간다");
            Assert.IsFalse(back[0].Dive);
        }

        [Test]
        public void MalformedInputIsRejected()
        {
            var one = new List<PlayerInputFrame> { new PlayerInputFrame { Seq = 1 } };
            byte[] ok = InputCodec.Encode(one, 0, 1);
            Assert.IsNull(InputCodec.Decode(new byte[] { NetConfig.MsgInput }), "너무 짧음");
            byte[] longer = new byte[ok.Length + 1];
            ok.CopyTo(longer, 0);
            Assert.IsNull(InputCodec.Decode(longer), "길이 불일치");
            byte[] badFlags = (byte[])ok.Clone();
            badFlags[badFlags.Length - 1] = 0x80;
            Assert.IsNull(InputCodec.Decode(badFlags), "모르는 플래그");
            byte[] tooMany = (byte[])ok.Clone();
            tooMany[1] = 17;
            Assert.IsNull(InputCodec.Decode(tooMany), "16개 초과");
        }

        [Test]
        public void SnapshotRoundTrip()
        {
            // 1/256 m 격자 위의 값은 16비트로도 정확히 돌아온다
            var e = new SnapshotEntry
            {
                Id = 7, Pos = new Vector3(1.5f, -2f, 3.25f), Vel = new Vector3(6.5f, 0f, -1f), Yaw = 90f, Air = 0.05f,
                Stun = 0.2f, Boost = 1f, JumpBoost = 2f, Shield = 3f, Dive = -0.25f, Flags = SnapshotEntry.FlagGrounded, Mover = -1, Ack = 1234, AckTick = 5678,
            };
            byte[] bytes = SnapshotCodec.Encode(99, new List<SnapshotEntry> { e, e });
            Assert.AreEqual(SnapshotCodec.HeaderBytes + 2 * (SnapshotCodec.MaxBytesPerPlayer - 12), bytes.Length, "모든 값이 있는 16비트 항목");
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(bytes, out int tick, list));
            Assert.AreEqual(99, tick);
            Assert.AreEqual(2, list.Count);
            SnapshotEntry b = list[0];
            Assert.AreEqual(7, b.Id);
            Assert.AreEqual(e.Pos, b.Pos);
            Assert.AreEqual(e.Vel, b.Vel);
            Assert.AreEqual(e.Yaw, b.Yaw);
            Assert.AreEqual(e.Air, b.Air);
            Assert.AreEqual(e.Stun, b.Stun);
            Assert.AreEqual(e.Boost, b.Boost);
            Assert.AreEqual(e.JumpBoost, b.JumpBoost);
            Assert.AreEqual(e.Shield, b.Shield);
            Assert.AreEqual(e.Dive, b.Dive, "다이브 상태도 간다");
            Assert.AreEqual(e.Flags, b.Flags);
            Assert.AreEqual(-1, b.Mover);
            Assert.AreEqual(1234, b.Ack);
            Assert.AreEqual(5678, b.AckTick);
            Assert.AreEqual(99, b.Tick);
            Assert.IsFalse(SnapshotCodec.Decode(new byte[] { NetConfig.MsgSnapshot, 0, 0 }, out _, list));
        }

        [Test]
        public void SnapshotLeavesOutZeroValuesWithoutLosingAnything()
        {
            // 가만히 선 봇 (속도·타이머·입력 확인 번호 모두 0) + 몇 가지만 있는 사람
            var still = new SnapshotEntry { Id = 900001, Pos = new Vector3(3f, 0.5f, -2f), Yaw = 45f, Flags = SnapshotEntry.FlagGrounded, Mover = -1 };
            var some = new SnapshotEntry { Id = 9, Pos = new Vector3(1f, 2f, 3f), Vel = new Vector3(0f, -3f, 0f), Shield = 2.5f, Ack = 40, AckTick = 0 };
            byte[] bytes = SnapshotCodec.Encode(5, new List<SnapshotEntry> { still, some });
            Assert.AreEqual(SnapshotCodec.HeaderBytes + SnapshotCodec.MinBytesPerPlayer + (SnapshotCodec.MinBytesPerPlayer + 6 + 4 + 8), bytes.Length);
            Assert.AreEqual(15, SnapshotCodec.MinBytesPerPlayer, "가만히 선 봇 15바이트 (프로토콜 102 는 23)");
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(bytes, out _, list));
            Assert.AreEqual(still.Pos, list[0].Pos);
            Assert.AreEqual(Vector3.zero, list[0].Vel);
            Assert.AreEqual(0f, list[0].Shield);
            Assert.AreEqual(0, list[0].Ack);
            Assert.AreEqual(-1, list[0].Mover);
            Assert.AreEqual(some.Vel, list[1].Vel);
            Assert.AreEqual(2.5f, list[1].Shield);
            Assert.AreEqual(0f, list[1].Boost);
            Assert.AreEqual(40, list[1].Ack);
            Assert.AreEqual(0, list[1].AckTick);
        }

        [Test]
        public void MalformedSnapshotIsRejected()
        {
            var e = new SnapshotEntry { Id = 3, Pos = Vector3.one, Vel = Vector3.one, Ack = 1, AckTick = 2 };
            byte[] ok = SnapshotCodec.Encode(1, new List<SnapshotEntry> { e });
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(ok, out _, list));
            byte[] cut = new byte[ok.Length - 1];
            System.Array.Copy(ok, cut, cut.Length);
            Assert.IsFalse(SnapshotCodec.Decode(cut, out _, list), "잘림");
            byte[] longer = new byte[ok.Length + 1];
            ok.CopyTo(longer, 0);
            Assert.IsFalse(SnapshotCodec.Decode(longer, out _, list), "뒤에 남는 바이트");
            byte[] badFlags = (byte[])ok.Clone();
            badFlags[SnapshotCodec.HeaderBytes + 5] |= 0x40;
            Assert.IsFalse(SnapshotCodec.Decode(badFlags, out _, list), "모르는 상태 비트");
            byte[] fakeExact = (byte[])ok.Clone();
            fakeExact[SnapshotCodec.HeaderBytes + 5] |= SnapshotEntry.FlagExact;
            Assert.IsFalse(SnapshotCodec.Decode(fakeExact, out _, list), "float 표시인데 길이가 16비트 항목");
            byte[] moreCount = (byte[])ok.Clone();
            moreCount[5] = 2;
            Assert.IsFalse(SnapshotCodec.Decode(moreCount, out _, list), "개수보다 짧음");
        }

        [Test]
        public void SnapshotQuantizesWithinTwoMillimetres()
        {
            var rnd = new System.Random(3);
            var entries = new List<SnapshotEntry>();
            for (int i = 0; i < 64; i++)
            {
                Vector3 R(float r) => new Vector3((float)(rnd.NextDouble() * 2 - 1) * r, (float)(rnd.NextDouble() * 2 - 1) * r, (float)(rnd.NextDouble() * 2 - 1) * r);
                entries.Add(new SnapshotEntry { Id = i, Pos = R(120f), Vel = R(40f), Yaw = (float)(rnd.NextDouble() * 720 - 360), Ack = i + 1 });
            }
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(SnapshotCodec.Encode(1, entries), out _, list));
            for (int i = 0; i < entries.Count; i++)
            {
                SnapshotEntry a = entries[i], b = list[i];
                Assert.AreEqual(0, b.Flags & SnapshotEntry.FlagExact, "게임 코드에는 코덱 표시가 보이지 않는다");
                for (int k = 0; k < 3; k++)
                {
                    Assert.AreEqual(a.Pos[k], b.Pos[k], SnapshotCodec.QuantStep * 0.5f + 1e-5f, "위치 오차 ≤ 1/512 m");
                    Assert.AreEqual(a.Vel[k], b.Vel[k], SnapshotCodec.QuantStep * 0.5f + 1e-5f, "속도 오차");
                    Assert.AreEqual(SnapshotCodec.Quantize(a.Pos[k]), b.Pos[k], 1e-6f, "Quantize 가 받는 값을 미리 알려 준다");
                }
                Assert.AreEqual(0f, Mathf.DeltaAngle(a.Yaw, b.Yaw), 0.01f, "방향 (0~360 으로 접혀도 같은 방향)");
                Assert.AreEqual(a.Ack, b.Ack);
            }
        }

        static List<SnapshotEntry> Unpack(byte[] bytes, int wantTick)
        {
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(bytes, out int tick, list));
            Assert.AreEqual(wantTick, tick);
            return list;
        }

        [Test]
        public void PackerSendsAckOnlyToItsOwner()
        {
            var a = new SnapshotEntry { Id = 1, Pos = new Vector3(1f, 0f, 0f), Vel = Vector3.right, Ack = 10, AckTick = 20 };
            var b = new SnapshotEntry { Id = 2, Pos = new Vector3(2f, 0f, 0f), Shield = 1.5f, Ack = 30, AckTick = 40 };
            var all = new List<SnapshotEntry> { a, b };
            var packer = new SnapshotPacker();
            packer.Begin(7, all);
            byte[] bytes = packer.For(2, false);
            Assert.AreEqual(SnapshotCodec.Encode(7, all).Length - 8, bytes.Length, "남의 ack 8바이트가 빠진다");
            List<SnapshotEntry> got = Unpack(bytes, 7);
            Assert.AreEqual(2, got.Count);
            Assert.AreEqual(0, got[0].Ack);
            Assert.AreEqual(0, got[0].AckTick);
            Assert.AreEqual(a.Pos, got[0].Pos);
            Assert.AreEqual(a.Vel, got[0].Vel);
            Assert.AreEqual(30, got[1].Ack);
            Assert.AreEqual(40, got[1].AckTick);
            Assert.AreEqual(1.5f, got[1].Shield);
        }

        [Test]
        public void PackerThinsOnlyFarPlayers()
        {
            float far = NetConfig.FarPlayerDistance + 1f;
            var all = new List<SnapshotEntry>
            {
                new SnapshotEntry { Id = 1, Ack = 5, AckTick = 6 },
                new SnapshotEntry { Id = 2, Pos = new Vector3(NetConfig.FarPlayerDistance - 1f, 0f, 0f) },
                new SnapshotEntry { Id = 3, Pos = new Vector3(far, 0f, 0f) },
                new SnapshotEntry { Id = 4, Pos = new Vector3(0f, 0f, far) },
            };
            var packer = new SnapshotPacker();
            var seen = new Dictionary<int, List<int>> { { 1, new List<int>() }, { 2, new List<int>() }, { 3, new List<int>() }, { 4, new List<int>() } };
            for (int n = 0; n < 10; n++)
            {
                packer.Begin(100 + n, all);
                foreach (SnapshotEntry e in Unpack(packer.For(1, true), 100 + n)) seen[e.Id].Add(n);
                Assert.AreEqual(4, Unpack(packer.For(1, false), 100 + n).Count, "한산한 방에서는 모두 싣는다");
                Assert.AreEqual(4, Unpack(packer.For(999, true), 100 + n).Count, "내 위치를 모르면 모두 싣는다");
            }
            Assert.AreEqual(10, seen[1].Count, "나는 늘 실린다");
            Assert.AreEqual(10, seen[2].Count, "가까운 사람은 늘 실린다");
            foreach (int id in new[] { 3, 4 })
            {
                Assert.AreEqual(5, seen[id].Count, "먼 사람은 절반만");
                for (int k = 1; k < seen[id].Count; k++) Assert.AreEqual(2, seen[id][k] - seen[id][k - 1], "간격이 고르다");
            }
            Assert.AreNotEqual(seen[3][0], seen[4][0], "먼 사람끼리 엇갈려 실린다");
        }

        [Test]
        public void FarPlayersStillArriveWithinInterpolationDelay()
        {
            Assert.LessOrEqual(NetConfig.SnapshotEveryNTicksBusy * 2, NetConfig.InterpDelayTicks);
        }

        [Test]
        public void SnapshotFarValuesFallBackToFloat()
        {
            // 범위(±128 m, ±128 m/s) 밖이면 잘리지 않고 float 로 그대로 간다
            var far = new SnapshotEntry { Id = 1, Pos = new Vector3(200.123f, -3f, 0.3333f), Vel = new Vector3(0f, -150.5f, 0f), Flags = SnapshotEntry.FlagOut };
            var near = new SnapshotEntry { Id = 2, Pos = new Vector3(1f, 2f, 3f) };
            byte[] bytes = SnapshotCodec.Encode(1, new List<SnapshotEntry> { far, near });
            Assert.AreEqual(SnapshotCodec.HeaderBytes + (SnapshotCodec.MinBytesPerPlayer + 6 + 12) + SnapshotCodec.MinBytesPerPlayer, bytes.Length);
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(bytes, out _, list));
            Assert.AreEqual(far.Pos, list[0].Pos, "먼 위치는 정확히");
            Assert.AreEqual(far.Vel, list[0].Vel);
            Assert.AreEqual(SnapshotEntry.FlagOut, list[0].Flags, "FlagExact 는 디코딩 뒤 지워진다");
            Assert.AreEqual(near.Pos, list[1].Pos);
            Assert.AreEqual(150.5f, SnapshotCodec.Quantize(150.5f), "범위 밖은 Quantize 도 그대로");
        }

        [Test]
        public void ControlMessageJson()
        {
            string json = new ControlMessage { t = "hello", protocol = NetConfig.ProtocolVersion, nickname = "토끼", token = "dev" }.ToJson();
            ControlMessage m = ControlMessage.FromJson(json);
            Assert.AreEqual("hello", m.t);
            Assert.AreEqual("토끼", m.nickname);
            Assert.IsNull(ControlMessage.FromJson("not json"));
            Assert.IsNull(ControlMessage.FromJson("{\"x\":1}"), "t 없음");
        }

        [Test]
        public void NicknameRules()
        {
            Assert.AreEqual("토끼_01", GameServer.SanitizeNickname("  토끼_01 "));
            Assert.AreEqual("", GameServer.SanitizeNickname("a"), "너무 짧음");
            Assert.AreEqual("", GameServer.SanitizeNickname("12345678901234567"), "너무 김");
            Assert.AreEqual("", GameServer.SanitizeNickname("<script>"), "허용 안 되는 글자");
            Assert.AreEqual("", GameServer.SanitizeNickname(null));
        }
    }
}
