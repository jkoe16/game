using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.Networking;

namespace PartyWorld.Auth
{
    /// <summary>HTTP 응답. Code 0 = 네트워크 오류(연결 실패·시간 초과).</summary>
    public struct HttpResult
    {
        public long Code;
        public string Text;
        public Dictionary<string, object> Json;
        public string CacheControl;
        public bool Ok => Code >= 200 && Code < 300;
    }

    /// <summary>
    /// UnityWebRequest를 await로 쓰는 도우미 (웹·PC·휴대폰·서버 공통).
    /// 메인 스레드에서만 부른다. 웹에서는 스레드가 없으므로 Task.Run/Task.Delay를 쓰지 않는다.
    /// </summary>
    public static class Http
    {
        public const int TimeoutSec = 15;

        public static Task<HttpResult> PostJson(string url, object body, string bearer = null) =>
            Send("POST", url, MiniJson.Serialize(body), "application/json", bearer);

        public static Task<HttpResult> PostForm(string url, Dictionary<string, string> fields)
        {
            var sb = new StringBuilder();
            foreach (var kv in fields)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }
            return Send("POST", url, sb.ToString(), "application/x-www-form-urlencoded", null);
        }

        public static Task<HttpResult> Get(string url, string bearer = null) => Send("GET", url, null, null, bearer);

        public static Task<HttpResult> Send(string method, string url, string body, string contentType, string bearer)
        {
            var tcs = new TaskCompletionSource<HttpResult>();
            UnityWebRequest req;
            try
            {
                req = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = TimeoutSec };
                if (body != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    req.SetRequestHeader("Content-Type", contentType);
                }
                if (!string.IsNullOrEmpty(bearer)) req.SetRequestHeader("Authorization", "Bearer " + bearer);
            }
            catch (Exception)
            {
                tcs.SetResult(new HttpResult { Code = 0, Text = "" });
                return tcs.Task;
            }
            UnityWebRequestAsyncOperation op = req.SendWebRequest();
            op.completed += _ =>
            {
                var r = new HttpResult
                {
                    Code = req.result == UnityWebRequest.Result.ConnectionError ? 0 : req.responseCode,
                    Text = req.downloadHandler?.text ?? "",
                    CacheControl = req.GetResponseHeader("Cache-Control") ?? "",
                };
                r.Json = MiniJson.ParseObject(r.Text);
                req.Dispose();
                tcs.SetResult(r);
            };
            return tcs.Task;
        }

        /// <summary>Cache-Control: max-age=N → N초 (없으면 1시간)</summary>
        public static int MaxAge(string cacheControl)
        {
            if (string.IsNullOrEmpty(cacheControl)) return 3600;
            foreach (string part in cacheControl.Split(','))
            {
                string p = part.Trim();
                if (p.StartsWith("max-age=", StringComparison.OrdinalIgnoreCase) && int.TryParse(p.Substring(8), out int s)) return Math.Max(60, s);
            }
            return 3600;
        }
    }
}
