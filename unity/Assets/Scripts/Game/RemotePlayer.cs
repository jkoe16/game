using System.Collections.Generic;
using PartyWorld.Net;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 원격 플레이어 보간 (Godot RemoteInterpolator 이식): 서버 스냅샷을 쌓아 두고 조금 과거 시점(PlaybackClock: 100~300ms)을
    /// 두 스냅샷 사이에서 보간해 그린다. 원격 플레이어는 물리 시뮬레이션을 하지 않는다 (충돌 없음).
    /// </summary>
    public class RemotePlayer : MonoBehaviour
    {
        const int MaxBuffer = 40;
        const float TeleportDistance = 5f;

        public int PeerId;
        public string Nickname;
        public int Level;
        public int Title;
        /// <summary>몸 색 번호 (Appearance.BodyColors)</summary>
        public int Color;
        public PlayerVisual Visual;
        public GameClient Client;
        public Vector3 LastPosition { get; private set; }

        readonly List<SnapshotEntry> _buffer = new List<SnapshotEntry>();

        public void Push(SnapshotEntry e)
        {
            if (_buffer.Count == 0 || e.Tick > _buffer[_buffer.Count - 1].Tick)
            {
                _buffer.Add(e);
                if (_buffer.Count > MaxBuffer) _buffer.RemoveAt(0);
            }
        }

        void Update()
        {
            if (_buffer.Count == 0 || Client == null) return;
            float rt = Client.RenderTick;
            while (_buffer.Count > 2 && _buffer[1].Tick <= rt) _buffer.RemoveAt(0);

            SnapshotEntry a = _buffer[0];
            SnapshotEntry b = _buffer.Count > 1 ? _buffer[1] : a;
            float t = 0f;
            int span = b.Tick - a.Tick;
            if (span > 0) t = Mathf.Clamp01((rt - a.Tick) / span);
            if (Vector3.Distance(a.Pos, b.Pos) > TeleportDistance) t = 1f; // 리스폰 등 순간이동은 보간하지 않음
            LastPosition = Vector3.Lerp(a.Pos, b.Pos, t);
            if (Visual == null) return; // 봇 클라이언트는 모습이 없다
            Visual.TargetPosition = LastPosition;
            Visual.TargetYaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
            Visual.TargetVelocity = Vector3.Lerp(a.Vel, b.Vel, t);
            Visual.TargetStun = t < 0.5f ? a.Stun : b.Stun;
            Visual.TargetDive = t < 0.5f ? a.Dive : b.Dive;
            Visual.TargetGrounded = ((t < 0.5f ? a.Flags : b.Flags) & SnapshotEntry.FlagGrounded) != 0;
        }

        void OnDestroy()
        {
            if (Visual != null) Destroy(Visual.gameObject);
        }
    }
}
