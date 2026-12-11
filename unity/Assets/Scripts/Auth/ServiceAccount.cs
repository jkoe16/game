using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;

namespace PartyWorld.Auth
{
    /// <summary>
    /// 게임 서버 전용: Google 서비스 계정 키(JSON)로 Firestore 액세스 토큰 발급 (JWT Bearer, RFC 7523).
    /// 키 파일은 서버 PC에만 둔다 — 저장소·게임 클라이언트에 절대 넣지 않는다.
    /// 경로: 실행 인자 --service-account=경로 또는 환경변수 GOOGLE_APPLICATION_CREDENTIALS
    /// </summary>
    public class ServiceAccount
    {
        const string Scope = "https://www.googleapis.com/auth/datastore";
        const int RefreshMarginSec = 300;

        public string ClientEmail { get; private set; } = "";
        public string ProjectId { get; private set; } = "";
        string _tokenUri = "https://oauth2.googleapis.com/token";
        string _keyId = "";
        RSA _key;
        string _accessToken = "";
        long _expiresAt;
        Task<string> _pending;

        /// <summary>오류 문장 ("" = 성공). 키 내용은 어디에도 출력하지 않는다.</summary>
        public string LoadKeyFile(string path)
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception)
            {
                return "서비스 계정 파일을 읽을 수 없습니다: " + path;
            }
            return LoadKeyJson(text);
        }

        public string LoadKeyJson(string text)
        {
            Dictionary<string, object> j = MiniJson.ParseObject(text);
            if (j == null || MiniJson.Str(j, "type") != "service_account") return "서비스 계정 JSON 형식이 아닙니다.";
            ClientEmail = MiniJson.Str(j, "client_email");
            ProjectId = MiniJson.Str(j, "project_id");
            _tokenUri = MiniJson.Str(j, "token_uri", _tokenUri);
            _keyId = MiniJson.Str(j, "private_key_id");
            _key = Jwt.RsaFromPkcs8Pem(MiniJson.Str(j, "private_key"));
            return _key == null ? "서비스 계정 비공개 키를 불러올 수 없습니다. (" + Jwt.LastKeyError + ")" : "";
        }

        /// <summary>토큰 교환에 보낼 서명된 JWT (테스트에서 확인)</summary>
        public string MakeAssertion(long now)
        {
            var header = new Dictionary<string, object> { { "alg", "RS256" }, { "typ", "JWT" }, { "kid", _keyId } };
            var claims = new Dictionary<string, object>
            {
                { "iss", ClientEmail }, { "scope", Scope }, { "aud", _tokenUri }, { "iat", now }, { "exp", now + 3600 },
            };
            return Jwt.SignRs256(header, claims, _key);
        }

        /// <summary>실패 시 ""</summary>
        public Task<string> GetAccessToken()
        {
            if (_accessToken != "" && Jwt.NowUnix < _expiresAt - RefreshMarginSec) return Task.FromResult(_accessToken);
            if (_pending != null) return _pending;
            Task<string> t = Fetch();
            if (!t.IsCompleted) _pending = t; // 바로 끝난 경우 남겨 두면 다음 호출이 옛 결과를 받는다
            return t;
        }

        async Task<string> Fetch()
        {
            try
            {
                if (_key == null) return "";
                long now = Jwt.NowUnix;
                HttpResult r = await Http.PostForm(_tokenUri, new Dictionary<string, string>
                {
                    { "grant_type", "urn:ietf:params:oauth:grant-type:jwt-bearer" },
                    { "assertion", MakeAssertion(now) },
                });
                string token = MiniJson.Str(r.Json, "access_token");
                if (!r.Ok || token == "")
                {
                    Debug.LogWarning("[DATA] service account token request failed (HTTP " + r.Code + ")");
                    return "";
                }
                _accessToken = token;
                _expiresAt = now + MiniJson.Long(r.Json, "expires_in", 3600);
                return _accessToken;
            }
            finally
            {
                _pending = null;
            }
        }
    }
}
