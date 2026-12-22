using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PartyWorld.Auth;
using PartyWorld.Modes;
using PartyWorld.Net;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 함께 노는 기능의 서버 쪽: 퀵메시지, 응원, 한 판 더, 방장 규칙, 친구, 주간 랭킹, 공동 목표, 신고.
    /// 저장이 필요한 것은 로그인한 사람만, 저장소(Social)가 있을 때만 된다. 저장이 실패해도 놀이에는 영향이 없다.
    /// </summary>
    public partial class GameServer
    {
        /// <summary>SetupData 가 Firestore 로 채운다. 시험은 가짜를 넣는다</summary>
        public ISocialStore Social;
        /// <summary>지금 시각 (시험에서 바꿔 끼운다)</summary>
        public Func<DateTime> UtcNow = () => DateTime.UtcNow;

        public const int MaxFriends = 30, RankSize = 10;
        /// <summary>한 주 동안 모두 합쳐 이만큼 놀면 (사람 한 명이 한 판 = 1) 그 주 끝까지 모두 경험치 보너스</summary>
        public const int CommunityGoal = 300, CommunityBonusPercent = 10;
        const int SocialAskMs = 1000, PresenceMs = 180000, PresenceFreshSec = 270, RankCacheMs = 60000, GoalReadMs = 120000;

        /// <summary>입장이 끝난 진짜 계정인지 (개발 인증·봇은 저장하지 않는다)</summary>
        bool HasAccount(ServerPlayer sp) => Social != null && sp.Bot == null && sp.Uid != "" && !sp.Uid.StartsWith("dev:");

        /// <summary>처리했으면 true (모르는 메시지면 false)</summary>
        bool OnSocialText(int pid, ControlMessage m)
        {
            switch (m.t)
            {
                case "say": case "cheer": case "again": case "rule": case "friend": case "unfriend": case "report": case "social": break;
                default: return false;
            }
            if (!_players.TryGetValue(pid, out ServerPlayer sp) || sp.Kicked) return true;
            switch (m.t)
            {
                case "say": OnSay(sp, m.emote); break;
                case "cheer":
                    string why = Mode.Cheer(pid);
                    if (why != "") NotifyPlayer(pid, why);
                    else Count("cheers");
                    break;
                case "again":
                    // 결과 화면이 막 끝난 뒤에 늦게 온 것은 그냥 넘긴다
                    if (Mode.VoteAgain(pid)) Count("again_votes");
                    break;
                case "rule":
                    if (pid != Mode.HostId || !Mode.SetHostRule(m.text)) NotifyPlayer(pid, "규칙은 친구 방의 방장만 바꿀 수 있어요");
                    break;
                case "friend": case "unfriend": case "report": case "social":
                    int now = NowMs;
                    if (now < sp.NextSocialMs) break; // 연달아 누른 것
                    sp.NextSocialMs = now + SocialAskMs;
                    if (m.t == "friend") OnFriend(sp, m.peer_id);
                    else if (m.t == "unfriend") OnUnfriend(sp, m.text);
                    else if (m.t == "report") OnReport(sp, m.peer_id, m.emote);
                    else if (m.text == "rank") _ = SendRank(sp);
                    else _ = SendFriends(sp);
                    break;
            }
            return true;
        }

        void OnSay(ServerPlayer sp, int id)
        {
            if (!QuickChat.IsValid(id))
            {
                Violation(sp.PeerId, "say_id");
                return;
            }
            int now = NowMs;
            if (now < sp.NextSayMs) return;
            sp.NextSayMs = now + QuickChat.CooldownMs;
            BroadcastText(new ControlMessage { t = "say", peer_id = sp.PeerId, emote = id }.ToJson());
        }

        // ------------------------------------------------------------------ 친구: 서로 눌러야 친구가 된다

        readonly HashSet<(string from, string to)> _friendAsks = new HashSet<(string, string)>();

        void OnFriend(ServerPlayer sp, int targetPeer)
        {
            if (!_players.TryGetValue(targetPeer, out ServerPlayer to) || to == sp) return;
            if (!HasAccount(sp) || !HasAccount(to) || !sp.DailyKnown || !to.DailyKnown)
            {
                NotifyPlayer(sp.PeerId, to.Bot != null ? "봇과는 친구가 될 수 없어요" : "둘 다 로그인해야 친구가 될 수 있어요");
                return;
            }
            if (sp.Friends.Exists(f => f.Uid == to.Uid))
            {
                NotifyPlayer(sp.PeerId, $"{to.Nickname}님과는 이미 친구예요");
                return;
            }
            if (sp.Friends.Count >= MaxFriends || to.Friends.Count >= MaxFriends)
            {
                NotifyPlayer(sp.PeerId, $"친구는 {MaxFriends}명까지예요");
                return;
            }
            if (!_friendAsks.Contains((to.Uid, sp.Uid)))
            {
                if (_friendAsks.Add((sp.Uid, to.Uid)) && Reachable(to))
                    _net.SendText(to.Conn, new ControlMessage { t = "friend_ask", peer_id = sp.PeerId }.ToJson());
                NotifyPlayer(sp.PeerId, $"{to.Nickname}님에게 친구 신청을 보냈어요");
                return;
            }
            _friendAsks.Remove((to.Uid, sp.Uid));
            _friendAsks.Remove((sp.Uid, to.Uid));
            sp.Friends.Add(new Friend { Uid = to.Uid, Nick = to.Nickname });
            to.Friends.Add(new Friend { Uid = sp.Uid, Nick = sp.Nickname });
            _ = SaveFriends(sp.Uid, sp.Friends);
            _ = SaveFriends(to.Uid, to.Friends);
            Count("friends_made");
            NotifyPlayer(sp.PeerId, $"!{to.Nickname}님과 친구가 됐어요!");
            NotifyPlayer(to.PeerId, $"!{sp.Nickname}님과 친구가 됐어요!");
        }

        async Task SaveFriends(string uid, List<Friend> friends)
        {
            DocResult r = await Social.Write("stats/" + uid, new Dictionary<string, object> { { "friends", Friend.ToList(friends) } });
            if (this == null) return;
            if (!r.Ok) Count("data_errors");
        }

        /// <summary>친구 끊기: 두 사람 목록에서 모두 지운다. key = SendFriends 가 준 표시 (uid 를 그대로 내보내지 않는다)</summary>
        async void OnUnfriend(ServerPlayer sp, string key)
        {
            if (!HasAccount(sp)) return;
            Friend f = sp.Friends.Find(x => FriendKey(x.Uid) == key);
            if (f == null) return;
            sp.Friends.Remove(f);
            await SaveFriends(sp.Uid, sp.Friends);
            if (this == null) return;
            ServerPlayer other = null;
            foreach (ServerPlayer o in _players.Values) if (o.Uid == f.Uid) other = o;
            if (other != null)
            {
                other.Friends.RemoveAll(x => x.Uid == sp.Uid);
                await SaveFriends(other.Uid, other.Friends);
            }
            else
            {
                DocResult doc = await Social.Read("stats/" + f.Uid);
                if (this == null) return;
                if (doc.Ok && doc.Data.TryGetValue("friends", out object list))
                {
                    List<Friend> theirs = Friend.FromList(list);
                    if (theirs.RemoveAll(x => x.Uid == sp.Uid) > 0) await SaveFriends(f.Uid, theirs);
                }
            }
            if (this != null) _ = SendFriends(sp);
        }

        /// <summary>FNV-1a: 목록에서 친구를 가리키는 짧은 표시</summary>
        static string FriendKey(string uid)
        {
            uint h = 2166136261;
            foreach (char c in uid)
            {
                h ^= c;
                h *= 16777619;
            }
            return h.ToString("x8");
        }

        async Task SendFriends(ServerPlayer sp)
        {
            var rows = new List<object>();
            bool ok = HasAccount(sp) && sp.DailyKnown;
            if (ok)
            {
                var friends = new List<Friend>(sp.Friends);
                var reads = new List<Task<DocResult>>();
                foreach (Friend f in friends) reads.Add(Social.Read("presence/" + f.Uid));
                DocResult[] docs = await Task.WhenAll(reads);
                if (this == null || !Reachable(sp)) return;
                long now = Unix();
                for (int i = 0; i < friends.Count; i++)
                {
                    Dictionary<string, object> d = docs[i].Ok ? docs[i].Data : null;
                    bool on = d != null && now - MiniJson.Long(d, "at") < PresenceFreshSec;
                    string nick = d != null ? SanitizeNickname(MiniJson.Str(d, "nick")) : "";
                    rows.Add(new Dictionary<string, object>
                    {
                        { "key", FriendKey(friends[i].Uid) }, { "nick", nick != "" ? nick : friends[i].Nick }, { "on", on },
                        { "mode", on ? MiniJson.Str(d, "mode") : "" }, { "room", on ? MiniJson.Str(d, "room") : "" },
                    });
                }
            }
            _net.SendText(sp.Conn, new ControlMessage { t = "friends", text = MiniJson.Serialize(new Dictionary<string, object> { { "ok", ok }, { "rows", rows } }) }.ToJson());
        }

        long Unix() => new DateTimeOffset(DateTime.SpecifyKind(UtcNow(), DateTimeKind.Utc)).ToUnixTimeSeconds();

        /// <summary>접속 중 표시: 들어올 때와 3분마다. 끊기면 4분 30초 뒤에 저절로 접속 안 함으로 보인다</summary>
        void PresenceTick()
        {
            if (Social == null) return;
            int now = NowMs;
            foreach (ServerPlayer sp in _players.Values)
            {
                if (!HasAccount(sp) || sp.AwaySinceMs > 0 || sp.Friends.Count == 0 || now < sp.NextPresenceMs) continue;
                sp.NextPresenceMs = now + PresenceMs;
                _ = Social.Write("presence/" + sp.Uid, new Dictionary<string, object>
                {
                    { "nick", sp.Nickname }, { "mode", ModeId }, { "room", ModeCfg.RoomCode ?? "" }, { "at", Unix() },
                });
            }
        }

        // ------------------------------------------------------------------ 주간 랭킹

        string _rankJson = "";
        int _rankAt;

        string RankPath => "rank_" + WeekendEvent.WeekKey(UtcNow());

        async Task SendRank(ServerPlayer sp)
        {
            if (Social != null && (_rankJson == "" || NowMs - _rankAt > RankCacheMs))
            {
                List<Dictionary<string, object>> top = await Social.Top(RankPath, "xp", RankSize);
                if (this == null) return;
                if (top != null)
                {
                    var rows = new List<object>();
                    foreach (Dictionary<string, object> d in top)
                    {
                        string nick = SanitizeNickname(MiniJson.Str(d, "nick"));
                        if (nick != "") rows.Add(new Dictionary<string, object> { { "nick", nick }, { "xp", MiniJson.Long(d, "xp") } });
                    }
                    _rankJson = MiniJson.Serialize(new Dictionary<string, object> { { "ok", true }, { "rows", rows } });
                    _rankAt = NowMs;
                }
                else Count("data_errors");
            }
            if (!Reachable(sp)) return;
            string json = _rankJson != "" ? _rankJson : MiniJson.Serialize(new Dictionary<string, object> { { "ok", false }, { "rows", new List<object>() } });
            _net.SendText(sp.Conn, new ControlMessage { t = "rank", text = json }.ToJson());
        }

        // ------------------------------------------------------------------ 경험치 보너스 · 랭킹 · 공동 목표

        long _communityRounds = -1; // -1 = 아직 모름
        string _communityWeek = "";
        int _goalAt = int.MinValue;

        bool GoalReached => _communityWeek == WeekendEvent.WeekKey(UtcNow()) && _communityRounds >= CommunityGoal;

        /// <summary>이번 판 경험치에 더할 비율 (%): 주말 + 공동 목표 달성</summary>
        int BonusPercent() => (WeekendEvent.At(UtcNow()) != null ? WeekendEvent.BonusPercent : 0) + (GoalReached ? CommunityBonusPercent : 0);

        /// <summary>결과 줄의 경험치에 보너스를 얹는다 (화면과 저장이 같은 값을 쓴다)</summary>
        void ApplyXpBonus(List<Dictionary<string, object>> results)
        {
            int pct = BonusPercent();
            if (pct <= 0) return;
            foreach (Dictionary<string, object> r in results)
            {
                r["xp"] = (int)(MiniJson.Long(r, "xp") * (100 + pct) / 100);
                r["xp_bonus"] = pct;
            }
        }

        /// <summary>판이 끝난 뒤: 주간 랭킹과 공동 목표에 더한다</summary>
        async Task RecordCommunity(List<(ServerPlayer sp, long xp)> players)
        {
            if (Social == null || players.Count == 0) return;
            string week = WeekendEvent.WeekKey(UtcNow()), rank = RankPath;
            var tasks = new List<Task<DocResult>>();
            foreach (var p in players)
                tasks.Add(Social.Add($"{rank}/{p.sp.Uid}", new Dictionary<string, object> { { "nick", p.sp.Nickname } }, new Dictionary<string, long> { { "xp", p.xp } }));
            tasks.Add(Social.Add("community/" + week, new Dictionary<string, object>(), new Dictionary<string, long> { { "rounds", players.Count } }));
            DocResult[] res = await Task.WhenAll(tasks);
            if (this == null) return;
            foreach (DocResult r in res) if (!r.Ok) Count("data_errors");
            if (_communityWeek == week && _communityRounds >= 0 && res[res.Length - 1].Ok) _communityRounds += players.Count;
            ShowGoal();
        }

        void GoalTick()
        {
            if (Social == null || HumanCount == 0) return;
            string week = WeekendEvent.WeekKey(UtcNow());
            if (_communityWeek == week && (long)NowMs - _goalAt < GoalReadMs) return;
            if (_communityWeek != week) _communityRounds = -1;
            _communityWeek = week;
            _goalAt = NowMs;
            _ = ReadGoal(week);
        }

        async Task ReadGoal(string week)
        {
            DocResult r = await Social.Read("community/" + week);
            if (this == null || _communityWeek != week) return;
            if (r.Ok) _communityRounds = MiniJson.Long(r.Data, "rounds");
            else if (r.Status == 404) _communityRounds = 0;
            else Count("data_errors");
            ShowGoal();
        }

        void ShowGoal()
        {
            if (_communityRounds < 0) Mode.News.Remove("goal");
            else Mode.News["goal"] = new List<object> { _communityRounds, (long)CommunityGoal, (long)CommunityBonusPercent };
            Mode.Dirty = true;
        }

        // ------------------------------------------------------------------ 신고

        async void OnReport(ServerPlayer sp, int targetPeer, int reason)
        {
            if (!ReportReasons.IsValid(reason))
            {
                Violation(sp.PeerId, "report_reason");
                return;
            }
            if (!_players.TryGetValue(targetPeer, out ServerPlayer to) || to == sp) return;
            if (!HasAccount(sp) || !HasAccount(to))
            {
                NotifyPlayer(sp.PeerId, to.Bot != null ? "봇은 신고할 수 없어요" : "로그인한 사람끼리만 신고할 수 있어요. 차단은 할 수 있어요");
                return;
            }
            if (sp.Reported.Count >= ReportReasons.MaxPerSession || !sp.Reported.Add(to.Uid))
            {
                NotifyPlayer(sp.PeerId, "이미 신고했어요. 확인해 볼게요");
                return;
            }
            DocResult r = await Social.Write("reports/" + Guid.NewGuid().ToString("N"), new Dictionary<string, object>
            {
                { "from", sp.Uid }, { "to", to.Uid }, { "toNick", to.Nickname }, { "reason", ReportReasons.Names[reason] }, { "mode", ModeId }, { "at", UtcNow() },
            });
            if (this == null) return;
            Count(r.Ok ? "reports" : "data_errors");
            if (!r.Ok) sp.Reported.Remove(to.Uid);
            NotifyPlayer(sp.PeerId, r.Ok ? "신고를 보냈어요. 알려 줘서 고마워요" : "신고를 보내지 못했어요. 잠시 뒤 다시 해 주세요");
        }
    }
}
