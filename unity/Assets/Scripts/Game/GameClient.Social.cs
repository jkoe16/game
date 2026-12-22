using System;
using System.Collections.Generic;
using PartyWorld.Auth;
using PartyWorld.Modes;
using PartyWorld.Net;
using PartyWorld.Player;
using PartyWorld.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PartyWorld.Game
{
    /// <summary>함께 노는 기능의 클라이언트 쪽: 퀵메시지, 응원, 한 판 더, 다음 쇼, 방장 규칙, 친구·랭킹·신고·차단, 탈락 연출</summary>
    public partial class GameClient
    {
        public struct Line
        {
            public string Text;
            public float At;
        }

        /// <summary>화면 왼쪽에 잠깐 보이는 소식 (퀵메시지·탈락)</summary>
        public readonly List<Line> Feed = new List<Line>();
        /// <summary>퀵메시지 고르는 줄이 열려 있는지 (PC: T)</summary>
        public bool ChatOpen;
        /// <summary>"함께" 창이 열려 있는지 (PC: Tab)</summary>
        public bool SocialOpen;
        /// <summary>고른 칭호 번호 (자격은 서버가 확인)</summary>
        public int TitleId;
        /// <summary>쇼에서 떨어지면 광장 대신 다음 쇼로 바로 간다</summary>
        public bool NextShow { get; private set; }
        /// <summary>방장이 고른 규칙. 게임을 옮겨 다녀도 이어진다 (앱을 끄면 무작위로)</summary>
        public static string HostRule = "";

        public Dictionary<string, object> FriendsData { get; private set; }
        public Dictionary<string, object> RankData { get; private set; }

        void AddFeed(string text)
        {
            Feed.Add(new Line { Text = text, At = Time.realtimeSinceStartup });
            if (Feed.Count > 5) Feed.RemoveAt(0);
        }

        void Send(ControlMessage m)
        {
            if (!Offline && _ws != null && _ws.IsOpen) _ws.SendText(m.ToJson());
        }

        string NameOf(int id) => id == MyId ? Nickname : _remotes.TryGetValue(id, out RemotePlayer r) ? r.Nickname : "";

        bool IsBlocked(int id) => id != MyId && BlockList.Has(NameOf(id));

        /// <summary>처리했으면 true</summary>
        bool OnSocialText(ControlMessage m)
        {
            switch (m.t)
            {
                case "say":
                    if (m.peer_id != MyId) ShowSay(m.peer_id, m.emote);
                    return true;
                case "friend_ask":
                    if (!IsBlocked(m.peer_id) && NameOf(m.peer_id) != "") ShowNotice($"!{NameOf(m.peer_id)}님이 친구가 되고 싶대요! ('함께' 버튼 → 친구)");
                    return true;
                case "friends":
                    FriendsData = MiniJson.Parse(m.text) as Dictionary<string, object>;
                    return true;
                case "rank":
                    RankData = MiniJson.Parse(m.text) as Dictionary<string, object>;
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 퀵메시지

        float _nextSay;

        public void RequestSay(int id)
        {
            ChatOpen = false;
            if (LocalBody == null || !QuickChat.IsValid(id) || Time.time < _nextSay) return;
            _nextSay = Time.time + QuickChat.CooldownMs / 1000f;
            ShowSay(MyId, id);
            Send(new ControlMessage { t = "say", emote = id });
        }

        void ShowSay(int id, int message)
        {
            if (!QuickChat.IsValid(message) || IsBlocked(id)) return;
            string name = NameOf(id);
            if (name == "") return;
            PlayerVisual v = VisualOf(id);
            if (v != null) v.Say(QuickChat.Messages[message]);
            AddFeed($"{name}: {QuickChat.Messages[message]}");
        }

        /// <summary>숫자 키: 퀵메시지 줄이 열려 있으면 메시지, 아니면 1~4 감정표현</summary>
        void HandleEmoteKeys()
        {
            if (Controller == null || BotMode != "") return;
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.tKey.wasPressedThisFrame) ChatOpen = !ChatOpen;
            if (kb.cKey.wasPressedThisFrame) RequestCheer();
            if (kb.nKey.wasPressedThisFrame) ToggleNextShow();
            if (kb.vKey.wasPressedThisFrame) WatchNext();
            if (kb.rKey.wasPressedThisFrame) RequestAgain();
            if (kb.tabKey.wasPressedThisFrame && !Offline)
            {
                SocialOpen = !SocialOpen;
                if (SocialOpen)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                if (!kb[Key.Digit1 + i].wasPressedThisFrame) continue;
                if (ChatOpen) RequestSay(i);
                else if (i < NetConfig.Emotes.Length) RequestEmote(i);
                break;
            }
        }

        // ------------------------------------------------------------------ 탈락해도 계속 놀기

        float _nextCheer;

        /// <summary>탈락해서 구경하는 중 → 응원을 보낼 수 있다</summary>
        public bool CanCheer => ModeState != null && MiniJson.Str(ModeState, "phase") == "playing" && MiniJson.Str(MyState, "status") == "out";
        public float CheerWait => Mathf.Max(0f, _nextCheer - Time.time);

        public void RequestCheer()
        {
            if (!CanCheer || CheerWait > 0f) return;
            _nextCheer = Time.time + GameMode.CheerCooldownTicks / 60f;
            if (_localVisual != null) _localVisual.PlayEmote(2);
            if (Offline) _offlineHost?.Cheer();
            else Send(new ControlMessage { t = "cheer" });
        }

        /// <summary>쇼에서 떨어졌고 (또는 떨어진 게 정해졌고) 다음 쇼로 바로 갈 수 있는 공개 쇼인지. 친구 방에서는 일행과 함께 광장으로 간다</summary>
        public bool CanPickNextShow
        {
            get
            {
                if (Offline || ModeState == null || GatewayApi.RoomCodeOf(Url) != "") return false;
                if (MiniJson.Obj(MiniJson.Obj(ModeState, "extra"), "show") == null) return false;
                string phase = MiniJson.Str(ModeState, "phase");
                if (phase == "playing") return MiniJson.Str(MyState, "status") == "out";
                return phase == "results" && !Qualified();
            }
        }

        bool Qualified()
        {
            if (!(ModeState.TryGetValue("results", out object ro) && ro is List<object> rows)) return false;
            foreach (object o in rows)
                if (o is Dictionary<string, object> r && MiniJson.Long(r, "peer_id") == MyId) return r.TryGetValue("qualified", out object q) && q is bool b && b;
            return false;
        }

        public void ToggleNextShow()
        {
            if (CanPickNextShow) NextShow = !NextShow;
        }

        /// <summary>광장 주소 → 지금 열리는 쇼 1라운드 주소 ("/lobby" → "/show_race", ":7777" → ":7791")</summary>
        public static string ShowRoute(string lobbyRoute, ShowPlan.Stage first)
        {
            if (string.IsNullOrEmpty(lobbyRoute) || first == null) return lobbyRoute;
            if (lobbyRoute.StartsWith(":")) return ":" + first.Port;
            return lobbyRoute.EndsWith("/lobby") ? lobbyRoute.Substring(0, lobbyRoute.Length - "lobby".Length) + first.Id : lobbyRoute;
        }

        // ------------------------------------------------------------------ 한 판 더 · 방장 규칙

        public bool CanVoteAgain => MiniJson.Obj(ModeState, "extra") is Dictionary<string, object> x && x.ContainsKey("again");

        /// <summary>한 판 더 하겠다는 사람 수, 전체 사람 수, 내가 눌렀는지</summary>
        public (int yes, int all, bool mine) AgainVotes()
        {
            Dictionary<string, object> x = MiniJson.Obj(ModeState, "extra");
            if (x == null || !(x.TryGetValue("again", out object o) && o is List<object> ids)) return (0, 0, false);
            return (ids.Count, (int)MiniJson.Long(x, "again_all"), ids.Exists(i => Convert.ToInt32(i) == MyId));
        }

        public void RequestAgain()
        {
            if (!CanVoteAgain) return;
            if (Offline) _offlineHost?.VoteAgain();
            else Send(new ControlMessage { t = "again" });
        }

        /// <summary>방장: 다음 규칙으로 바꾼다 (무작위 → 없음 → 아이템 폭풍 …)</summary>
        public void NextHostRule()
        {
            if (!IsHost) return;
            int i = Array.IndexOf(GameMode.HostRules, HostRule);
            HostRule = GameMode.HostRules[(i + 1) % GameMode.HostRules.Length];
            Send(new ControlMessage { t = "rule", text = HostRule });
        }

        // ------------------------------------------------------------------ 친구 · 랭킹 · 신고 · 차단

        float _nextSocial;

        /// <summary>서버는 1초에 하나만 받는다. 너무 빠르면 false</summary>
        bool SendSocial(ControlMessage m)
        {
            if (Offline || Time.time < _nextSocial) return false;
            _nextSocial = Time.time + 1.1f;
            Send(m);
            return true;
        }

        public bool AskFriend(int peerId) => SendSocial(new ControlMessage { t = "friend", peer_id = peerId });
        public bool RemoveFriend(string key) => SendSocial(new ControlMessage { t = "unfriend", text = key });
        public bool Report(int peerId, int reason) => SendSocial(new ControlMessage { t = "report", peer_id = peerId, emote = reason });
        public bool AskSocial(string what) => SendSocial(new ControlMessage { t = "social", text = what });

        public void SetBlocked(int peerId, bool blocked)
        {
            if (!_remotes.TryGetValue(peerId, out RemotePlayer r)) return;
            BlockList.Set(r.Nickname, blocked);
            if (r.Visual != null) r.Visual.SetName(TagOf(r.Nickname, r.Level, r.Title));
        }

        /// <summary>머리 위 이름표: 칭호 줄, 레벨과 닉네임 (차단한 사람은 가린다)</summary>
        static string TagOf(string nickname, int level, int title)
        {
            if (BlockList.Has(nickname)) return "(차단함)";
            string t = Titles.Name(title);
            return (t != "" ? $"「{t}」\n" : "") + (level > 0 ? $"Lv{level} " : "") + nickname;
        }

        // ------------------------------------------------------------------ 관전: 남은 사람을 따라다니며 본다

        int _watch;
        float _watchFrom; // 떨어진 순간은 내 캐릭터를 보여 주고 나서

        /// <summary>지금 보고 있는 사람 ("" = 관전하지 않음)</summary>
        public string WatchName => _watch != 0 ? NameOf(_watch) : "";

        /// <summary>탈락했거나 도중에 들어와 다음 판을 기다리는 중</summary>
        bool Spectating
        {
            get
            {
                if (ModeState == null || MiniJson.Str(ModeState, "phase") != "playing") return false;
                string my = MiniJson.Str(MyState, "status");
                return my == "out" || my == "late";
            }
        }

        List<int> AliveOthers()
        {
            var ids = new List<int>();
            Dictionary<string, object> players = MiniJson.Obj(ModeState, "players");
            if (players == null) return ids;
            foreach (int id in _remotes.Keys)
                if (MiniJson.Str(MiniJson.Obj(players, id.ToString()), "status") == "playing") ids.Add(id);
            return ids;
        }

        /// <summary>번호 순서로 지금 사람의 다음 (끝이면 처음으로, 아무도 없으면 0)</summary>
        public static int NextAlive(List<int> alive, int current)
        {
            alive.Sort();
            foreach (int id in alive) if (id > current) return id;
            return alive.Count > 0 ? alive[0] : 0;
        }

        /// <summary>볼 수 있는 다른 사람이 더 있는지</summary>
        public bool CanWatchNext => _watch != 0 && AliveOthers().Count > 1;

        public void WatchNext()
        {
            if (_watch != 0) _watch = NextAlive(AliveOthers(), _watch);
        }

        void UpdateWatch()
        {
            if (_camera == null) return;
            if (!Spectating || Time.time < _watchFrom)
            {
                _watch = 0;
                _camera.Watch = null;
                return;
            }
            List<int> alive = AliveOthers();
            if (!alive.Contains(_watch))
            {
                bool first = _watch == 0;
                _watch = NextAlive(alive, _watch);
                if (first && _watch != 0 && LocalBody != null) FaceArena(); // 관전석에서 경기장 쪽을 본다 (끝나고 내 캐릭터로 돌아와도)
            }
            PlayerVisual v = _watch != 0 ? VisualOf(_watch) : null;
            _camera.Watch = v != null ? v.transform : null;
        }

        void FaceArena()
        {
            Vector3 p = LocalBody.transform.position;
            var toCenter = new Vector3(-p.x, 0f, -p.z);
            if (toCenter.magnitude < 3f) return;
            _camera.YawDegrees = Quaternion.LookRotation(toCenter).eulerAngles.y;
            _camera.Pitch = -0.45f;
        }

        /// <summary>결과가 나오면 경기 중에 뜬 알림은 치운다 (결과 글자와 겹치지 않게)</summary>
        public void ClearAnnounce() => Announce = "";

        // ------------------------------------------------------------------ 탈락 순간을 크게

        readonly Dictionary<int, string> _statuses = new Dictionary<int, string>();

        /// <summary>playing → out 이 된 사람마다 펑 터지고 소식에 남는다. 내가 떨어지면 화면이 흔들리고 휴대폰이 떨린다</summary>
        void WatchFalls(Dictionary<string, object> st)
        {
            Dictionary<string, object> players = MiniJson.Obj(st, "players");
            if (players == null || BotMode != "") return;
            foreach (var kv in players)
            {
                if (!int.TryParse(kv.Key, out int id)) continue;
                string now = MiniJson.Str(kv.Value as Dictionary<string, object>, "status");
                _statuses.TryGetValue(id, out string before);
                _statuses[id] = now;
                if (before != "playing" || now != "out") continue;
                PlayerVisual v = VisualOf(id);
                if (v != null)
                {
                    Vector3 at = v.transform.position + Vector3.up;
                    Fx.Burst(at, new Color(1f, 0.5f, 0.6f), 26, 10f, 0.42f);
                    Fx.Burst(at, Color.white, 14, 7f, 0.3f);
                }
                string name = NameOf(id);
                if (name != "") AddFeed($"{(IsBlocked(id) ? "(차단함)" : name)} 탈락!");
                if (id != MyId) continue;
                _watchFrom = Time.time + 1.5f;
                if (_camera != null) _camera.Shake(0.6f);
                Haptics.Buzz(120);
            }
        }

        // ------------------------------------------------------------------ 광장 별 모으기

        /// <summary>광장 반짝 이벤트가 끝날 때까지 남은 초 (열려 있지 않으면 0)와 내가 모은 별</summary>
        public float StarsLeft(out int mine)
        {
            mine = 0;
            Dictionary<string, object> x = MiniJson.Obj(ModeState, "extra");
            long end = x != null ? MiniJson.Long(x, "stars_end") : 0;
            if (end <= 0) return 0f;
            mine = (int)MiniJson.Long(MiniJson.Obj(x, "stars"), MyId.ToString());
            return Mathf.Max(0f, (end - LatestTick) / 60f);
        }
    }
}
