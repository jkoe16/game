using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PartyWorld.Game;
using PartyWorld.Modes;
using PartyWorld.Net;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 부하 테스트: 정원을 꽉 채운 봇(실제 WebSocket 접속)으로 서버가 버티는지 잰다.
    /// 서버 틱 시간은 서버 일만 잰다(같은 프로세스의 봇 클라이언트 계산은 빠짐).
    /// 결과는 [LOAD] 로그 한 줄: 틱 평균/최대, 틱 하나에 필요한 CPU 비율, 클라이언트가 받은 스냅샷 빈도, 끊김·건너뜀.
    /// </summary>
    public class LoadPlayTests
    {
        readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _objects)
            {
                if (go != null) Object.Destroy(go);
            }
            _objects.Clear();
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        [UnityTest, Explicit("부하 테스트 (모드마다 약 40초)"), Timeout(180000)]
        public IEnumerator FullServer(
            [Values("lobby:24", "obstacle_race:8", "survival:8", "racing:8", "coop:8", "party:8")] string spec)
        {
            string mode = spec.Split(':')[0];
            int players = int.Parse(spec.Split(':')[1]);
            var server = new GameObject("GameServer " + mode).AddComponent<GameServer>();
            _objects.Add(server.gameObject);
            server.Port = 0;
            server.ModeId = mode;
            server.MaxPlayers = players;
            server.ReconnectGraceMs = 0;
            server.PerfLogEveryTicks = 300; // 5초마다
            // 미니게임은 오래 이어지게 (판이 끝나 결과·대기로 가면 부하가 줄어든다)
            server.ModeCfg = mode == "lobby"
                ? new ModeConfig()
                : new ModeConfig { MinPlayers = players, WaitSec = 0.5f, CountdownSec = 1f, RoundSec = 120f, ResultsSec = 30f, Lobby = "" };
            Assert.IsTrue(server.StartServer());

            var clients = new List<GameClient>();
            for (int i = 0; i < players; i++)
            {
                var c = new GameObject("Load " + i).AddComponent<GameClient>();
                _objects.Add(c.gameObject);
                c.Url = $"ws://127.0.0.1:{server.ListeningPort}/";
                c.Nickname = "봇" + i;
                c.BotMode = mode == "lobby" ? "wander" : "objective";
                c.ShareServerMap = true;
                clients.Add(c);
            }
            yield return WaitUntil(() => clients.All(c => c.Welcomed), 20f);
            Assert.AreEqual(players, clients.Count(c => c.Welcomed), mode + ": 모두 입장");
            if (mode != "lobby")
            {
                yield return WaitUntil(() => clients.All(c => c.ModeState != null && c.ModeState.TryGetValue("phase", out object p) && (p as string) == "playing"), 15f);
            }
            yield return new WaitForSecondsRealtime(3f); // 자리 잡을 시간

            // ---- 측정 구간 (20초)
            const float seconds = 20f;
            int startTick = server.Tick;
            var startSnaps = clients.Select(c => c.SnapshotsReceived).ToArray();
            int startReconnects = clients.Sum(c => c.Reconnects);
            double worstAvg = 0, worstMax = 0;
            float end = Time.realtimeSinceStartup + seconds;
            double last = server.LastTickAvgMs;
            while (Time.realtimeSinceStartup < end)
            {
                if (server.LastTickAvgMs != last)
                {
                    last = server.LastTickAvgMs;
                    worstAvg = System.Math.Max(worstAvg, server.LastTickAvgMs);
                    worstMax = System.Math.Max(worstMax, server.LastTickMaxMs);
                }
                yield return null;
            }
            float ticksPerSec = (server.Tick - startTick) / seconds;
            float[] snapRate = clients.Select((c, i) => (c.SnapshotsReceived - startSnaps[i]) / seconds).ToArray();
            int reconnects = clients.Sum(c => c.Reconnects) - startReconnects;
            int dropped = clients.Count(c => c.Disconnected || !c.Welcomed);
            string report = server.Report();
            int skipped = int.Parse(Regex.Match(report, @"skipped_snapshots=(\d+)").Groups[1].Value);
            int slow = int.Parse(Regex.Match(report, @"slow_disconnects=(\d+)").Groups[1].Value);
            int starved = Regex.Matches(report, @"starved=(\d+)").Cast<Match>().Sum(m => int.Parse(m.Groups[1].Value));
            int expectedHz = NetConfig.TickRate / (players > NetConfig.BusyRoomPlayers ? NetConfig.SnapshotEveryNTicksBusy : NetConfig.SnapshotEveryNTicks);
            int snapshotBytes = SnapshotCodec.HeaderBytes + players * SnapshotCodec.BytesPerPlayer;
            double cpu = worstAvg * NetConfig.TickRate / 1000.0;
            Debug.Log($"[LOAD] mode={mode} players={players} tick_avg_worst={worstAvg:0.00}ms tick_max={worstMax:0.0}ms cpu_per_server={cpu * 100:0.0}%core " +
                      $"ticks/s={ticksPerSec:0.0} snapshots/s min={snapRate.Min():0.0} avg={snapRate.Average():0.0} (expect {expectedHz}) " +
                      $"out≈{snapshotBytes * expectedHz * players / 1024}KB/s skipped={skipped} slow_disconnects={slow} reconnects={reconnects} dropped={dropped} starved_inputs={starved}");

            Assert.AreEqual(0, dropped, mode + ": 끊긴 사람 없음");
            Assert.AreEqual(0, slow, mode + ": 느려서 끊긴 연결 없음");
            Assert.Less(worstAvg, 1000.0 / NetConfig.TickRate, mode + ": 틱 평균이 틱 간격(16.7ms) 안");
            Assert.Greater(snapRate.Min(), expectedHz * 0.8f, mode + ": 모든 클라이언트가 스냅샷을 제때 받음");
        }
    }
}
