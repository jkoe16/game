using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using NUnit.Framework;
using PartyWorld.Auth;

namespace PartyWorld.Tests
{
    /// <summary>로그인·기록 부품 (네트워크 없이): JSON, JWT 서명 확인 규칙, 서비스 계정 서명, Firestore 값 변환, 레벨 계산</summary>
    public class AuthTests
    {
        const string Project = "test-project";

        static RSA _key;
        static RSA Key => _key ?? (_key = RSA.Create(2048));

        static string MakeToken(Dictionary<string, object> overrides = null, string kid = "k1", RSA signWith = null, string alg = "RS256")
        {
            long now = Jwt.NowUnix;
            var claims = new Dictionary<string, object>
            {
                { "aud", Project }, { "iss", "https://securetoken.google.com/" + Project }, { "sub", "uid123" },
                { "iat", now - 10 }, { "auth_time", now - 10 }, { "exp", now + 3600 },
                { "firebase", new Dictionary<string, object> { { "sign_in_provider", "anonymous" } } },
            };
            if (overrides != null) foreach (var kv in overrides) claims[kv.Key] = kv.Value;
            return Jwt.SignRs256(new Dictionary<string, object> { { "alg", alg }, { "kid", kid } }, claims, signWith ?? Key);
        }

        static VerifyResult Verify(string token)
        {
            var v = new TokenVerifier(Project, "");
            v.SetStaticKeys(new Dictionary<string, RSA> { { "k1", Key } });
            Task<VerifyResult> t = v.Verify(token);
            Assert.IsTrue(t.IsCompleted, "공개키가 있으면 기다리지 않음");
            return t.Result;
        }

        [Test]
        public void MiniJsonRoundTrip()
        {
            var d = MiniJson.ParseObject("{\"a\":1,\"b\":[true,null,2.5],\"c\":{\"d\":\"한글\\n\\u0041\"},\"big\":12345678901}");
            Assert.AreEqual(1L, d["a"]);
            Assert.AreEqual(2.5, ((List<object>)d["b"])[2]);
            Assert.AreEqual("한글\nA", MiniJson.Str(MiniJson.Obj(d, "c"), "d"));
            Assert.AreEqual(12345678901L, MiniJson.Long(d, "big"));
            var back = MiniJson.ParseObject(MiniJson.Serialize(d));
            Assert.AreEqual("한글\nA", MiniJson.Str(MiniJson.Obj(back, "c"), "d"));
            Assert.IsNull(MiniJson.Parse("{\"a\":}"));
            Assert.IsNull(MiniJson.Parse("[1,2"));
            Assert.IsNull(MiniJson.Parse("{} extra"));
        }

        [Test]
        public void ValidTokenIsAccepted()
        {
            VerifyResult r = Verify(MakeToken());
            Assert.IsTrue(r.Ok, r.Reason);
            Assert.AreEqual("uid123", r.Uid);
            Assert.AreEqual("anonymous", r.Provider);
        }

        [Test]
        public void BadTokensAreRejected()
        {
            long now = Jwt.NowUnix;
            Assert.AreEqual("token_type", Verify("").Reason);
            Assert.AreEqual("token_format", Verify("abc.def").Reason);
            Assert.AreEqual("alg", Verify(MakeToken(alg: "HS256")).Reason);
            Assert.AreEqual("unknown_kid", Verify(MakeToken(kid: "other")).Reason);
            Assert.AreEqual("signature", Verify(MakeToken(signWith: RSA.Create(2048))).Reason, "다른 키로 서명");
            Assert.AreEqual("aud", Verify(MakeToken(new Dictionary<string, object> { { "aud", "other-project" } })).Reason);
            Assert.AreEqual("iss", Verify(MakeToken(new Dictionary<string, object> { { "iss", "https://evil" } })).Reason);
            Assert.AreEqual("expired", Verify(MakeToken(new Dictionary<string, object> { { "exp", now - 120 } })).Reason);
            Assert.AreEqual("issued_in_future", Verify(MakeToken(new Dictionary<string, object> { { "iat", now + 600 } })).Reason);
            Assert.AreEqual("sub", Verify(MakeToken(new Dictionary<string, object> { { "sub", "" } })).Reason);

            // 내용을 바꿔치기한 토큰 (서명은 그대로)
            string good = MakeToken();
            string[] p = good.Split('.');
            string forged = Jwt.B64UrlEncode(System.Text.Encoding.UTF8.GetBytes(
                MiniJson.Serialize(new Dictionary<string, object> { { "aud", Project }, { "sub", "admin" } })));
            Assert.AreEqual("signature", Verify(p[0] + "." + forged + "." + p[2]).Reason);
        }

