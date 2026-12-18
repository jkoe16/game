using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Net;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 실제 온라인 서버(게이트웨이)에서 두 명이 같은 방의 미니게임에 들어가 판이 시작되는지 확인한다.
    /// 게스트 계정 두 개를 만들고 끝나면 지운다. 인터넷이 필요하고, 실제 서버를 쓰므로
    /// 평소 테스트에서는 돌리지 않는다 (Explicit: 이름으로 골라서만 실행).
    /// </summary>
    [Category("Live"), Explicit("실제 서버를 쓰는 확인용")]
    public class LiveMinigamePlayTests
    {
        static IEnumerator Await<T>(Task<T> t, float seconds = 30f)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!t.IsCompleted && Time.realtimeSinceStartup < end) yield return null;
            Assert.IsTrue(t.IsCompleted, "시간 초과");
        }

        static IEnumerator WaitUntil(System.Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        /// <summary>LIVE_FULL_ROUND=1 이면 판 끝까지, LIVE_MODES=a,b 이면 그 모드만 (환경변수)</summary>
        static bool FullRound => System.Environment.GetEnvironmentVariable("LIVE_FULL_ROUND") == "1";
        static bool Selected(string mode)
        {
            string only = System.Environment.GetEnvironmentVariable("LIVE_MODES");
            return string.IsNullOrEmpty(only) || System.Array.IndexOf(only.Split(','), mode) >= 0;
        }

        static string Phase(GameClient c) => c.ModeState != null && c.ModeState.TryGetValue("phase", out object p) ? p as string : "";

        static GameClient Bot(string url, string nick, string token)
        {
            var c = new GameObject("Live " + nick).AddComponent<GameClient>();
            c.Url = url;
            c.Nickname = nick;
            c.Token = token;
            c.BotMode = "objective";
            return c;
        }

        [UnityTest, Timeout(600000)] // 판 끝까지 보면 레이싱·협동은 3분을 넘는다
        public IEnumerator TwoPlayersStartMinigamesOnLiveServer([Values("obstacle_race", "survival", "racing", "coop", "party", "color_floor", "memory_tiles", "ribbon_tag", "team_ball")] string mode)
        {
            if (!FirebaseConfig.Default.IsReady) Assert.Ignore("Firebase 설정 없음");
            if (!Selected(mode)) Assert.Ignore("LIVE_MODES 에 없음");
            var authA = new FirebaseAuth(FirebaseConfig.Default) { PersistSession = false };
            var authB = new FirebaseAuth(FirebaseConfig.Default) { PersistSession = false };
            Task<AuthResult> la = authA.SignInAnonymous();
            yield return Await(la);
            Task<AuthResult> lb = authB.SignInAnonymous();
            yield return Await(lb);

            // 확인이 중간에 실패해도 게스트 계정은 꼭 지운다 (finally 안에서는 기다릴 수 없어 직접 한 걸음씩 돌린다)
            System.Exception failure = null;
            IEnumerator body = Body(mode, la, lb, authA, authB);
            while (true)
            {
                object step;
                try
                {
                    if (!body.MoveNext()) break;
                    step = body.Current;
                }
                catch (System.Exception ex)
                {
                    failure = ex;
                    break;
                }
                yield return step;
            }
            foreach (var go in Object.FindObjectsByType<GameObject>())
            {
                if (go.transform.parent == null) Object.Destroy(go);
            }
            Task<AuthResult> da = authA.DeleteAccount();
            yield return Await(da);
            Task<AuthResult> db = authB.DeleteAccount();
            yield return Await(db);
            if (!da.Result.Ok || !db.Result.Ok) Debug.LogWarning($"[LIVE] 테스트 계정 삭제 실패: {authA.Uid} {authB.Uid}");
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            Assert.IsTrue(da.Result.Ok && db.Result.Ok, "테스트 계정 삭제");
        }

        /// <summary>혼자 들어가도 봇 3명과 판이 시작되는지 (게스트 한 명으로 다섯 모드를 차례로)</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator OnePlayerGetsBotsOnLiveServer()
        {
            if (!FirebaseConfig.Default.IsReady) Assert.Ignore("Firebase 설정 없음");
            var auth = new FirebaseAuth(FirebaseConfig.Default) { PersistSession = false };
            Task<AuthResult> login = auth.SignInAnonymous();
            yield return Await(login);
            var problems = new List<string>();
            foreach (string mode in new[] { "obstacle_race", "survival", "racing", "coop", "party", "color_floor", "memory_tiles", "ribbon_tag", "team_ball" })
            {
                Task<GatewayApi.Answer> room = GatewayApi.CreateRoom(NetConfig.CloudUrl, new System.Random());
                yield return WaitUntil(() => room.IsCompleted, 30f);
                if (!room.IsCompleted || !string.IsNullOrEmpty(room.Result.Error))
                {
                    problems.Add(mode + ": 방 만들기 실패");
                    continue;
                }
                GameClient c = Bot(GatewayApi.WithPath(room.Result.Url, "/r/" + GatewayApi.RoomCodeOf(room.Result.Url) + "/" + mode), "혼자검사", auth.IdToken);
                yield return WaitUntil(() => Phase(c) == "playing", 90f);
                yield return new WaitForSeconds(8f);
                int players = (MiniJson.Obj(c.ModeState, "players") ?? new Dictionary<string, object>()).Count;
                string board = string.Join(" | ", (c.ModeState != null ? c.ModeState["board"] as List<object> : null) ?? new List<object>());
                Debug.Log($"[LIVE-SOLO] {mode} server={c.ServerVersion} phase={Phase(c)} players={players} seen={c.RemoteIdsSeen.Count} :: {board}");
                if (Phase(c) != "playing" || players != 4 || c.RemoteIdsSeen.Count != 3) problems.Add($"{mode}: phase {Phase(c)}, players {players} {c.RejectReason}");
                c.Leave();
                yield return new WaitForSeconds(1f);
                Object.Destroy(c.gameObject);
                yield return null;
            }
            Task<AuthResult> del = auth.DeleteAccount();
            yield return Await(del);
            Assert.IsTrue(del.Result.Ok, "테스트 계정 삭제 " + auth.Uid);
            Assert.IsEmpty(problems, string.Join("; ", problems));
        }

        IEnumerator Body(string mode, Task<AuthResult> la, Task<AuthResult> lb, FirebaseAuth authA, FirebaseAuth authB)
        {
            {
                Assert.IsTrue(la.Result.Ok && lb.Result.Ok, "게스트 로그인");
                Task<GatewayApi.Answer> room = GatewayApi.CreateRoom(NetConfig.CloudUrl, new System.Random());
                yield return Await(room);
                Assert.IsTrue(string.IsNullOrEmpty(room.Result.Error), room.Result.Error);
                string url = GatewayApi.WithPath(room.Result.Url, "/r/" + GatewayApi.RoomCodeOf(room.Result.Url) + "/" + mode);
                Debug.Log("[LIVE] " + mode + " room url " + url);

                GameClient a = Bot(url, "검사봇A", authA.IdToken);
                GameClient b = Bot(url, "검사봇B", authB.IdToken);
                // 방 서버는 처음 접속할 때 켜지므로 넉넉히 기다린다
                yield return WaitUntil(() => a.Welcomed && b.Welcomed, 60f);
                Assert.IsTrue(a.Welcomed && b.Welcomed, $"둘 다 입장 (A {a.RejectReason} / B {b.RejectReason})");
                Debug.Log("[LIVE] server version " + a.ServerVersion);

                yield return WaitUntil(() => Phase(a) == "playing" && Phase(b) == "playing", 60f);
                Assert.AreEqual("playing", Phase(a), "대기 → 카운트다운 → 경기 시작");
                Assert.AreEqual(mode, a.ModeState["mode"]);
                yield return new WaitForSeconds(5f);
                Assert.IsTrue(a.Welcomed && b.Welcomed && a.RejectReason == "" && b.RejectReason == "", "경기 중 연결 유지");
                Debug.Log($"[LIVE] {mode} ok, phase {Phase(a)}");
                if (!FullRound) yield break;

                // 판 끝까지: 결과 → 방 광장으로 이동 요청 → 그 광장에 다시 들어가짐
                float started = Time.realtimeSinceStartup;
                float nextLog = 0f;
                yield return WaitUntil(() =>
                {
                    if (Time.realtimeSinceStartup >= nextLog && a.LocalBody != null && b.LocalBody != null)
                    {
                        nextLog = Time.realtimeSinceStartup + 5f;
                        Debug.Log($"[LIVE-POS] {mode} {Time.realtimeSinceStartup - started:0}s a={a.LocalBody.transform.position:0.0} b={b.LocalBody.transform.position:0.0} " +
                                  $"ping={a.Controller.PingMs:0} corr={a.Controller.Corrections}/{b.Controller.Corrections} " +
                                  string.Join(" | ", (a.ModeState["board"] as List<object>) ?? new List<object>()));
                    }
                    return Phase(a) == "results";
                }, 240f);
                Assert.AreEqual("results", Phase(a), mode + ": 시간이 끝나면 결과");
                var results = a.ModeState["results"] as List<object>;
                Assert.IsNotNull(results, "결과 목록");
                Assert.AreEqual(4, results.Count, "두 명과 봇 2명이 모두 결과에 있음");
                Debug.Log($"[LIVE] {mode} results after {Time.realtimeSinceStartup - started:0}s: {MiniJson.Serialize(results)}");

                // 레이싱은 1등 완주, 협동은 3단계 성공까지 봇이 해내야 한다 (시간 종료로 끝나면 실패)
                if (mode == "racing" || mode == "coop") Assert.AreEqual(true, ((Dictionary<string, object>)results[0])["win"], mode + ": 시간 안에 완주");

                yield return WaitUntil(() => a.TransferUrl != "" && b.TransferUrl != "", 30f);
                // 게이트웨이는 "/r/코드" 와 "/r/코드/lobby" 를 같은 방 광장으로 본다
                string lobby = GatewayApi.WithPath(url, "/r/" + GatewayApi.RoomCodeOf(url)).TrimEnd('/');
                string moved = a.TransferUrl.TrimEnd('/');
                Assert.IsTrue(moved == lobby || moved == lobby + "/lobby", mode + ": 결과 뒤 방 광장으로 이동 요청 (" + moved + ")");
                string backUrl = a.TransferUrl;
                Object.Destroy(a.gameObject);
                Object.Destroy(b.gameObject);
                yield return null;
                GameClient back = Bot(backUrl, "검사봇A", authA.IdToken);
                back.BotMode = "walker";
                yield return WaitUntil(() => back.Welcomed, 60f);
                Assert.IsTrue(back.Welcomed, "광장에 다시 들어감 " + back.RejectReason);
                Assert.AreEqual("lobby", back.ModeId);
                Debug.Log($"[LIVE] {mode} back in lobby {back.MapId}");
            }
        }
    }
}
