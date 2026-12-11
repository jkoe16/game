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
                new PlayerInputFrame { Seq = 11, MoveX = -127, MoveZ = 64, Jump = true },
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
                Stun = 0.2f, Boost = 1f, JumpBoost = 2f, Shield = 3f, Flags = SnapshotEntry.FlagGrounded, Mover = -1, Ack = 1234, AckTick = 5678,
            };
            byte[] bytes = SnapshotCodec.Encode(99, new List<SnapshotEntry> { e, e });
            Assert.AreEqual(SnapshotCodec.HeaderBytes + 2 * SnapshotCodec.BytesPerPlayer, bytes.Length);
            var list = new List<SnapshotEntry>();
            Assert.IsTrue(SnapshotCodec.Decode(bytes, out int tick, list));
            Assert.AreEqual(99, tick);
            Assert.AreEqual(2, list.Count);
            SnapshotEntry b = list[0];
            Assert.AreEqual(7, b.Id);
            Assert.AreEqual(e.Pos, b.Pos);
            Assert.AreEqual(e.Vel, b.Vel);
            Assert.AreEqual(-1, b.Mover);
            Assert.AreEqual(1234, b.Ack);
            Assert.AreEqual(5678, b.AckTick);
            Assert.AreEqual(99, b.Tick);
            Assert.IsFalse(SnapshotCodec.Decode(new byte[] { NetConfig.MsgSnapshot, 0, 0 }, out _, list));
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