        [Test]
        public void ServiceAccountSignsAssertion()
        {
            RSA rsa = RSA.Create(2048);
            string pem = "-----BEGIN PRIVATE KEY-----\n" + System.Convert.ToBase64String(Pkcs8(rsa.ExportParameters(true))) + "\n-----END PRIVATE KEY-----\n";
            string json = MiniJson.Serialize(new Dictionary<string, object>
            {
                { "type", "service_account" }, { "project_id", Project }, { "private_key_id", "kid9" },
                { "private_key", pem }, { "client_email", "svc@test.iam.gserviceaccount.com" },
            });
            var sa = new ServiceAccount();
            Assert.AreEqual("", sa.LoadKeyJson(json));
            Assert.AreEqual(Project, sa.ProjectId);
            string assertion = sa.MakeAssertion(Jwt.NowUnix);
            Assert.IsTrue(Jwt.TrySplit(assertion, out Jwt.Parts parts));
            Assert.IsTrue(Jwt.VerifyRs256(parts, rsa), "서비스 계정 키로 서명됨");
            Assert.AreEqual("svc@test.iam.gserviceaccount.com", MiniJson.Str(parts.Payload, "iss"));
            Assert.AreEqual("kid9", MiniJson.Str(parts.Header, "kid"));
            Assert.AreNotEqual("", new ServiceAccount().LoadKeyJson("{\"type\":\"user\"}"), "서비스 계정이 아니면 거부");
        }

        [Test]
        public void FirestoreValuesRoundTrip()
        {
            var fields = new Dictionary<string, object>
            {
                { "nickname", "토끼" }, { "n", 42 }, { "x", 1.5 }, { "ok", true },
                { "appearance", new Dictionary<string, object> { { "color", 3 }, { "hat", 7 } } },
                { "list", new List<object> { "a", 2L } },
            };
            string wire = MiniJson.Serialize(FirestoreClient.EncodeFields(fields));
            StringAssert.Contains("\"integerValue\":\"42\"", wire, "정수는 문자열로 보냄 (Firestore 규칙)");
            var back = FirestoreClient.DecodeFields(MiniJson.ParseObject(wire));
            Assert.AreEqual("토끼", back["nickname"]);
            Assert.AreEqual(42L, back["n"]);
            Assert.AreEqual(1.5, back["x"]);
            Assert.AreEqual(true, back["ok"]);
            Assert.AreEqual(7L, MiniJson.Long(MiniJson.Obj(back, "appearance"), "hat"));
            Assert.AreEqual(2, ((List<object>)back["list"]).Count);
        }

        [Test]
        public void CommitCarriesFieldsAndIncrementsTogether()
        {
            // 오늘의 미션 진행과 경험치는 한 번의 쓰기로 (둘 다 되거나 둘 다 안 되거나)
            var fields = new Dictionary<string, object>
            {
                { "daily", new Dictionary<string, object> { { "day", "2026-12-19" }, { "p", new List<object> { 1L, 0L, 0L } }, { "c", new List<object> { false, false, false } } } },
            };
            var inc = new Dictionary<string, long> { { "xp", 80 }, { "matches", 1 } };
            string body = FirestoreClient.CommitBody("projects/p/databases/(default)/documents/stats/u1", fields, inc, new[] { "lastMatch" });
            var writes = (List<object>)MiniJson.ParseObject(body)["writes"];
            Assert.AreEqual(1, writes.Count, "쓰기 한 번");
            var w = (Dictionary<string, object>)writes[0];
            var mask = (List<object>)MiniJson.Obj(w, "updateMask")["fieldPaths"];
            CollectionAssert.AreEqual(new object[] { "daily" }, mask);
            Assert.IsNotNull(MiniJson.Obj(MiniJson.Obj(MiniJson.Obj(w, "update"), "fields"), "daily")?["mapValue"]);
            string transforms = MiniJson.Serialize(w["updateTransforms"]);
            StringAssert.Contains("\"fieldPath\":\"xp\"", transforms);
            StringAssert.Contains("\"integerValue\":\"80\"", transforms);
            StringAssert.Contains("\"fieldPath\":\"matches\"", transforms);
            StringAssert.Contains("lastMatch", transforms);
        }

