using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Modes;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>미니게임 빈자리를 채우는 컴퓨터 상대: 서버의 자리 채우기·비켜 주기, 오프라인 연습의 상대와 밀치기</summary>
    public class BotPlayTests
    {
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            foreach (var go in Object.FindObjectsByType<GameObject>())
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            yield return null;
        }

        static GameServer StartMode(string mode, ModeConfig cfg)
        {
            var s = new GameObject("GameServer " + mode).AddComponent<GameServer>();
            s.Port = 0;
            s.ModeId = mode;
            s.ModeCfg = cfg;
            s.ReconnectGraceMs = 0;
            Assert.IsTrue(s.StartServer());
            return s;
        }

        static GameClient AddClient(GameServer server, string nickname)
        {
            var c = new GameObject("Client " + nickname).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{server.ListeningPort}/";
            c.Nickname = nickname;
            c.BotMode = "objective";
            c.ShareServerMap = true;
            return c;
        }

        static GameClient Offline(string mode)
        {
            var c = new GameObject("Offline " + mode).AddComponent<GameClient>();
            c.Offline = true;
            c.Nickname = "연습";
            c.OfflineModeId = mode;
            return c;
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        [UnityTest]
        public IEnumerator BotsFillSeatsStepAsideAndLeaveWithLastHuman()
        {
            GameServer s = StartMode("survival", new ModeConfig { WaitSec = 60f, FillTo = 4 });
            yield return new WaitForSeconds(1.2f);
            Assert.AreEqual(0, s.PlayerCount, "사람이 없으면 봇도 없다");

            GameClient a = AddClient(s, "사람하나");
            yield return WaitUntil(() => s.BotCount == 3, 6f);
            Assert.AreEqual(3, s.BotCount);
            Assert.AreEqual(4, s.PlayerCount);
            Assert.AreEqual(4, s.Mode.Entries.Count);

            GameClient b = AddClient(s, "사람둘");
            yield return WaitUntil(() => b.Welcomed && s.BotCount == 2, 6f);
            Assert.AreEqual(2, s.BotCount, "사람이 오면 봇이 비켜 준다");
            Assert.AreEqual(4, s.PlayerCount);

            a.Leave();
            b.Leave();
            yield return WaitUntil(() => s.PlayerCount == 0, 6f);
            Assert.AreEqual(0, s.PlayerCount, "사람이 모두 나가면 봇도 나간다");
            Assert.AreEqual(0, s.BotCount);
        }

        [UnityTest]
        public IEnumerator BotsChangeColorWhenALookalikeJoins()
        {
            GameServer s = StartMode("survival", new ModeConfig { WaitSec = 60f, FillTo = 4 });
            GameClient a = AddClient(s, "딸기");
            yield return WaitUntil(() => s.BotCount == 3 && a.Remotes.Count == 3, 6f);
            foreach (RemotePlayer r in a.Remotes.Values) Assert.IsFalse(Appearance.LooksAlike(r.Color, a.ColorIndex), r.Nickname);

            GameClient b = AddClient(s, "흉내");
            b.ColorIndex = a.Remotes.Values.First(r => BotBrain.IsBot(r.PeerId)).Color; // 봇과 같은 색으로 들어온다
            yield return WaitUntil(() => b.Welcomed, 6f);
            yield return new WaitForSeconds(2f);
            Assert.AreEqual(2, s.BotCount, "빈자리는 다시 채워진다");
            foreach (RemotePlayer r in a.Remotes.Values)
                if (BotBrain.IsBot(r.PeerId)) Assert.IsFalse(Appearance.LooksAlike(r.Color, b.ColorIndex), r.Nickname);
        }

        [UnityTest]
        public IEnumerator OneHumanCanStartARoundWithBots()
        {
            GameServer s = StartMode("party", new ModeConfig { WaitSec = 2f, CountdownSec = 1f, RoundSec = 25f, ResultsSec = 5f, FillTo = 4 });
            AddClient(s, "혼자온사람");
            yield return WaitUntil(() => s.Mode.Phase == "playing", 12f);
            Assert.AreEqual("playing", s.Mode.Phase, "최소 2명 조건을 봇이 채워 준다");
            yield return WaitUntil(() => s.Mode.Phase == "results", 35f);
            Assert.AreEqual(4, s.Mode.LastResults.Count);
            int scored = s.Mode.Entries.Values.Count(e => BotBrain.IsBot(e.PeerId) && e.Score > 0);
            Assert.GreaterOrEqual(scored, 2, "봇이 실제로 보물을 줍는다");
        }

        [UnityTest, Timeout(200000)]
        public IEnumerator CoopBotsTakeTheOtherPlates()
        {
            GameServer s = StartMode("coop", new ModeConfig { WaitSec = 2f, CountdownSec = 1f, ResultsSec = 5f, FillTo = 4 });
            AddClient(s, "혼자온사람");
            yield return WaitUntil(() => s.Mode.Phase == "playing", 12f);
            Assert.AreEqual(3, ((CoopMode)s.Mode).Required, "한 명은 젤리를 막는다");
            string ev = s.Mode.Event;
            yield return WaitUntil(() => s.Mode.Phase == "results", 150f);
            Debug.Log($"[BALANCE] coop event={ev} success={((CoopMode)s.Mode).Success} stage={((CoopMode)s.Mode).Stage}");
            Assert.IsTrue(((CoopMode)s.Mode).Success, "사람 1명 + 봇 3으로 세 방을 깬다");
            Debug.Log($"[BALANCE] coop with a moving human: {(s.Mode.Tick - s.Mode.RoundStartTick) / 60f:0}s");
        }

        [UnityTest]
        public IEnumerator CoopBotsLeaveOnePlateForAnIdleHuman()
        {
            GameClient c = Offline("coop");
            yield return WaitUntil(() => c.GetComponent<OfflineHost>() != null && c.GetComponent<OfflineHost>().Mode.Phase == "playing", 10f);
            var mode = (CoopMode)c.GetComponent<OfflineHost>().Mode;
            yield return new WaitForSeconds(8f);
            Assert.AreEqual(0, mode.Stage, "사람이 가만히 있으면 봇끼리 문을 열지 않는다");
            int[] lit = CoopMode.ActivePlates(0, 0, mode.Required);
            Vector3 mine = ((Maps.CoopRoomsMap)mode.Map).StagePlates[0][lit[lit.Length - 1]];
            for (int i = 0; i < 12 && mode.Stage == 0; i++)
            {
                mode.Server.TeleportPlayer(c.MyId, mine + Vector3.up * 0.1f); // 젤리에 밀려도 다시 선다
                yield return new WaitForSeconds(1f);
            }
            Assert.GreaterOrEqual(mode.Stage, 1, "사람이 남은 발판을 밟으면 열린다");
        }

        [UnityTest]
        public IEnumerator OfflinePracticeHasOpponentsYouCanShove()
        {
            GameClient c = Offline("party");
            yield return WaitUntil(() => c.GetComponent<OfflineHost>() != null && c.GetComponent<OfflineHost>().Mode.Phase == "playing", 10f);
            GameMode mode = c.GetComponent<OfflineHost>().Mode;
            Assert.AreEqual(4, mode.Entries.Count, "나 + 봇 3");
            Entry bot = mode.Entries.Values.First(e => BotBrain.IsBot(e.PeerId));
            bot.Score = 10;
            mode.Entries[c.MyId].Score = 0;
            mode.Server.TeleportPlayer(bot.PeerId, c.LocalBody.transform.position + Quaternion.Euler(0, c.LocalBody.FacingYaw, 0) * Vector3.forward * 1.2f);
            c.Controller.ExternalInteract = true;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.Less(bot.Score, 10, "밀치면 보물을 쏟는다");
        }

        [UnityTest]
        public IEnumerator ClientTurnsChaosOnFromModeState()
        {
            // 늦게 들어온 사람도 상태 메시지 하나로 서버와 같은 배율로 예측한다
            GameClient c = Offline("obstacle_race");
            yield return WaitUntil(() => c.GetComponent<OfflineHost>() != null && c.LocalBody != null && c.LocalBody.World != null, 5f);
            Dictionary<string, object> st = c.GetComponent<OfflineHost>().Mode.PublicState();
            ((Dictionary<string, object>)st["extra"])["event"] = ChaosRules.LowGravity;
            c.ApplyModeState(st);
            Assert.AreEqual(0.45f, c.LocalBody.World.GravityScale, 0.0001f);
            ((Dictionary<string, object>)st["extra"])["event"] = "";
            c.ApplyModeState(st);
            Assert.AreEqual(1f, c.LocalBody.World.GravityScale, 0.0001f);
        }

        /// <summary>균형 확인용: 가만히 있는 사람 1명 + 봇 3으로 한 판을 빠르게 돌려 결과를 적는다</summary>
        [UnityTest, Explicit, Timeout(400000)]
        public IEnumerator BalanceReport([Values("obstacle_race", "survival", "racing", "coop", "party", "color_floor", "memory_tiles", "ribbon_tag", "team_ball", "jump_club", "hill", "meteor", "hex_fall", "bomb_tag", "trap_race")] string id)
        {
            // 판 수: 환경 변수 BALANCE_ROUNDS (기본 2). BALANCE_EVENT 를 주면 그 판 이벤트로 바꿔 대소동 규칙이 봇 놀이를 망치는지 본다
            string force = System.Environment.GetEnvironmentVariable("BALANCE_EVENT");
            int rounds = int.TryParse(System.Environment.GetEnvironmentVariable("BALANCE_ROUNDS"), out int r0) && r0 > 0 ? r0 : 2;
            for (int round = 0; round < rounds; round++)
            {
                GameClient c = Offline(id);
                yield return WaitUntil(() => c.GetComponent<OfflineHost>() != null, 5f);
                GameMode m = c.GetComponent<OfflineHost>().Mode;
                Time.timeScale = 8f;
                if (!string.IsNullOrEmpty(force))
                {
                    yield return WaitUntil(() => m.Phase == "playing", 30f);
                    m.Event = force;
                    ChaosRules.Apply(m.Map, force);
                    m.Dirty = true;
                }
                yield return WaitUntil(() => m.Phase == "results", 60f);
                Time.timeScale = 1f;
                string lines = string.Join(" | ", m.LastResults.Select(r =>
                {
                    int pid = (int)MiniJson.Long(r, "peer_id");
                    return $"{r["rank"]}. {r["nickname"]}({pid}) {r["score"]}";
                }));
                Debug.Log($"[BALANCE] {id} #{round} {(m.Tick - m.RoundStartTick) / 60f:0}s phase={m.Phase} event={m.Event} variant={m.Map.Variant} :: {lines}");
                Object.Destroy(c.gameObject);
                yield return null;
                yield return null;
            }
        }
    }
}
