using System.Collections;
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

        [UnityTest]
        public IEnumerator TwoPlayersStartMinigamesOnLiveServer([Values("obstacle_race", "survival", "racing", "coop", "party")] string mode)
        {
            if (!FirebaseConfig.Default.IsReady) Assert.Ignore("Firebase 설정 없음");
            var authA = new FirebaseAuth(FirebaseConfig.Default) { PersistSession = false };
            var authB = new FirebaseAuth(FirebaseConfig.Default) { PersistSession = false };
            Task<AuthResult> la = authA.SignInAnonymous();
            yield return Await(la);
            Task<AuthResult> lb = authB.SignInAnonymous();
            yield return Await(lb);
            try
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
            }
            finally
            {
                foreach (var go in Object.FindObjectsByType<GameObject>())
                {
                    if (go.transform.parent == null) Object.Destroy(go);
                }
            }
            Task<AuthResult> da = authA.DeleteAccount();
            yield return Await(da);
            Task<AuthResult> db = authB.DeleteAccount();
            yield return Await(db);
            Assert.IsTrue(da.Result.Ok && db.Result.Ok, "테스트 계정 삭제");
        }
    }
}