        [Test]
        public void LevelsAndAppearance()
        {
            Assert.AreEqual(1, Progression.LevelForXp(0));
            Assert.AreEqual(2, Progression.LevelForXp(40));
            Assert.AreEqual(3, Progression.LevelForXp(160));
            Assert.AreEqual(10, Progression.LevelForXp(3240));
            Assert.AreEqual(0.5f, Progression.Progress(100), 0.01f);
            Assert.AreEqual(16, Appearance.BodyColors.Length, "Firestore 규칙 color < 16");
            Assert.AreEqual(16, Appearance.ColorNames.Length);
            Assert.AreEqual(12, Appearance.HatNames.Length, "Firestore 규칙 hat < 12");
            Assert.AreEqual(12, Player.CharacterRig.Hats.Length, "모자 모양 수");
            Assert.AreEqual(0, Appearance.SanitizeColor(16));
            Assert.AreEqual(0, Appearance.SanitizeHat(-1));
        }

        [Test]
        public void LevelRewardsUnlockInOrder()
        {
            for (int i = 0; i < 12; i++) Assert.AreEqual(1, Appearance.ColorLevel(i), "원래 있던 색은 누구나");
            for (int i = 0; i < 8; i++) Assert.AreEqual(1, Appearance.HatLevel(i), "원래 있던 모자는 누구나");
            Assert.AreEqual(0, Appearance.AllowedHat(8, 2), "Lv 3 보상을 Lv 2가 쓰면 기본값");
            Assert.AreEqual(8, Appearance.AllowedHat(8, 3));
            Assert.AreEqual(0, Appearance.AllowedColor(15, 7));
            Assert.AreEqual(15, Appearance.AllowedColor(15, 8));
            Assert.AreEqual(2, Appearance.NextRewardLevel(1));
            Assert.AreEqual(10, Appearance.NextRewardLevel(8));
            Assert.AreEqual(0, Appearance.NextRewardLevel(10), "보상 끝");
            StringAssert.Contains("파티 모자", Appearance.RewardAt(3));
            Assert.AreEqual("", Appearance.RewardAt(9));
        }

        [Test]
        public void EmailCheck()
        {
            Assert.IsTrue(FirebaseAuth.LooksLikeEmail("a@b.co"));
            Assert.IsFalse(FirebaseAuth.LooksLikeEmail("a@b"));
            Assert.IsFalse(FirebaseAuth.LooksLikeEmail("@b.co"));
            Assert.IsFalse(FirebaseAuth.Err("WEAK_PASSWORD").Ok);
            Assert.AreEqual("비밀번호는 6자 이상이어야 합니다.", FirebaseAuth.Err("WEAK_PASSWORD").Error);
        }

        // ------------------------------------------------------------------ 시험용 PKCS#8 만들기 (Mono에는 내보내기가 없음)

        static byte[] Pkcs8(RSAParameters k)
        {
            byte[] rsaKey = Der(0x30, Concat(DerInt(new byte[] { 0 }), DerInt(k.Modulus), DerInt(k.Exponent), DerInt(k.D),
                DerInt(k.P), DerInt(k.Q), DerInt(k.DP), DerInt(k.DQ), DerInt(k.InverseQ)));
            byte[] algId = { 0x30, 0x0d, 0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01, 0x05, 0x00 };
            return Der(0x30, Concat(DerInt(new byte[] { 0 }), algId, Der(0x04, rsaKey)));
        }

        static byte[] DerInt(byte[] v) => Der(0x02, (v[0] & 0x80) != 0 ? Concat(new byte[] { 0 }, v) : v);

        static byte[] Der(byte tag, byte[] body)
        {
            var o = new List<byte> { tag };
            int n = body.Length;
            if (n < 0x80) o.Add((byte)n);
            else if (n < 0x100) { o.Add(0x81); o.Add((byte)n); }
            else { o.Add(0x82); o.Add((byte)(n >> 8)); o.Add((byte)n); }
            o.AddRange(body);
            return o.ToArray();
        }

        static byte[] Concat(params byte[][] parts)
        {
            var o = new List<byte>();
            foreach (byte[] p in parts) o.AddRange(p);
            return o.ToArray();
        }
    }
}
