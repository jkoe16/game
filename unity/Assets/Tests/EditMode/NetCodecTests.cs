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
            var e = new SnapshotEntry
            {
                Id = 7, Pos = new Vector3(1.5f, -2f, 3.25f), Vel = new Vector3(6.5f, 0f, -1f), Yaw = 90f, Air = 0.05f,
                Stun = 0.2f, Boost = 1f, JumpBoost = 2f, Shield = 3f, Dive = -0.25f, Flags = SnapshotEntry.FlagGrounded, Mover = -1, Ack = 1234, AckTick = 5678,
            };
            byte[] bytes = SnapshotCodec.Encode(99, new List<SnapshotEntry> { e, e });
            Assert.AreEqual(SnapshotCodec.HeaderBytes + 2 * SnapshotCodec.MaxBytesPerPlayer, bytes.Length, "모든 값이 있으면 가장 큰 항목");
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
            Assert.AreEqual(SnapshotCodec.HeaderBytes + SnapshotCodec.MinBytesPerPlayer + (SnapshotCodec.MinBytesPerPlayer + 12 + 4 + 8), bytes.Length);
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
            byte[] badMask = (byte[])ok.Clone();
            badMask[SnapshotCodec.HeaderBytes + 4] = 0x80;
            Assert.IsFalse(SnapshotCodec.Decode(badMask, out _, list), "모르는 표시");
            byte[] moreCount = (byte[])ok.Clone();
            moreCount[5] = 2;
            Assert.IsFalse(SnapshotCodec.Decode(moreCount, out _, list), "개수보다 짧음");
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
