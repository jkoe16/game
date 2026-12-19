using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Modes;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PartyWorld.Tests
{
    /// <summary>오늘의 미션: 서버가 판마다 진행을 더해 경험치와 함께 한 번에 저장하고, 결과표에 싣는다</summary>
    public class DailyServerPlayTests
    {
        /// <summary>stats 읽기·쓰기를 흉내 낸다 (Firestore 없이)</summary>
        class FakeStatsStore : IStatsStore
        {
            public DocResult ReadResult = new DocResult { Ok = false, Status = 404, Data = new Dictionary<string, object>() };
            public readonly List<(string uid, Dictionary<string, object> fields, Dictionary<string, long> inc)> Saves =
                new List<(string, Dictionary<string, object>, Dictionary<string, long>)>();
            public TaskCompletionSource<DocResult> Hold;
            public bool Fail; // 저장 실패 흉내 // 있으면 저장이 그것이 끝날 때까지 안 끝난다

            public Task<DocResult> Read(string uid) => Task.FromResult(ReadResult);

            public Task<DocResult> SaveRound(string uid, Dictionary<string, object> fields, Dictionary<string, long> inc)
            {
                Saves.Add((uid, fields, inc));
                if (Fail) return Task.FromResult(new DocResult { Ok = false, Status = 503, Data = new Dictionary<string, object>() });
                return Hold != null ? Hold.Task : Task.FromResult(new DocResult { Ok = true, Status = 200, Data = new Dictionary<string, object>() });
            }
        }

        readonly List<GameClient> _clients = new List<GameClient>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _clients.Clear();
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                if (go.transform.parent == null) Object.Destroy(go);
            yield return null;
        }

        static string DayWith(string missionId)
        {
            DateTime d = new DateTime(2026, 1, 1, 3, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 400; i++)
            {
                string day = DailyMissions.DayKey(d.AddDays(i));
                foreach (int m in DailyMissions.Today(day))
                    if (DailyMissions.Pool[m].Id == missionId) return day;
            }
            throw new Exception("no day picks " + missionId);
        }

        GameServer StartServer(FakeStatsStore store, string day, int fillTo = 0)
        {
            var s = new GameObject("GameServer daily").AddComponent<GameServer>();
            s.Port = 0;
            s.ModeId = "survival";
            s.ModeCfg = new ModeConfig { MinPlayers = 1, WaitSec = 0.5f, CountdownSec = 0.5f, RoundSec = 3f, ResultsSec = 6f, FillTo = fillTo };
            s.Records = store;
            s.TestUid = peer => "uid-" + peer;
            s.DailyToday = () => day;
            Assert.IsTrue(s.StartServer());
            return s;
        }

        GameClient Join(GameServer s, string nickname)
        {
            var c = new GameObject("Client " + nickname).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{s.ListeningPort}/";
            c.Nickname = nickname;
            c.BotMode = "objective";
            c.ShareServerMap = true;
            _clients.Add(c);
            return c;
        }

        static IEnumerator WaitUntil(Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        static Dictionary<string, object> MyRow(GameClient c)
        {
            if (c.ModeState == null || MiniJson.Str(c.ModeState, "phase") != "results") return null;
            if (!(c.ModeState.TryGetValue("results", out object ro) && ro is List<object> rows)) return null;
            foreach (object o in rows)
                if (o is Dictionary<string, object> r && MiniJson.Long(r, "peer_id") == c.MyId) return r;
            return null;
        }

        [UnityTest]
        public IEnumerator RoundSavesDailyAndBonusInOneWrite()
        {
            // 오늘: '판 3번'이 한 판 남았고 나머지 둘은 이미 끝냄 → 이번 판으로 60 + 모두 완료 120
            string day = DayWith("play3");
            int[] todays = DailyMissions.Today(day);
            int slot = Array.FindIndex(todays, m => DailyMissions.Pool[m].Id == "play3");
            var stored = new DailyState { Day = day };
            for (int i = 0; i < 3; i++)
            {
                if (i == slot) stored.P[i] = 2;
                else { stored.P[i] = DailyMissions.Pool[todays[i]].Target; stored.C[i] = true; }
            }
            var store = new FakeStatsStore
            {
                ReadResult = new DocResult { Ok = true, Status = 200, Data = new Dictionary<string, object> { { "xp", 100L }, { "daily", stored.ToMap() } } },
            };
            GameServer s = StartServer(store, day, fillTo: 2);
            GameClient c = Join(s, "미션러");
            yield return WaitUntil(() => MyRow(c) != null, 20f);
            Dictionary<string, object> row = MyRow(c);
            Assert.IsNotNull(row, "결과가 나온다");
            yield return WaitUntil(() => store.Saves.Count > 0, 3f);

            Assert.AreEqual(1, store.Saves.Count, "사람 한 명만 저장 (봇은 안 함), 쓰기 한 번");
            var save = store.Saves[0];
            Assert.AreEqual("uid-" + c.MyId, save.uid);
            DailyState saved = DailyState.FromMap(save.fields["daily"] as Dictionary<string, object>);
            Assert.AreEqual(day, saved.Day);
            CollectionAssert.AreEqual(new[] { true, true, true }, saved.C);
            long bonus = DailyMissions.MissionXp + DailyMissions.AllDoneXp;
            Assert.AreEqual(MiniJson.Long(row, "xp") + bonus, save.inc["xp"], "판 경험치 + 미션 보너스가 같은 쓰기에");

            var daily = MiniJson.Obj(row, "daily");
            Assert.IsNotNull(daily, "내 결과 줄에 오늘의 미션");
            Assert.AreEqual(bonus, MiniJson.Long(daily, "bonus_xp"));
            CollectionAssert.AreEqual(new object[] { (long)slot }, (List<object>)daily["cleared"]);
            foreach (object o in (List<object>)c.ModeState["results"])
            {
                var r = (Dictionary<string, object>)o;
                if (MiniJson.Long(r, "peer_id") != c.MyId) Assert.IsFalse(r.ContainsKey("daily"), "봇 줄에는 없음");
            }
        }

        [UnityTest]
        public IEnumerator FailedReadMeansNoDaily()
        {
            var store = new FakeStatsStore { ReadResult = new DocResult { Ok = false, Status = 500, Data = new Dictionary<string, object>() } };
            GameServer s = StartServer(store, DayWith("play3"));
            GameClient c = Join(s, "읽기실패");
            yield return WaitUntil(() => MyRow(c) != null, 20f);
            Dictionary<string, object> row = MyRow(c);
            Assert.IsNotNull(row);
            yield return WaitUntil(() => store.Saves.Count > 0, 3f);
            Assert.AreEqual(1, store.Saves.Count, "경기 기록은 그대로 저장");
            Assert.IsFalse(store.Saves[0].fields.ContainsKey("daily"), "모르는 진행은 덮어쓰지 않는다");
            Assert.AreEqual(MiniJson.Long(row, "xp"), store.Saves[0].inc["xp"], "보너스 없음");
            Assert.IsFalse(row.ContainsKey("daily"));
        }

        static int Transfers(GameServer s) => s.Stats.TryGetValue("transfers", out int n) ? n : 0;

        IEnumerator RoundWithHeldSave(FakeStatsStore store, System.Action<GameServer, GameClient> got)
        {
            store.Hold = new TaskCompletionSource<DocResult>();
            GameServer s = StartServer(store, DayWith("play3"));
            GameClient c = Join(s, "옮기기");
            yield return WaitUntil(() => MyRow(c) != null && store.Saves.Count > 0, 20f);
            Assert.AreEqual(1, store.Saves.Count, "판 기록 저장 시작");
            got(s, c);
        }

        [UnityTest]
        public IEnumerator TransferWaitsForPendingSave()
        {
            var store = new FakeStatsStore();
            GameServer s = null; GameClient c = null;
            yield return RoundWithHeldSave(store, (a, b) => { s = a; c = b; });
            s.TransferPlayer(c.MyId, ":9", "lobby");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.AreEqual(0, Transfers(s), "저장이 끝나기 전엔 옮기지 않는다");
            store.Hold.SetResult(new DocResult { Ok = true, Status = 200, Data = new Dictionary<string, object>() });
            yield return WaitUntil(() => Transfers(s) > 0, 1f);
            Assert.AreEqual(1, Transfers(s), "저장이 끝나면 바로 옮긴다");
        }

        [UnityTest]
        public IEnumerator TransferGoesAfterTimeout()
        {
            var store = new FakeStatsStore();
            GameServer s = null; GameClient c = null;
            yield return RoundWithHeldSave(store, (a, b) => { s = a; c = b; });
            float t0 = Time.realtimeSinceStartup;
            s.TransferPlayer(c.MyId, ":9", "lobby");
            yield return WaitUntil(() => Transfers(s) > 0, 6f);
            float waited = Time.realtimeSinceStartup - t0;
            Assert.AreEqual(1, Transfers(s), "저장이 안 끝나도 결국 옮긴다");
            Assert.That(waited, Is.InRange(2.8f, 4f), "최대 3초 기다림");
        }

        [UnityTest]
        public IEnumerator FailedSaveKeepsTheBonusForTheNextRound()
        {
            // 판 기록 저장이 실패하면 (경험치도 진행도 안 남음) 다음 판에 같은 미션 보너스를 다시 받아야 한다
            string day = DayWith("play3");
            int[] todays = DailyMissions.Today(day);
            int slot = Array.FindIndex(todays, m => DailyMissions.Pool[m].Id == "play3");
            var stored = new DailyState { Day = day };
            for (int i = 0; i < 3; i++)
            {
                if (i == slot) stored.P[i] = 2;
                else { stored.P[i] = DailyMissions.Pool[todays[i]].Target; stored.C[i] = true; }
            }
            var store = new FakeStatsStore
            {
                Fail = true,
                ReadResult = new DocResult { Ok = true, Status = 200, Data = new Dictionary<string, object> { { "daily", stored.ToMap() } } },
            };
            GameServer s = StartServer(store, day, fillTo: 2);
            GameClient c = Join(s, "실패");
            yield return WaitUntil(() => store.Saves.Count >= 1, 20f);
            Assert.AreEqual(1, store.Saves.Count, "첫 판 저장 시도");
            store.Fail = false;
            yield return WaitUntil(() => store.Saves.Count >= 2, 40f);
            Assert.AreEqual(2, store.Saves.Count, "다음 판 저장");
            long bonus = DailyMissions.MissionXp + DailyMissions.AllDoneXp;
            Assert.GreaterOrEqual(store.Saves[1].inc["xp"], bonus, "실패한 판의 보너스를 다음 판에 다시 받는다");
            DailyState saved = DailyState.FromMap(store.Saves[1].fields["daily"] as Dictionary<string, object>);
            CollectionAssert.AreEqual(new[] { true, true, true }, saved.C);
        }
    }
}
