using System.Collections.Generic;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 오프라인(서버 없음) 연습에서 게임 모드 규칙을 로컬로 실행한다 (Godot OfflineHost 이식).
    /// 모드가 서버에 부탁하는 일(IModeHost)을 내 캐릭터 한 명에 대해 흉내 낸다.
    /// 혼자 광장의 미니게임 문, "레이스 연습" 버튼이 이것으로 돌아간다. 틱 기준 = 로컬 컨트롤러의 seq.
    /// </summary>
    public class OfflineHost : MonoBehaviour, IModeHost
    {
        /// <summary>오프라인 연습용 짧은 대기 (혼자니까 바로 시작)</summary>
        static ModeConfig OfflineConfig() => new ModeConfig { MinPlayers = 1, WaitSec = 1f, CountdownSec = 3f, ResultsSec = 6f, Lobby = "lobby" };

        GameClient _client;
        GameMap _map;
        GameMode _mode;
        int _peerId;
        string _pendingTransfer = "";

        public GameMode Mode => _mode;

        public void Setup(GameClient client, GameMap map, string modeId)
        {
            _client = client;
            _map = map;
            _peerId = client.MyId;
            _mode = ModeRegistry.CreateMode(modeId);
            _mode.Setup(this, map, modeId == "lobby" ? null : OfflineConfig());
            if (_mode is LobbyMode lobby)
            {
                foreach (string id in ModeRegistry.Modes.Keys)
                    if (id != "lobby") lobby.Routes[id] = "offline:" + id;
            }
            Vector3 pos = _mode.OnPlayerJoined(_peerId, client.Nickname);
            if (client.LocalBody != null) client.LocalBody.Teleport(pos);
            if (client.Controller != null)
                client.Controller.FellHandler = () => _mode.OnFell(_peerId) ?? _mode.SpectatorPoint();
            Push();
        }

        void FixedUpdate()
        {
            if (_mode == null || _client.Controller == null || _client.LocalBody == null) return;
            int tick = _client.Controller.Seq;
            _map.RoundStartTick = _mode.RoundStartTick;
            _client.SetOfflineTick(tick);
            _mode.ServerTick(tick);
            _client.LocalBody.Frozen = _mode.IsFrozen(_peerId);
            if (_mode.Dirty || tick % 30 == 0) Push();
        }

        void Update()
        {
            // 옮겨 가기는 물리 단계 밖에서 (Godot 의 call_deferred 와 같은 이유)
            if (_pendingTransfer == "") return;
            string target = _pendingTransfer;
            _pendingTransfer = "";
            _client.RequestOfflineTransfer(target);
        }

        void Push()
        {
            _mode.Dirty = false;
            _client.ApplyModeState(_mode.PublicState());
        }

        // ------------------------------------------------------------------ 게임 모드가 쓰는 "서버" 일

        public Vector3 GetPlayerPos(int peerId) =>
            peerId == _peerId && _client.LocalBody != null ? _client.LocalBody.transform.position : Vector3.zero;

        public void TeleportPlayer(int peerId, Vector3 pos)
        {
            if (peerId == _peerId && _client.LocalBody != null) _client.LocalBody.Teleport(pos);
        }

        public void GiveItem(int peerId, string kind, float secs)
        {
            if (peerId != _peerId || _client.LocalBody == null) return;
            PlayerBody b = _client.LocalBody;
            switch (kind)
            {
                case "speed": b.BoostTime = Mathf.Max(b.BoostTime, secs); break;
                case "jump": b.JumpBoostTime = Mathf.Max(b.JumpBoostTime, secs); break;
                case "shield": b.ShieldTime = Mathf.Max(b.ShieldTime, secs); break;
            }
        }

        public void KnockPlayer(int peerId, Vector3 impulse, float stun)
        {
            if (peerId == _peerId && _client.LocalBody != null) _client.LocalBody.Knock(impulse, stun);
        }

        public void NotifyPlayer(int peerId, string text)
        {
            if (peerId == _peerId) _client.ShowNotice(text);
        }

        public void TransferPlayer(int peerId, string route, string target)
        {
            if (peerId != _peerId) return;
            string mode = route.StartsWith("offline:") ? route.Substring("offline:".Length) : route;
            if (ModeRegistry.Has(mode)) _pendingTransfer = mode;
        }

        public void TransferAll(string route, string target) => TransferPlayer(_peerId, route, target);
    }
}
