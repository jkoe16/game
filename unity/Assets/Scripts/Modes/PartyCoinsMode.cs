using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 보물 수집 (Godot party_coins_mode.gd 이식): 보물섬에 흩어진 보물을 모아 점수 경쟁.
    /// 금화 1 · 보석 3(높은 발판) · 황금 별 5(가운데, 회전 막대가 지킴) · 전설 보물상자 10(숨은 장소, 가끔).
    /// 높은 발판 = 2배 구역. 마지막 20초는 모두 2배. 웨이브마다 배치 모양이 바뀐다.
    /// 획득 판정은 서버 (거리 1.3m). 보물 배열: [x, y, z, alive(0/1), value] (Unity 좌표)
    /// </summary>
    public class PartyCoinsMode : GameMode
    {
        const int WaveCoins = 18;
        const float PickRadius = 1.3f;
        const int StarEvery = 20, StarLifetime = 9, BonusLast = 20;
        const int ChestFirst = 25, ChestEvery = 30, ChestLifetime = 14;
        /// <summary>2.5초 안에 이어 주우면 콤보. 5번마다 보너스</summary>
        const int ComboTicks = 150, ComboEvery = 5, ComboBonus = 3;
        const int StealMax = 2;

        public readonly List<float[]> Coins = new List<float[]>();
        int _wave;
        int _nextStar, _starUntil, _nextChest, _chestUntil;
        int _starEvery = StarEvery;
        bool _bonus;

        public PartyCoinsMode() { RoundTicks = 120 * 60; }

        public override string ModeId => "party";
        public override string Title => "보물 수집";
        public override string RulesText => "금화 1 · 보석 3 · 가운데 별 5 · 숨은 전설 상자 10점! 이어서 주우면 5콤보마다 +3점. 상대를 밀치면(E) 2점을 빼앗아요. 높은 발판과 마지막 20초는 2배!";
        protected override string[] EventPool => new[] { "아이템 폭풍", "부스트 출발", "보호막 출발", "황금 러시", BrawlEvent };

        CoinArenaMap Arena => (CoinArenaMap)Map;

        protected override void InitEntry(Entry e)
        {
            e.Data["combo"] = 0;
            e.Data["combo_tick"] = 0;
        }

        protected override void OnShoved(Entry from, Entry to)
        {
            int n = Mathf.Min(StealMax, to.Score);
            if (n <= 0) return;
            to.Score -= n;
            from.Score += n;
            Server.NotifyPlayer(from.PeerId, $"!+{n}점! {to.Nickname}의 보물을 빼앗았다");
            Dirty = true;
        }

        void AddCombo(Entry e)
        {
            int combo = Tick - e.I("combo_tick") <= ComboTicks ? e.I("combo") + 1 : 1;
            e.Data["combo"] = combo;
            e.Data["combo_tick"] = Tick;
            if (combo % ComboEvery != 0) return;
            e.Score += ComboBonus;
            Server.NotifyPlayer(e.PeerId, $"!+{ComboBonus}점! {combo}콤보!");
        }

        protected override void OnRoundStart()
        {
            _wave = 0;
            _bonus = false;
            _starEvery = StarEvery;
            _nextStar = Tick + StarEvery * 60;
            _starUntil = 0;
            _nextChest = Tick + ChestFirst * 60;
            _chestUntil = 0;
            SpawnWave();
        }

        protected override void ApplyEvent(string ev)
        {
            if (ev == "황금 러시")
            {
                _starEvery = 10;
                _nextStar = Mathf.Min(_nextStar, Tick + 10 * 60);
                return;
            }
            base.ApplyEvent(ev);
        }

        protected override void OnReset() => Coins.Clear();

        void SpawnWave()
        {
            _wave++;
            Coins.Clear();
            foreach (Vector3 p in Arena.RandomCoinPoints(Rng, WaveCoins, (_wave - 1) % 3)) Coins.Add(new[] { p.x, p.y, p.z, 1f, 1f });
            for (int i = 0; i < CoinArenaMap.Platforms.Length; i++)
            {
                Vector3 g = Arena.PlatformGem(i);
                Coins.Add(new[] { g.x, g.y, g.z, 1f, 3f });
            }
            Dirty = true;
        }

        void Expire(float value)
        {
            foreach (float[] c in Coins)
            {
                if (Mathf.Approximately(c[4], value) && c[3] > 0.5f)
                {
                    c[3] = 0f;
                    Dirty = true;
                }
            }
        }

        protected override void ModeTick()
        {
            int left = PhaseEndTick - Tick;
            if (!_bonus && left <= BonusLast * 60)
            {
                _bonus = true;
                Announce("보너스 타임! 이제부터 점수 2배");
                Dirty = true;
            }
            // 황금 별: 가운데에 잠깐 나타났다 사라진다
            if (Tick >= _nextStar && left > StarLifetime * 60)
            {
                _nextStar = Tick + _starEvery * 60;
                _starUntil = Tick + StarLifetime * 60;
                Coins.Add(new[] { 0f, 1.2f, 0f, 1f, 5f });
                Announce("가운데에 황금 별 등장! (5점)");
                Dirty = true;
            }
            if (_starUntil > 0 && Tick >= _starUntil)
            {
                _starUntil = 0;
                Expire(5f);
            }
            // 전설 보물상자: 숨은 장소 중 한 곳에 잠깐 (위치는 알려 주지 않음 → 탐험)
            if (Tick >= _nextChest && left > ChestLifetime * 60)
            {
                _nextChest = Tick + ChestEvery * 60;
                _chestUntil = Tick + ChestLifetime * 60;
                Vector3 hp = Arena.HiddenSpot(Rng.Next(Arena.HiddenSpotCount));
                Coins.Add(new[] { hp.x, hp.y, hp.z, 1f, 10f });
                Announce($"어딘가에 전설 보물상자 등장! (10점, {ChestLifetime}초)");
                Dirty = true;
            }
            if (_chestUntil > 0 && Tick >= _chestUntil)
            {
                _chestUntil = 0;
                Expire(10f);
            }

            bool anyAlive = false;
            foreach (float[] c in Coins)
            {
                if (c[3] < 0.5f) continue;
                var cp = new Vector3(c[0], c[1], c[2]);
                foreach (Entry e in Entries.Values)
                {
                    if (e.Status != "playing") continue;
                    Vector3 pos = Server.GetPlayerPos(e.PeerId) + new Vector3(0, 0.8f, 0);
                    if (Vector3.Distance(pos, cp) > PickRadius) continue;
                    c[3] = 0f;
                    int value = (int)c[4];
                    int zone = c[1] > 3.5f && value < 10 ? 2 : 1; // 높은 발판 = 보너스 구역
                    int pts = value * (_bonus ? 2 : 1) * zone;
                    e.Score += pts;
                    if (value >= 3) Server.NotifyPlayer(e.PeerId, $"!+{pts}점!");
                    AddCombo(e);
                    Dirty = true;
                    break;
                }
                if (c[3] > 0.5f && c[4] < 5f) anyAlive = true;
            }
            if (!anyAlive) SpawnWave();
        }

        protected override List<Entry> Ranked()
        {
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) => b.Score.CompareTo(a.Score));
            return arr;
        }

        protected override string ScoreText(Entry e) => $"{e.Score}점";

        protected override bool IsWin(Entry e, int rank) => rank == 1 && e.Score > 0;

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "coins", Coins.Select(c => (object)c.Select(v => (object)(double)v).ToList()).ToList() },
            { "wave", _wave }, { "bonus", _bonus },
        };
    }
}
