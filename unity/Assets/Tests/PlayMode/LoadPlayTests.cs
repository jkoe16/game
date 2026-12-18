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

        GameServer StartServer(string mode, int players)
        {
            var server = new GameObject("GameServer " + mode).AddComponent<GameServer>();
            _objects.Add(server.gameObject);
            server.Port = 0;
            server.ModeId = mode;
            server.MaxPlayers = players;
            server.ReconnectGraceMs = 0;
            server.PerfLogEveryTicks = 300;
            server.ModeCfg = mode == "lobby"
                ? new ModeConfig()
                : new ModeConfig { MinPlayers = players, WaitSec = 0.5f, CountdownSec = 1f, RoundSec = 120f, ResultsSec = 30f, Lobby = "" };
            Assert.IsTrue(server.StartServer());
            return server;
        }

        List<GameClient> AddBots(GameServer server, int count, string prefix)
        {
            var list = new List<GameClient>();
            for (int i = 0; i < count; i++)
            {
                var c = new GameObject(prefix + i).AddComponent<GameClient>();
                _objects.Add(c.gameObject);
                c.Url = $"ws://127.0.0.1:{server.ListeningPort}/";
                c.Nickname = prefix + i;
                c.BotMode = server.ModeId == "lobby" ? "wander" : "objective";
                c.ShareServerMap = true;
                list.Add(c);
            }
            return list;
        }

        /// <summary>서버가 이미 돌고 있을 때 여러 명이 한꺼번에 들어와도 틱이 튀지 않는지 (입장 처리 비용)</summary>
        [UnityTest, Explicit("부하 테스트 (약 30초)"), Timeout(120000)]
        public IEnumerator BurstJoinDoesNotStallTicks()
        {
            GameServer server = StartServer("lobby", 24);
            List<GameClient> first = AddBots(server, 16, "먼저");
            yield return WaitUntil(() => first.All(c => c.Welcomed), 20f);
            yield return new WaitForSecondsRealtime(4f); // 처음 실행되는 코드 준비(JIT)가 끝나게
            server.ResetPeakTick();
            double steadyStart = server.TotalTickMs;
            long steadyTicks = server.TotalTicks;
            yield return new WaitForSecondsRealtime(3f);
            double steadyPeak = server.PeakTickMs;
            double steadyAvg = (server.TotalTickMs - steadyStart) / System.Math.Max(1, server.TotalTicks - steadyTicks);

            server.ResetPeakTick();
            List<GameClient> burst = AddBots(server, 8, "나중");
            yield return WaitUntil(() => burst.All(c => c.Welcomed), 20f);
            yield return new WaitForSecondsRealtime(1f);
            double burstPeak = server.PeakTickMs;
            Debug.Log($"[LOAD] burst_join steady_avg={steadyAvg:0.00}ms steady_peak={steadyPeak:0.0}ms burst_peak(8 joins)={burstPeak:0.0}ms");
            Assert.AreEqual(8, burst.Count(c => c.Welcomed), "나중에 온 8명 모두 입장");
            Assert.Less(burstPeak, 1000.0 / NetConfig.TickRate, "8명이 한꺼번에 들어와도 틱 하나가 16.7ms를 넘지 않음");
        }

        /// <summary>
        /// 클라우드 컨테이너 하나가 실제로 감당하는 양: 광장(24) + 미니게임 5개(8씩) = 64명을 한 프로세스에서 동시에.
        /// 모든 서버의 틱 시간을 더해 CPU 몇 %가 필요한지 본다 (Render 무료 = 약 0.1 CPU).
        /// </summary>
        [UnityTest, Explicit("부하 테스트 (약 60초)"), Timeout(240000)]
        public IEnumerator WholeContainerAt64Players()
        {
            var specs = new[] { ("lobby", 24), ("obstacle_race", 8), ("survival", 8), ("racing", 8), ("coop", 8), ("party", 8) };
            var servers = new List<GameServer>();
            var clients = new List<GameClient>();
            foreach (var (mode, n) in specs)
            {
                GameServer s = StartServer(mode, n);
                servers.Add(s);
                clients.AddRange(AddBots(s, n, "봇" + servers.Count + "x"));
            }
            yield return WaitUntil(() => clients.All(c => c.Welcomed), 40f);
            Assert.AreEqual(clients.Count, clients.Count(c => c.Welcomed), "64명 모두 입장");
            yield return new WaitForSecondsRealtime(6f);

            const float seconds = 20f;
            var startMs = servers.Select(s => s.TotalTickMs).ToArray();
            var startTicks = servers.Select(s => s.TotalTicks).ToArray();
            var startSect = servers.Select(s => (double[])s.SectionMs.Clone()).ToArray();
            var startSnaps = clients.Select(c => c.SnapshotsReceived).ToArray();
            long startOut = servers.Sum(s => s.SentSnapshotBytes + s.SentStateBytes + s.SentOtherBytes);
            foreach (GameServer s in servers) s.ResetPeakTick();
            yield return new WaitForSecondsRealtime(seconds);
            double outKBps = (servers.Sum(s => s.SentSnapshotBytes + s.SentStateBytes + s.SentOtherBytes) - startOut) / 1024.0 / seconds;

            double totalCpu = 0;
            var parts = new List<string>();
            for (int i = 0; i < servers.Count; i++)
            {
                double ms = servers[i].TotalTickMs - startMs[i];
                double cpu = ms / 1000.0 / seconds;
                totalCpu += cpu;
                double[] sect = servers[i].SectionMs.Select((v, k) => v - startSect[i][k]).ToArray();
                parts.Add($"{servers[i].ModeId}={cpu * 100:0.0}%(peak {servers[i].PeakTickMs:0.0}ms; {GameServer.SectionSummary(sect, servers[i].TotalTicks - startTicks[i])})");
            }
            float[] rate = clients.Select((c, i) => (c.SnapshotsReceived - startSnaps[i]) / seconds).ToArray();
            int dropped = clients.Count(c => c.Disconnected);
            Debug.Log($"[LOAD] whole_container players={clients.Count} total_cpu={totalCpu * 100:0.0}%core total_out={outKBps:0}KB/s | {string.Join(" ", parts)} | snapshots/s min={rate.Min():0.0} dropped={dropped}");
            Assert.AreEqual(0, dropped, "끊긴 사람 없음");
        }

        [UnityTest, Explicit("부하 테스트 (모드마다 약 40초)"), Timeout(180000)]
        public IEnumerator FullServer(
            [Values("lobby:24", "lobby:24:idle", "obstacle_race:8", "survival:8", "racing:8", "coop:8", "party:8", "color_floor:8", "ribbon_tag:8", "team_ball:8")] string spec)
        {
            string mode = spec.Split(':')[0];
            int players = int.Parse(spec.Split(':')[1]);
            // ":idle" = 광장에서 3명 중 2명은 가만히 서 있음 (실제 광장처럼 구경·대화하는 사람)
            bool idleMix = spec.EndsWith(":idle");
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
                c.BotMode = mode != "lobby" ? "objective" : idleMix && i % 3 != 0 ? "idle" : "wander";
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
            long startSnapBytes = server.SentSnapshotBytes, startStateBytes = server.SentStateBytes, startOtherBytes = server.SentOtherBytes;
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
            double cpu = worstAvg * NetConfig.TickRate / 1000.0;
            double snapKBps = (server.SentSnapshotBytes - startSnapBytes) / 1024.0 / seconds;
            double stateKBps = (server.SentStateBytes - startStateBytes) / 1024.0 / seconds;
            double otherKBps = (server.SentOtherBytes - startOtherBytes) / 1024.0 / seconds;
            Debug.Log($"[LOAD] mode={spec} players={players} tick_avg_worst={worstAvg:0.00}ms tick_max={worstMax:0.0}ms cpu_per_server={cpu * 100:0.0}%core " +
                      $"ticks/s={ticksPerSec:0.0} snapshots/s min={snapRate.Min():0.0} avg={snapRate.Average():0.0} (expect {expectedHz}) " +
                      $"out={snapKBps + stateKBps + otherKBps:0}KB/s (snapshots {snapKBps:0} + mode_state {stateKBps:0} + other {otherKBps:0}, last snapshot {server.LastSnapshotBytes}B) " +
                      $"skipped={skipped} slow_disconnects={slow} reconnects={reconnects} dropped={dropped} starved_inputs={starved}");

            Assert.AreEqual(0, dropped, mode + ": 끊긴 사람 없음");
            Assert.AreEqual(0, slow, mode + ": 느려서 끊긴 연결 없음");
            Assert.Less(worstAvg, 1000.0 / NetConfig.TickRate, mode + ": 틱 평균이 틱 간격(16.7ms) 안");
            Assert.Greater(snapRate.Min(), expectedHz * 0.8f, mode + ": 모든 클라이언트가 스냅샷을 제때 받음");
        }
    }
}
