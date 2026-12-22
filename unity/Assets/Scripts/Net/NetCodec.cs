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
                    Dive = (flags & PlayerInputFrame.FlagDive) != 0,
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
        /// <summary>코덱 전용: 위치·속도가 16비트 범위를 넘어 float 로 실렸다 (게임 코드는 쓰지 않는다)</summary>
        public const byte FlagExact = 128;
        public const byte KnownFlags = FlagGrounded | FlagFrozen | FlagOut;

        public int Id;
        public Vector3 Pos;
        public Vector3 Vel;
        public float Yaw;
        public float Air;
        public float Stun;
        public float Boost;
        public float JumpBoost;
        public float Shield;
        /// <summary>다이브: 양수 = 날아가는 중 남은 시간, 음수 = 엎어져서 일어나는 중</summary>
        public float Dive;
        public byte Flags;
        public sbyte Mover;
        public int Ack;
        public int AckTick;
        /// <summary>디코딩할 때 채움 (스냅샷 틱)</summary>
        public int Tick;
    }

    /// <summary>
    /// 서버 상태 스냅샷 (앞에 메시지 종류 1바이트). 0인 값은 싣지 않는다.
    /// 형식: [MsgSnapshot:u8][tick:u32][count:u8] + count × 항목
    /// 항목: [id:u32][mask:u8][flags:u8][mover:i8][pos][yaw:u16] + mask가 켠 것만 순서대로
    ///   [vel] [air] [stun] [boost] [jumpBoost] [shield] (각 f32) [ack:u32][ackTick:u32] [dive:f32]
    /// 위치·속도 (프로토콜 103): 보통 3×i16, 1/256 m 단위 (±128 m, 오차 2 mm 이하 — 보정 기준 5 cm 보다 훨씬 작다).
    ///   한 값이라도 범위를 넘으면 flags 에 FlagExact 를 켜고 3×f32 로 그대로 싣는다 (잘리지 않는다).
    /// 방향: u16 (360°/65536). 타이머는 대부분 0이라 빠지므로 f32 그대로.
    /// 가만히 선 봇 15바이트, 가만히 선 사람 23바이트, 걷는 사람 29~33바이트 (프로토콜 102: 23·31·43~47).
    /// </summary>
    public static class SnapshotCodec
    {
        public const int HeaderBytes = 6;
        /// <summary>위치·속도 16비트 단위 (1/256 m)</summary>
        public const float QuantStep = 1f / 256f;
        const float QuantScale = 256f;
        const float YawScale = 65536f / 360f;
        /// <summary>항목 하나의 최소 크기 (모든 선택 값이 0, 16비트 위치)</summary>
        public const int MinBytesPerPlayer = 4 + 1 + 6 + 2 + 2;
        /// <summary>항목 하나의 최대 크기 (모든 값이 실리고 위치·속도가 float)</summary>
        public const int MaxBytesPerPlayer = MinBytesPerPlayer + 6 + 12 + 6 * 4 + 8;
        public const int MaxPlayersPerSnapshot = 64;

        const byte HasVel = 1, HasAir = 2, HasStun = 4, HasBoost = 8, HasJumpBoost = 16, HasShield = 32, HasAck = 64, HasDive = 128;
        const byte KnownMask = 255;

        static byte MaskOf(in SnapshotEntry e)
        {
            byte m = 0;
            if (e.Vel != Vector3.zero) m |= HasVel;
            if (e.Air != 0f) m |= HasAir;
            if (e.Stun != 0f) m |= HasStun;
            if (e.Boost != 0f) m |= HasBoost;
            if (e.JumpBoost != 0f) m |= HasJumpBoost;
            if (e.Shield != 0f) m |= HasShield;
            if (e.Ack != 0 || e.AckTick != 0) m |= HasAck;
            if (e.Dive != 0f) m |= HasDive;
            return m;
        }

        static int SizeOf(byte m, bool exact)
        {
            int vec = exact ? 12 : 6;
            int n = MinBytesPerPlayer - 6 + vec;
            if ((m & HasVel) != 0) n += vec;
            for (byte bit = HasAir; bit <= HasShield; bit <<= 1)
            {
                if ((m & bit) != 0) n += 4;
            }
            if ((m & HasAck) != 0) n += 8;
            if ((m & HasDive) != 0) n += 4;
            return n;
        }

        /// <summary>16비트로 담을 수 있는 값인가 (반올림 후 ±32767)</summary>
        static bool Fits(float v) => !float.IsNaN(v) && Mathf.Abs(v) * QuantScale < 32767.4f;
        static bool Fits(Vector3 v) => Fits(v.x) && Fits(v.y) && Fits(v.z);
        static bool NeedsExact(in SnapshotEntry e) => !Fits(e.Pos) || !Fits(e.Vel);

        /// <summary>받는 쪽이 보게 될 값 (테스트·서버가 오차를 미리 알 때)</summary>
        public static float Quantize(float v) => Fits(v) ? Mathf.Round(v * QuantScale) / QuantScale : v;

        public static byte[] Encode(int tick, IReadOnlyList<SnapshotEntry> entries)
        {
            int size = HeaderBytes;
            for (int i = 0; i < entries.Count; i++)
            {
                SnapshotEntry se = entries[i];
                size += SizeOf(MaskOf(se), NeedsExact(se));
            }
            var b = new byte[size];
            b[0] = NetConfig.MsgSnapshot;
            InputCodec.PutU32(b, 1, (uint)tick);
            b[5] = (byte)entries.Count;
            int o = HeaderBytes;
            for (int i = 0; i < entries.Count; i++)
            {
                o = PutEntry(b, o, entries[i]);
            }
            return b;
        }

        /// <summary>항목 하나의 크기 (바이트)</summary>
        internal static int EntrySize(in SnapshotEntry e) => SizeOf(MaskOf(e), NeedsExact(e));

        /// <summary>항목 하나를 쓰고 다음 위치를 돌려준다</summary>
        internal static int PutEntry(byte[] b, int o, in SnapshotEntry e)
        {
            byte m = MaskOf(e);
            bool exact = NeedsExact(e);
            InputCodec.PutU32(b, o, (uint)e.Id); o += 4;
            b[o++] = m;
            b[o++] = (byte)((e.Flags & SnapshotEntry.KnownFlags) | (exact ? SnapshotEntry.FlagExact : 0));
            b[o++] = (byte)e.Mover;
            o = exact ? PutVec(b, o, e.Pos) : PutQVec(b, o, e.Pos);
            o = PutYaw(b, o, e.Yaw);
            if ((m & HasVel) != 0) o = exact ? PutVec(b, o, e.Vel) : PutQVec(b, o, e.Vel);
            if ((m & HasAir) != 0) o = PutF(b, o, e.Air);
            if ((m & HasStun) != 0) o = PutF(b, o, e.Stun);
            if ((m & HasBoost) != 0) o = PutF(b, o, e.Boost);
            if ((m & HasJumpBoost) != 0) o = PutF(b, o, e.JumpBoost);
            if ((m & HasShield) != 0) o = PutF(b, o, e.Shield);
            if ((m & HasAck) != 0)
            {
                InputCodec.PutU32(b, o, (uint)e.Ack); o += 4;
                InputCodec.PutU32(b, o, (uint)e.AckTick); o += 4;
            }
            if ((m & HasDive) != 0) o = PutF(b, o, e.Dive);
            return o;
        }

        /// <summary>실패 시 false (모르는 표시·길이 불일치)</summary>
        public static bool Decode(byte[] b, out int tick, List<SnapshotEntry> players)
        {
            tick = 0;
            players.Clear();
            if (b == null || b.Length < HeaderBytes || b[0] != NetConfig.MsgSnapshot) return false;
            tick = (int)InputCodec.GetU32(b, 1);
            int count = b[5];
            if (count > MaxPlayersPerSnapshot) return false;
            int o = HeaderBytes;
            for (int i = 0; i < count; i++)
            {
                if (o + MinBytesPerPlayer > b.Length) return false;
                byte m = b[o + 4];
                byte flags = b[o + 5];
                if ((m & ~KnownMask) != 0 || (flags & ~(SnapshotEntry.KnownFlags | SnapshotEntry.FlagExact)) != 0) return false;
                bool exact = (flags & SnapshotEntry.FlagExact) != 0;
                if (o + SizeOf(m, exact) > b.Length) return false;
                var e = new SnapshotEntry();
                e.Id = (int)InputCodec.GetU32(b, o); o += 6;
                e.Flags = (byte)(flags & SnapshotEntry.KnownFlags);
                e.Mover = (sbyte)b[o++];
                e.Pos = exact ? GetVec(b, ref o) : GetQVec(b, ref o);
                e.Yaw = GetYaw(b, ref o);
                if ((m & HasVel) != 0) e.Vel = exact ? GetVec(b, ref o) : GetQVec(b, ref o);
                if ((m & HasAir) != 0) e.Air = GetF(b, ref o);
                if ((m & HasStun) != 0) e.Stun = GetF(b, ref o);
                if ((m & HasBoost) != 0) e.Boost = GetF(b, ref o);
                if ((m & HasJumpBoost) != 0) e.JumpBoost = GetF(b, ref o);
                if ((m & HasShield) != 0) e.Shield = GetF(b, ref o);
                if ((m & HasAck) != 0)
                {
                    e.Ack = (int)InputCodec.GetU32(b, o); o += 4;
                    e.AckTick = (int)InputCodec.GetU32(b, o); o += 4;
                }
                if ((m & HasDive) != 0) e.Dive = GetF(b, ref o);
                e.Tick = tick;
                players.Add(e);
            }
            return o == b.Length;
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

        static int PutQ(byte[] b, int o, float v)
        {
            int q = Mathf.RoundToInt(v * QuantScale);
            b[o] = (byte)q;
            b[o + 1] = (byte)(q >> 8);
            return o + 2;
        }

        static int PutQVec(byte[] b, int o, Vector3 v)
        {
            o = PutQ(b, o, v.x);
            o = PutQ(b, o, v.y);
            return PutQ(b, o, v.z);
        }

        static float GetQ(byte[] b, ref int o)
        {
            short q = (short)(b[o] | (b[o + 1] << 8));
            o += 2;
            return q / QuantScale;
        }

        static Vector3 GetQVec(byte[] b, ref int o)
        {
            float x = GetQ(b, ref o);
            float y = GetQ(b, ref o);
            float z = GetQ(b, ref o);
            return new Vector3(x, y, z);
        }

        /// <summary>방향(도)을 0~360 으로 접어 u16 으로. 받는 쪽은 0~360 값을 받는다 (방향은 같다)</summary>
        static int PutYaw(byte[] b, int o, float deg)
        {
            float d = float.IsNaN(deg) || float.IsInfinity(deg) ? 0f : Mathf.Repeat(deg, 360f);
            int q = Mathf.RoundToInt(d * YawScale) & 0xFFFF;
            b[o] = (byte)q;
            b[o + 1] = (byte)(q >> 8);
            return o + 2;
        }

        static float GetYaw(byte[] b, ref int o)
        {
            int q = b[o] | (b[o + 1] << 8);
            o += 2;
            return q / YawScale;
        }
    }

    /// <summary>
    /// 받는 사람마다 다른 스냅샷을 싸게 만든다 (서버 전용, 형식은 SnapshotCodec 그대로라 프로토콜은 같다).
    /// - ack·ackTick(8바이트)은 본인 항목에만 싣는다. 남의 입력 확인 번호는 쓰는 곳이 없다.
    /// - 사람이 많은 방에서 먼 사람은 두 번에 한 번만 싣는다 (관심 영역).
    /// 남의 항목은 틱마다 한 번만 인코딩해 두고 사람마다 복사만 한다.
    /// </summary>
    public sealed class SnapshotPacker
    {
        readonly List<SnapshotEntry> _entries = new List<SnapshotEntry>();
        byte[] _shared = new byte[1024];
        readonly int[] _start = new int[SnapshotCodec.MaxPlayersPerSnapshot + 1];
        readonly bool[] _include = new bool[SnapshotCodec.MaxPlayersPerSnapshot];
        int _tick;
        int _round;

        /// <summary>이번 스냅샷의 모든 사람 상태를 준비한다. 스냅샷마다 한 번 부른다</summary>
        public void Begin(int tick, IReadOnlyList<SnapshotEntry> entries)
        {
            _tick = tick;
            _round++;
            _entries.Clear();
            int n = Mathf.Min(entries.Count, SnapshotCodec.MaxPlayersPerSnapshot);
            if (_shared.Length < n * SnapshotCodec.MaxBytesPerPlayer) _shared = new byte[n * SnapshotCodec.MaxBytesPerPlayer];
            int o = 0;
            for (int i = 0; i < n; i++)
            {
                SnapshotEntry e = entries[i];
                _entries.Add(e);
                e.Ack = 0;
                e.AckTick = 0;
                _start[i] = o;
                o = SnapshotCodec.PutEntry(_shared, o, e);
            }
            _start[n] = o;
        }

        /// <summary>먼 사람을 이번 스냅샷에 실을 차례인가. 사람마다 엇갈리게 해서 크기를 고르게 한다</summary>
        public static bool FarTurn(int round, int viewerId, int otherId) => ((round ^ viewerId ^ otherId) & 1) == 0;

        /// <summary>viewerId 가 받을 스냅샷. thinFar = 먼 사람을 두 번에 한 번만</summary>
        public byte[] For(int viewerId, bool thinFar)
        {
            int self = -1;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Id == viewerId) self = i;
            }
            const float farSq = NetConfig.FarPlayerDistance * NetConfig.FarPlayerDistance;
            int size = SnapshotCodec.HeaderBytes, count = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                bool far = thinFar && self >= 0 && i != self && (_entries[i].Pos - _entries[self].Pos).sqrMagnitude > farSq;
                _include[i] = !far || FarTurn(_round, viewerId, _entries[i].Id);
                if (!_include[i]) continue;
                count++;
                size += i == self ? SnapshotCodec.EntrySize(_entries[i]) : _start[i + 1] - _start[i];
            }
            var b = new byte[size];
            b[0] = NetConfig.MsgSnapshot;
            InputCodec.PutU32(b, 1, (uint)_tick);
            b[5] = (byte)count;
            int o = SnapshotCodec.HeaderBytes;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (!_include[i]) continue;
                if (i == self)
                {
                    o = SnapshotCodec.PutEntry(b, o, _entries[i]);
                    continue;
                }
                int len = _start[i + 1] - _start[i];
                Buffer.BlockCopy(_shared, _start[i], b, o, len);
                o += len;
            }
            return b;
        }
    }
}
