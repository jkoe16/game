using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 함께 노는 재미: "한 판 더" 투표, 탈락한 사람의 응원, 방장이 고르는 규칙, 주말 이벤트.
    /// </summary>
    public abstract partial class GameMode
    {
        /// <summary>지금 시각 (시험에서 바꿔 끼운다)</summary>
        public Func<DateTime> UtcNow = () => DateTime.UtcNow;

        /// <summary>모든 화면에 함께 보내는 서버 소식 (주간 공동 목표 등). 서버가 채운다</summary>
        public readonly Dictionary<string, object> News = new Dictionary<string, object>();

        // ------------------------------------------------------------------ 한 판 더

        readonly HashSet<int> _again = new HashSet<int>();
        bool _rematch;

        /// <summary>결과 화면에서만, 쇼가 아닌 미니게임에서만</summary>
        public bool CanVoteAgain => Show == null && !IsLobby && Phase == "results" && LobbyRoute != "";

        /// <summary>한 판 더 하겠다고 하거나 취소한다</summary>
        public bool VoteAgain(int peerId)
        {
            if (!CanVoteAgain || !Entries.ContainsKey(peerId)) return false;
            if (!_again.Remove(peerId)) _again.Add(peerId);
            Dirty = true;
            return true;
        }

        int HumanEntries() => Entries.Keys.Count(id => !Game.BotBrain.IsBot(id));

        /// <summary>
        /// 남아서 한 판 더 할 사람들 (아무도 없으면 빈 목록). 친구 방은 흩어지지 않게 절반 이상이 원하면 모두 함께 남고,
        /// 공개 방은 원하는 사람만 남는다.
        /// </summary>
        List<int> Rematchers()
        {
            var humans = Entries.Keys.Where(id => !Game.BotBrain.IsBot(id)).ToList();
            var yes = humans.Where(id => _again.Contains(id)).ToList();
            if (!Party) return yes;
            return yes.Count > 0 && yes.Count * 2 >= humans.Count ? humans : new List<int>();
        }

        // ------------------------------------------------------------------ 응원: 탈락해도 계속 논다

        public const int CheerCooldownTicks = 8 * 60;
        const float CheerSecs = 1.5f;
        readonly Dictionary<int, int> _cheerReady = new Dictionary<int, int>();

        /// <summary>
        /// 탈락한 사람이 응원을 보낸다: 살아남은 사람 한 명이 잠깐 빨라진다.
        /// 누가 받을지는 무작위 (짜고 한 사람만 밀어주지 못하게). 못 보내면 그 까닭, 보냈으면 ""
        /// </summary>
        public string Cheer(int peerId)
        {
            if (Phase != "playing" || !Entries.TryGetValue(peerId, out Entry me) || me.Status != "out") return "응원은 탈락한 뒤에 할 수 있어요";
            if (_cheerReady.TryGetValue(peerId, out int ready) && Tick < ready) return $"{Mathf.CeilToInt((ready - Tick) / 60f)}초 뒤에 또 응원할 수 있어요";
            List<Entry> alive = Entries.Values.Where(e => e.Status == "playing").ToList();
            if (alive.Count == 0) return "응원할 사람이 없어요";
            Entry to = alive[Rng.Next(alive.Count)];
            _cheerReady[peerId] = Tick + CheerCooldownTicks;
            Server.GiveItem(to.PeerId, "speed", CheerSecs);
            Server.NotifyPlayer(peerId, $"!{to.Nickname}에게 응원을 보냈어요!");
            Server.NotifyPlayer(to.PeerId, $"!{me.Nickname}의 응원! 잠깐 빨라져요");
            return "";
        }

        // ------------------------------------------------------------------ 방장이 고르는 규칙

        /// <summary>"" = 무작위, "없음" = 이벤트 없이, 그 밖 = 늘 그 이벤트</summary>
        public const string NoEventRule = "없음";
        public static readonly string[] HostRules = { "", NoEventRule, "아이템 폭풍", BrawlEvent, ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.Gust, ChaosRules.BigHead };
        public string HostRule { get; private set; } = "";

        public static string RuleName(string rule) => string.IsNullOrEmpty(rule) ? "무작위" : rule;

        /// <summary>모르는 규칙이거나 방장 기능이 없는 서버면 false</summary>
        public bool SetHostRule(string rule)
        {
            rule = rule ?? "";
            if (!Party || Array.IndexOf(HostRules, rule) < 0) return false;
            if (HostRule == rule) return true;
            HostRule = rule;
            Dirty = true;
            return true;
        }

        /// <summary>이번 판 이벤트: 방장 규칙 → 주말 이벤트 → 무작위. 이 모드에 맞지 않는 이벤트(EventPool 밖)는 켜지 않는다</summary>
        string PickEvent()
        {
            string[] pool = EventPool;
            if (HostRule == NoEventRule || pool.Length == 0) return "";
            if (HostRule != "" && Array.IndexOf(pool, HostRule) >= 0) return HostRule;
            WeekendEvent w = WeekendEvent.At(UtcNow());
            if (w != null && Array.IndexOf(pool, w.Rule) >= 0) return w.Rule;
            return pool[Rng.Next(pool.Length)];
        }

        // ------------------------------------------------------------------ 카운터: 다이브해 오는 사람을 밀면 더 멀리

        const float CounterPower = 1.35f;
        readonly HashSet<int> _divingNow = new HashSet<int>();

        void TrackDive(int peerId, float dive)
        {
            if (dive > 0f) _divingNow.Add(peerId);
            else _divingNow.Remove(peerId);
        }

        protected bool IsDiving(int peerId) => _divingNow.Contains(peerId);

        // ------------------------------------------------------------------ 공개 상태

        protected void AddSocialState(Dictionary<string, object> extra)
        {
            foreach (var kv in News) extra[kv.Key] = kv.Value;
            if (Party) extra["rule"] = HostRule;
            if (CanVoteAgain)
            {
                extra["again"] = _again.Select(id => (object)id).ToList();
                extra["again_all"] = HumanEntries();
            }
        }
    }
}
