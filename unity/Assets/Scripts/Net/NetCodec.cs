using System;
using System.Collections.Generic;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Net
{
    /// <summary>
    /// 입력 패킷 (Godot InputCodec 이식, 앞에 메시지 종류 1바이트).
    /// 형식: [MsgInput:u8][count:u8] + count * [seq:u32, move_x:s8, move_z:s8, flags:u8]  (리틀 엔디언)
    /// Decode는 형식이 조금이라도 어긋나면 null (서버는 위반으로 기록).
    /// </summary>
    public static class InputCodec
    {
        public const int BytesPerInput = 7;
        public const int MaxInputsPerPacket = 16;

        public static byte[] Encode(IReadOnlyList<PlayerInputFrame> inputs, int start, int count)
        {
            var buf = new byte[2 + count * BytesPerInput];
            buf[0] = NetConfig.MsgInput;
            buf[1] = (byte)count;
            int o = 2;
            for (int i = 0; i < count; i++)
            {
                PlayerInputFrame inp = inputs[start + i];
                PutU32(buf, o, (uint)inp.Seq);
                buf[o + 4] = (byte)(sbyte)inp.MoveX;
                buf[o + 5] = (byte)(sbyte)inp.MoveZ;
                buf[o + 6] = (byte)inp.GetFlags();
                o += BytesPerInput;
            }
            return buf;
        }

        public static List<PlayerInputFrame> Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 2 || bytes[0] != NetConfig.MsgInput) return null;
            int count = bytes[1];
            if (count < 1 || count > MaxInputsPerPacket) return null;
            if (bytes.Length != 2 + count * BytesPerInput) return null;
            var outList = new List<PlayerInputFrame>(count);
            int o = 2;
            for (int i = 0; i < count; i++)
            {
                int flags = bytes[o + 6];
                if ((flags & ~PlayerInputFrame.ValidFlags) != 0) return null;
                outList.Add(new PlayerInputFrame
                {
                    Seq = (int)Math.Min(GetU32(bytes, o), int.MaxValue),
                    MoveX = Mathf.Clamp((sbyte)bytes[o + 4], -PlayerInputFrame.Quant, PlayerInputFrame.Quant),
                    MoveZ = Mathf.Clamp((sbyte)bytes[o + 5], -PlayerInputFrame.Quant, PlayerInputFrame.Quant),
                    Jump = (flags & PlayerInputFrame.FlagJump) != 0,
                    Interact = (flags & PlayerInputFrame.FlagInteract) != 0,
                    Use = (flags & PlayerInputFrame.FlagUse) != 0,
                });
                o += BytesPerInput;
            }
            outList.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            return outList;
        }

        internal static void PutU32(byte[] b, int o, uint v)
        {
            b[o] = (byte)v;
            b[o + 1] = (byte)(v >> 8);
            b[o + 2] = (byte)(v >> 16);
            b[o + 3] = (byte)(v >> 24);
        }

        internal static uint GetU32(byte[] b, int o)
        {
            return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        }
    }

    /// <summary>스냅샷 속 플레이어 한 명의 상태</summary>
    public struct SnapshotEntry
    {
        public const byte FlagGrounded = 1;
        public const byte FlagFrozen = 2;
        public const byte FlagOut = 4;

        public int Id;
        public Vector3 Pos;
        public Vector3 Vel;
        public float Yaw;
        public float Air;
        public float Stun;
        public float Boost;
        public float JumpBoost;
        public float Shield;
        public byte Flags;
        public sbyte Mover;
        public int Ack;
        public int AckTick;
        /// <summary>디코딩할 때 채움 (스냅샷 틱)</summary>
        public int Tick;
    }

    /// <summary>
    /// 서버 상태 스냅샷 (Godot SnapshotCodec 이식, 앞에 메시지 종류 1바이트).
    /// 형식: [MsgSnapshot:u8][tick:u32][count:u8] + count * 62바이트
    /// </summary>
    public static class SnapshotCodec
    {
        public const int HeaderBytes = 6;
        public const int BytesPerPlayer = 62;
        public const int MaxPlayersPerSnapshot = 64;

        public static byte[] Encode(int tick, IReadOnlyList<SnapshotEntry> entries)
        {
            var b = new byte[HeaderBytes + entries.Count * BytesPerPlayer];
            b[0] = NetConfig.MsgSnapshot;
            InputCodec.PutU32(b, 1, (uint)tick);
            b[5] = (byte)entries.Count;
            int o = HeaderBytes;
            foreach (SnapshotEntry e in entries)
            {
                InputCodec.PutU32(b, o, (uint)e.Id); o += 4;
                o = PutVec(b, o, e.Pos);
                o = PutVec(b, o, e.Vel);
                o = PutF(b, o, e.Yaw);
                o = PutF(b, o, e.Air);
                o = PutF(b, o, e.Stun);
                o = PutF(b, o, e.Boost);
                o = PutF(b, o, e.JumpBoost);
                o = PutF(b, o, e.Shield);
                b[o++] = e.Flags;
                b[o++] = (byte)e.Mover;
                InputCodec.PutU32(b, o, (uint)e.Ack); o += 4;
                InputCodec.PutU32(b, o, (uint)e.AckTick); o += 4;
            }
            return b;
        }

        /// <summary>실패 시 false</summary>
        public static bool Decode(byte[] b, out int tick, List<SnapshotEntry> players)
        {
            tick = 0;
            players.Clear();
            if (b == null || b.Length < HeaderBytes || b[0] != NetConfig.MsgSnapshot) return false;
            tick = (int)InputCodec.GetU32(b, 1);
            int count = b[5];
            if (count > MaxPlayersPerSnapshot || b.Length != HeaderBytes + count * BytesPerPlayer) return false;
            int o = HeaderBytes;
            for (int i = 0; i < count; i++)
            {
                var e = new SnapshotEntry();
                e.Id = (int)InputCodec.GetU32(b, o); o += 4;
                e.Pos = GetVec(b, ref o);
                e.Vel = GetVec(b, ref o);
                e.Yaw = GetF(b, ref o);
                e.Air = GetF(b, ref o);
                e.Stun = GetF(b, ref o);
                e.Boost = GetF(b, ref o);
                e.JumpBoost = GetF(b, ref o);
                e.Shield = GetF(b, ref o);
                e.Flags = b[o++];
                e.Mover = (sbyte)b[o++];
                e.Ack = (int)InputCodec.GetU32(b, o); o += 4;
                e.AckTick = (int)InputCodec.GetU32(b, o); o += 4;
                e.Tick = tick;
                players.Add(e);
            }
            return true;
        }

        static int PutF(byte[] b, int o, float v)
        {
            InputCodec.PutU32(b, o, (uint)BitConverter.SingleToInt32Bits(v));
            return o + 4;
        }

        static int PutVec(byte[] b, int o, Vector3 v)
        {
            o = PutF(b, o, v.x);
            o = PutF(b, o, v.y);
            return PutF(b, o, v.z);
        }

        static float GetF(byte[] b, ref int o)
        {
            float v = BitConverter.Int32BitsToSingle((int)InputCodec.GetU32(b, o));
            o += 4;
            return v;
        }

        static Vector3 GetVec(byte[] b, ref int o)
        {
            float x = GetF(b, ref o);
            float y = GetF(b, ref o);
            float z = GetF(b, ref o);
            return new Vector3(x, y, z);
        }
    }
}
