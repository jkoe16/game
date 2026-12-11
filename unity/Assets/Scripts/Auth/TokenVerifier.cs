using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;

namespace PartyWorld.Auth
{
    public struct VerifyResult
    {
        public bool Ok;
        public string Reason;
        public string Uid;
        public string Provider;
        public string Email;
    }

    /// <summary>
    /// 게임 서버용 Firebase ID 토큰 검증 (Firebase 공식 규칙):
    ///  - 헤더 alg == RS256, kid 가 Google 공개키 목록에 있음 → 그 키로 서명 확인
    ///  - aud == 프로젝트 ID, iss == https://securetoken.google.com/프로젝트ID,
    ///    exp 지나지 않음, iat·auth_time 미래 아님, sub(=uid) 1~128자
    /// 공개키는 Cache-Control max-age 동안 쓰고, 모르는 kid가 오면 (최소 30초 간격으로) 다시 받는다.
    /// </summary>
    public class TokenVerifier
    {
        public const int ClockSkewSec = 60;
        const float MinRefetchSec = 30f;

        readonly string _projectId;
        readonly string _jwksUrl;
        Dictionary<string, RSA> _keys = new Dictionary<string, RSA>();
        long _keysExpire;
        float _lastFetch = -MinRefetchSec;
        Task<bool> _fetching;

        public TokenVerifier(string projectId, string jwksUrl)
        {
            _projectId = projectId;
            _jwksUrl = jwksUrl;
        }

        /// <summary>테스트용: 공개키 직접 넣기 (네트워크 없이)</summary>
        public void SetStaticKeys(Dictionary<string, RSA> keys)
        {
            _keys = keys;
            _keysExpire = Jwt.NowUnix + 1000000;
        }

        public Task<bool> FetchKeys()
        {
            if (_fetching != null) return _fetching;
            Task<bool> t = DoFetch();
            if (!t.IsCompleted) _fetching = t;
            return t;
        }

        async Task<bool> DoFetch()
        {
            try
            {
                _lastFetch = Time.realtimeSinceStartup;
                HttpResult r = await Http.Get(_jwksUrl);
                if (!r.Ok || r.Json == null || !(r.Json.TryGetValue("keys", out object ks) && ks is List<object> list))
                {
                    Debug.LogWarning("[AUTH] failed to fetch Firebase public keys (HTTP " + r.Code + ")");
                    return false;
                }
                var fresh = new Dictionary<string, RSA>();
                foreach (object o in list)
                {
                    var jwk = o as Dictionary<string, object>;
                    if (MiniJson.Str(jwk, "kty") != "RSA") continue;
                    RSA key = Jwt.RsaFromJwk(MiniJson.Str(jwk, "n"), MiniJson.Str(jwk, "e"));
                    if (key != null) fresh[MiniJson.Str(jwk, "kid")] = key;
                }
                if (fresh.Count == 0) return false;
                _keys = fresh;
                _keysExpire = Jwt.NowUnix + Http.MaxAge(r.CacheControl);
                return true;
            }
            finally
            {
                _fetching = null;
            }
        }

        public async Task<VerifyResult> Verify(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > Net.NetConfig.TokenMax) return Fail("token_type");
            if (!Jwt.TrySplit(token, out Jwt.Parts jwt)) return Fail("token_format");
            if (MiniJson.Str(jwt.Header, "alg") != "RS256") return Fail("alg");
            string kid = MiniJson.Str(jwt.Header, "kid");

            long now = Jwt.NowUnix;
            if ((!_keys.ContainsKey(kid) || now >= _keysExpire) && !string.IsNullOrEmpty(_jwksUrl)
                && (now >= _keysExpire || Time.realtimeSinceStartup - _lastFetch > MinRefetchSec))
            {
                await FetchKeys();
            }
            if (!_keys.TryGetValue(kid, out RSA key)) return Fail("unknown_kid");
            if (!Jwt.VerifyRs256(jwt, key)) return Fail("signature");

            Dictionary<string, object> p = jwt.Payload;
            if (MiniJson.Str(p, "aud") != _projectId) return Fail("aud");
            if (MiniJson.Str(p, "iss") != "https://securetoken.google.com/" + _projectId) return Fail("iss");
            if (!(MiniJson.Long(p, "exp", -1) > now - ClockSkewSec)) return Fail("expired");
            if (MiniJson.Long(p, "iat", -1) > now + ClockSkewSec || MiniJson.Long(p, "auth_time", -1) > now + ClockSkewSec) return Fail("issued_in_future");
            if (MiniJson.Long(p, "iat", -1) < 0 || MiniJson.Long(p, "auth_time", -1) < 0) return Fail("iat");
            string uid = MiniJson.Str(p, "sub");
            if (uid == "" || uid.Length > 128) return Fail("sub");
            return new VerifyResult
            {
                Ok = true,
                Uid = uid,
                Provider = MiniJson.Str(MiniJson.Obj(p, "firebase"), "sign_in_provider", "unknown"),
                Email = MiniJson.Str(p, "email"),
            };
        }

        static VerifyResult Fail(string reason) => new VerifyResult { Ok = false, Reason = reason };
    }
}
