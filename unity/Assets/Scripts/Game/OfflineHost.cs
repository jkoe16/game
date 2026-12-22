using System.Collections.Generic;
using PartyWorld.Maps;
using PartyWorld.Modes;
using PartyWorld.Net;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 오프라인(서버 없음) 연습에서 게임 모드 규칙을 로컬로 실행한다 (Godot OfflineHost 이식).
    /// 모드가 서버에 부탁하는 일(IModeHost)을 내 캐릭터와 컴퓨터 상대(봇)에 대해 흉내 낸다.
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

        /// <summary>미니게임 연습에서 함께 하는 봇 수</summary>
        const int BotOpponents = 3;

        class Bot
        {
            public BotBrain Brain;
            public PlayerBody Body;
        }

        readonly Dictionary<int, Bot> _bots = new Dictionary<int, Bot>();
        Dictionary<string, object> _state;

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
            {
                client.Controller.FellHandler = () => _mode.OnFell(_peerId) ?? _mode.SpectatorPoint();
                client.Controller.Interacted += OnInteract;
                client.Controller.ItemUsed += OnUse;
            }
            if (_mode.Show != null)
            {
                // 혼자 하는 쇼: 다음 단계도 오프라인으로 (고른 단계 ID 로 옮겨 감), 단계 인원만큼 봇과 함께
                _mode.ShowNext = _mode.Show.Final ? "" : "{next}";
            }
            if (!_mode.IsLobby)
            {
                var rng = new System.Random();
                int bots = _mode.Show != null ? _mode.Show.Size - 1 : BotOpponents;
                if (_mode is TeamBallMode) bots = Mathf.Max(bots, 3); // 팀 공놀이는 2 대 2 이상
                var people = new List<int> { client.ColorIndex };
                var used = new List<int>();
                for (int i = 0; i < bots; i++)
                {
                    used.Add(BotBrain.PickColor(i, people, used));
                    AddBot(new BotBrain(i, rng, used[i]));
                }
            }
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
            PlayerBody me = _client.LocalBody;
            _mode.TrackPlayer(_peerId, me.transform.position, me.StunTime > 0f, me.OnFloor, me.DiveTime);
            StepBots(tick);
            if (_mode.Dirty || tick % 30 == 0) Push();
        }

        // ------------------------------------------------------------------ 봇

        void AddBot(BotBrain brain)
        {
            var go = new GameObject("Bot " + brain.Nickname);
            go.transform.SetParent(_map.transform, false);
            go.AddComponent<CharacterController>();
            var body = go.AddComponent<PlayerBody>();
            body.PeerId = brain.Id;
            body.World = _map;
            _bots[brain.Id] = new Bot { Brain = brain, Body = body };
            Vector3 pos = _mode.OnPlayerJoined(brain.Id, brain.Nickname);
            body.Teleport(pos);
            _client.AddOfflineRemote(new PlayerInfo
            {
                peer_id = brain.Id, nickname = brain.Nickname, platform = "bot", color = brain.Color, hat = brain.Hat, pos = pos,
            });
        }

        void StepBots(int tick)
        {
            if (_bots.Count == 0) return;
            if (_state == null || tick % 6 == 0) _state = _mode.PublicState();
            foreach (Bot b in _bots.Values)
            {
                int id = b.Brain.Id;
                b.Body.Frozen = _mode.IsFrozen(id);
                PlayerInputFrame input = b.Brain.Think(b.Body, _map, _mode, _state, tick);
                if (input.Interact && (!_mode.CanShove(id) || !PlayerBody.CanShoveNow(b.Body))) input.Interact = false;
                b.Body.Simulate(input, Time.fixedDeltaTime, tick);
                _mode.TrackPlayer(id, b.Body.transform.position, b.Body.StunTime > 0f, b.Body.OnFloor, b.Body.DiveTime);
                if (b.Body.transform.position.y < _map.KillHeight) b.Body.Teleport(_mode.OnFell(id) ?? _mode.SpectatorPoint());
                else if (b.Body.StunTime <= 0f)
                {
                    if (input.Interact) Shove(id, b.Body);
                    if (input.Use) _mode.UseItem(id, b.Body.FacingYaw);
                }
                int emote = b.Brain.TakeEmote(_mode, tick);
                if (emote >= 0) _client.ShowOfflineEmote(id, emote);
                _client.PushOfflineRemote(new SnapshotEntry
                {
                    Id = id, Tick = tick, Pos = b.Body.transform.position, Vel = b.Body.Velocity, Yaw = b.Body.FacingYaw, Stun = b.Body.StunTime, Dive = b.Body.DiveTime,
                    Flags = b.Body.OnFloor ? SnapshotEntry.FlagGrounded : (byte)0,
                });
            }
        }

        public void VoteAgain() => _mode.VoteAgain(_peerId);

        public void Cheer()
        {
            string why = _mode.Cheer(_peerId);
            if (why != "") _client.ShowNotice(why);
        }

        void OnInteract()
        {
            PlayerBody me = _client.LocalBody;
            if (me != null && PlayerBody.CanShoveNow(me)) Shove(_peerId, me);
        }

        void OnUse()
        {
            PlayerBody me = _client.LocalBody;
            if (me != null && me.StunTime <= 0f && !me.Frozen) _mode.UseItem(_peerId, me.FacingYaw);
        }

        void Shove(int peerId, PlayerBody body)
        {
            List<int> hit = _mode.Shove(peerId, body.FacingYaw);
            if (hit != null) _client.OnShove(peerId, string.Join(",", hit));
        }

        PlayerBody BodyOf(int peerId) =>
            peerId == _peerId ? _client.LocalBody : _bots.TryGetValue(peerId, out Bot b) ? b.Body : null;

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

        public Vector3 GetPlayerPos(int peerId)
        {
            PlayerBody b = BodyOf(peerId);
            return b != null ? b.transform.position : Vector3.zero;
        }

        public void TeleportPlayer(int peerId, Vector3 pos)
        {
            PlayerBody b = BodyOf(peerId);
            if (b == null) return;
            b.Teleport(pos);
            if (peerId != _peerId && _map.StartYaw != null) b.FacingYaw = _map.StartYaw.Value;
        }

        public void GiveItem(int peerId, string kind, float secs)
        {
            PlayerBody b = BodyOf(peerId);
            if (b == null) return;
            switch (kind)
            {
                case "speed": b.BoostTime = Mathf.Max(b.BoostTime, secs); break;
                case "jump": b.JumpBoostTime = Mathf.Max(b.JumpBoostTime, secs); break;
                case "shield": b.ShieldTime = Mathf.Max(b.ShieldTime, secs); break;
            }
        }

        public bool KnockPlayer(int peerId, Vector3 impulse, float stun) =>
            BodyOf(peerId) is PlayerBody b && b != null && b.Knock(impulse, stun);

        public void ShowHit(string kind, int from, List<int> targets) => _client.OnHit(kind, from, string.Join(",", targets));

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

        public void TransferGroup(List<int> peerIds, string route, string target)
        {
            if (peerIds.Contains(_peerId)) TransferPlayer(_peerId, route, target);
        }
    }
}
