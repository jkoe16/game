using System.Collections;
using System.Threading.Tasks;
using NUnit.Framework;
using PartyWorld.Auth;
using PartyWorld.Game;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 실제 Firebase(config/firebase.cfg 프로젝트)로 확인: 게스트 로그인 → Firebase 모드 서버가 토큰 서명 확인 →
    /// 같은 계정 두 번째 접속은 첫 번째를 내보냄 → 가짜 토큰은 거절. 끝나면 테스트용 게스트 계정을 지운다.
    /// 인터넷이 필요하다. Firebase 설정이 없으면 건너뛴다.
    /// </summary>
    [Category("Live")]
    public class FirebaseLivePlayTests
    {
        static IEnumerator Await<T>(Task<T> t, float seconds = 20f)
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

        GameClient Client(GameServer server, string nick, string token)
        {
            var c = new GameObject("Client " + nick).AddComponent<GameClient>();
            c.Url = $"ws://127.0.0.1:{server.ListeningPort}/";
            c.Nickname = nick;
            c.Token = token;
            c.BotMode = "walker";
            c.ShareServerMap = true;
            return c;
        }

        [UnityTest]
        public IEnumerator GuestLoginIsVerifiedByServerAndOneSessionPerAccount()
        {
            if (!FirebaseConfig.Default.IsReady) Assert.Ignore("Firebase 설정 없음");
            var auth = new FirebaseAuth(FirebaseConfig.Default) { PersistSession = false };
            Task<AuthResult> login = auth.SignInAnonymous();
            yield return Await(login);
            Assert.IsTrue(login.Result.Ok, login.Result.Error);
            Assert.IsTrue(auth.IsAnonymous);

            var server = new GameObject("GameServer").AddComponent<GameServer>();
            server.Port = 0;
            server.AuthMode = "firebase";
            Assert.IsTrue(server.StartServer());
            try
            {
                GameClient fake = Client(server, "가짜", "dev-guest");
                yield return WaitUntil(() => fake.RejectReason != "", 20f);
                Assert.AreEqual("auth_failed", fake.RejectReason, "가짜 토큰 거절");

                GameClient a = Client(server, "첫번째", auth.IdToken);
                yield return WaitUntil(() => a.Welcomed, 20f);
                Assert.IsTrue(a.Welcomed, "진짜 토큰은 입장 (" + server.Report() + ")");

                GameClient b = Client(server, "두번째", auth.IdToken);
                yield return WaitUntil(() => b.Welcomed && a.RejectReason != "", 20f);
                Assert.IsTrue(b.Welcomed);
                Assert.AreEqual("logged_in_elsewhere", a.RejectReason, "같은 계정 먼저 접속한 쪽은 나감");
                yield return new WaitForSeconds(0.5f);
                Assert.AreEqual(1, server.PlayerCount);
            }
            finally
            {
                foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                {
                    if (go.transform.parent == null) Object.Destroy(go);
                }
            }
            Task<AuthResult> del = auth.DeleteAccount();
            yield return Await(del);
            Assert.IsTrue(del.Result.Ok, "테스트 계정 삭제: " + del.Result.Error);
        }
    }
}
