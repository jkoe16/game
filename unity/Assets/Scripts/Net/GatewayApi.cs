using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PartyWorld.Auth;

namespace PartyWorld.Net
{
    /// <summary>
    /// 클라우드 게이트웨이(server/cloud/gateway.js)와 대화: 빠른 매칭, 방 코드 확인.
    /// 게이트웨이 경로: "/" 공개 광장, "/p/2" 공개 광장 2번, "/r/K7QP" 친구 방, 뒤에 "/racing" 등 미니게임.
    /// 게이트웨이가 아닌 서버(내 PC 서버)에 물으면 실패하므로, 그때는 그냥 입력한 주소로 접속한다.
    /// </summary>
    public static class GatewayApi
    {
        public static readonly Regex RoomRe = new Regex("^[A-Z0-9]{4,8}$");
        const string CodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // 헷갈리는 0/O, 1/I 제외

        /// <summary>ws://주소:포트/경로 → http://주소:포트 (wss → https)</summary>
        public static string HttpBase(string wsUrl)
        {
            if (!Uri.TryCreate(wsUrl, UriKind.Absolute, out Uri u)) return "";
            string scheme = u.Scheme == "wss" ? "https" : u.Scheme == "ws" ? "http" : "";
            if (scheme == "") return "";
            return new UriBuilder(u) { Scheme = scheme, Path = "", Query = "" }.Uri.ToString().TrimEnd('/');
        }

        /// <summary>같은 서버의 다른 경로 (예: "/r/K7QP")</summary>
        public static string WithPath(string wsUrl, string path)
        {
            if (!Uri.TryCreate(wsUrl, UriKind.Absolute, out Uri u)) return "";
            if (string.IsNullOrEmpty(path) || path[0] != '/') path = "/" + path;
            return new UriBuilder(u) { Path = path, Query = "" }.Uri.ToString();
        }

        /// <summary>주소에 들어 있는 방 코드 ("/r/K7QP/..." → "K7QP", 없으면 "")</summary>
        public static string RoomCodeOf(string wsUrl)
        {
            if (!Uri.TryCreate(wsUrl, UriKind.Absolute, out Uri u)) return "";
            string[] parts = u.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && parts[0] == "r" && RoomRe.IsMatch(parts[1]) ? parts[1] : "";
        }

        public static string NewRoomCode(Random rng)
        {
            var c = new char[4];
            for (int i = 0; i < c.Length; i++) c[i] = CodeChars[rng.Next(CodeChars.Length)];
            return new string(c);
        }

        public struct Answer
        {
            /// <summary>게이트웨이가 답함 (false = 게이트웨이 아님/잠듦 → 입력한 주소로 그냥 접속)</summary>
            public bool Reached;
            public string Url;
            /// <summary>접속하면 안 되는 이유 ("" = 접속해도 됨)</summary>
            public string Error;
        }

        /// <summary>빠른 매칭: 자리가 남은 공개 광장 주소</summary>
        public static async Task<Answer> QuickMatch(string wsUrl)
        {
            string b = HttpBase(wsUrl);
            if (b == "") return new Answer { Url = wsUrl, Error = "서버 주소가 잘못됐어요" };
            HttpResult r = await Http.Get(b + "/api/quickmatch");
            string path = r.Ok ? MiniJson.Str(r.Json, "path") : "";
            if (path == "" || path[0] != '/') return new Answer { Url = wsUrl, Error = "" };
            return new Answer { Reached = true, Url = WithPath(wsUrl, path), Error = "" };
        }

        /// <summary>방 입장 전 확인: 없는 방·꽉 찬 방이면 이유를 돌려준다</summary>
        public static async Task<Answer> CheckRoom(string wsUrl, string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (!RoomRe.IsMatch(code)) return new Answer { Error = "방 코드는 영문·숫자 4~8자예요" };
            string url = WithPath(wsUrl, "/r/" + code);
            HttpResult r = await Http.Get(HttpBase(wsUrl) + "/api/room/" + code);
            if (!r.Ok || r.Json == null) return new Answer { Url = url, Error = "" }; // 서버가 잠들어 있음 → 그냥 접속 (깨우는 중)
            if (!(r.Json.TryGetValue("exists", out object ex) && ex is bool e && e)) return new Answer { Reached = true, Error = "방을 찾을 수 없어요. 코드를 확인해 주세요" };
            if (r.Json.TryGetValue("full", out object fu) && fu is bool f && f) return new Answer { Reached = true, Error = "방이 꽉 찼어요" };
            return new Answer { Reached = true, Url = url, Error = "" };
        }

        /// <summary>새 방: 쓰지 않는 코드를 골라 주소를 만든다</summary>
        public static async Task<Answer> CreateRoom(string wsUrl, Random rng)
        {
            string b = HttpBase(wsUrl);
            for (int i = 0; i < 6; i++)
            {
                string code = NewRoomCode(rng);
                HttpResult r = await Http.Get(b + "/api/room/" + code);
                if (!r.Ok || r.Json == null) return new Answer { Error = "방 만들기는 클라우드 서버(게이트웨이)에서만 돼요" };
                bool exists = r.Json.TryGetValue("exists", out object ex) && ex is bool e && e;
                bool can = r.Json.TryGetValue("can_create", out object cc) && cc is bool c && c;
                if (!can) return new Answer { Reached = true, Error = "지금은 서버가 바빠요. 잠시 뒤 다시 해 주세요" };
                if (!exists) return new Answer { Reached = true, Url = WithPath(wsUrl, "/r/" + code), Error = "" };
            }
            return new Answer { Reached = true, Error = "방 코드를 만들지 못했어요. 다시 해 주세요" };
        }
    }
}
