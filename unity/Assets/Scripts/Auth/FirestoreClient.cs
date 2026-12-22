using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;

namespace PartyWorld.Auth
{
    public struct DocResult
    {
        public bool Ok;
        public long Status;
        public string Error;
        public Dictionary<string, object> Data;
    }

    /// <summary>
    /// Firestore REST 클라이언트. 토큰을 주는 함수만 바꿔 끼우면 클라이언트(로그인 사용자, 보안 규칙 적용)와
    /// 서버(서비스 계정, 규칙 우회) 모두 쓴다. 값 형식: string, long/int, double, bool, map, list, null, timestamp(DateTime).
    /// </summary>
    public class FirestoreClient
    {
        readonly string _projectId;
        readonly string _baseUrl;
        readonly Func<Task<string>> _token;

        public FirestoreClient(string projectId, Func<Task<string>> tokenProvider, string baseUrl = "https://firestore.googleapis.com/v1")
        {
            _projectId = projectId;
            _token = tokenProvider;
            _baseUrl = baseUrl;
        }

        public string DocName(string path) => $"projects/{_projectId}/databases/(default)/documents/{path}";

        /// <summary>문서 읽기. 없으면 Ok=false, Status=404</summary>
        public async Task<DocResult> GetDoc(string path)
        {
            DocResult r = await Call("GET", "/" + DocName(path), null);
            if (r.Ok) r.Data = DecodeFields(MiniJson.Obj(r.Data, "fields"));
            return r;
        }

        /// <summary>지정 필드만 만들기/고치기 (updateMask). 문서가 없으면 만든다.</summary>
        public Task<DocResult> SetFields(string path, Dictionary<string, object> fields)
        {
            var q = new StringBuilder();
            foreach (string k in fields.Keys)
            {
                q.Append(q.Length == 0 ? "?" : "&").Append("updateMask.fieldPaths=").Append(Uri.EscapeDataString(k));
            }
            string body = MiniJson.Serialize(new Dictionary<string, object> { { "fields", EncodeFields(fields) } });
            return Call("PATCH", "/" + DocName(path) + q, body);
        }

        /// <summary>원자적 증가 + 서버 시각 기록 (문서가 없으면 만든다)</summary>
        public Task<DocResult> Increment(string path, Dictionary<string, long> increments, IEnumerable<string> serverTimeFields = null) =>
            UpdateAndIncrement(path, new Dictionary<string, object>(), increments, serverTimeFields);

        /// <summary>지정 필드 고치기 + 원자적 증가 + 서버 시각을 한 번의 쓰기로 (둘 다 되거나 둘 다 안 된다)</summary>
        public Task<DocResult> UpdateAndIncrement(string path, Dictionary<string, object> fields, Dictionary<string, long> increments, IEnumerable<string> serverTimeFields = null)
        {
            string body = CommitBody(DocName(path), fields, increments, serverTimeFields);
            return Call("POST", $"/projects/{_projectId}/databases/(default)/documents:commit", body);
        }

        /// <summary>field 가 큰 문서부터 count 개. 컬렉션이 없으면 빈 목록, 실패하면 null</summary>
        public async Task<List<Dictionary<string, object>>> ListTop(string collection, string field, int count)
        {
            DocResult r = await Call("GET", $"/{DocName(collection)}?pageSize={count}&orderBy={Uri.EscapeDataString(field + " desc")}", null);
            if (!r.Ok) return null;
            var list = new List<Dictionary<string, object>>();
            if (r.Data.TryGetValue("documents", out object o) && o is List<object> docs)
            {
                foreach (object d in docs) list.Add(DecodeFields(MiniJson.Obj(d as Dictionary<string, object>, "fields")));
            }
            return list;
        }

        /// <summary>documents:commit 본문: 쓰기 하나에 필드(updateMask)와 증가·서버 시각(updateTransforms)</summary>
        public static string CommitBody(string docName, Dictionary<string, object> fields, Dictionary<string, long> increments, IEnumerable<string> serverTimeFields)
        {
            var transforms = new List<object>();
            foreach (var kv in increments)
            {
                transforms.Add(new Dictionary<string, object> { { "fieldPath", kv.Key }, { "increment", EncodeValue(kv.Value) } });
            }
            if (serverTimeFields != null)
            {
                foreach (string f in serverTimeFields)
                {
                    transforms.Add(new Dictionary<string, object> { { "fieldPath", f }, { "setToServerValue", "REQUEST_TIME" } });
                }
            }
            var mask = new List<object>();
            foreach (string k in fields.Keys) mask.Add(k);
            var write = new Dictionary<string, object>
            {
                { "update", new Dictionary<string, object> { { "name", docName }, { "fields", EncodeFields(fields) } } },
                { "updateMask", new Dictionary<string, object> { { "fieldPaths", mask } } },
                { "updateTransforms", transforms },
            };
            return MiniJson.Serialize(new Dictionary<string, object> { { "writes", new List<object> { write } } });
        }

        async Task<DocResult> Call(string method, string pathAndQuery, string body)
        {
            string token = _token != null ? await _token() : "";
            if (string.IsNullOrEmpty(token)) return new DocResult { Ok = false, Status = 401, Error = "no_token" };
            HttpResult r = await Http.Send(method, _baseUrl + pathAndQuery, body, "application/json", token);
            string err = "";
            if (!r.Ok)
            {
                Dictionary<string, object> e = MiniJson.Obj(r.Json, "error");
                err = e != null ? MiniJson.Str(e, "status", MiniJson.Str(e, "message")) : (r.Code == 0 ? "network" : "HTTP_" + r.Code);
            }
            return new DocResult { Ok = r.Ok, Status = r.Code, Error = err, Data = r.Json ?? new Dictionary<string, object>() };
        }

        // ------------------------------------------------------------------ 값 변환

        public static Dictionary<string, object> EncodeFields(Dictionary<string, object> fields)
        {
            var o = new Dictionary<string, object>();
            foreach (var kv in fields) o[kv.Key] = EncodeValue(kv.Value);
            return o;
        }

        public static Dictionary<string, object> EncodeValue(object v)
        {
            switch (v)
            {
                case null: return new Dictionary<string, object> { { "nullValue", null } };
                case string s: return new Dictionary<string, object> { { "stringValue", s } };
                case bool b: return new Dictionary<string, object> { { "booleanValue", b } };
                case int i: return new Dictionary<string, object> { { "integerValue", i.ToString(CultureInfo.InvariantCulture) } };
                case long l: return new Dictionary<string, object> { { "integerValue", l.ToString(CultureInfo.InvariantCulture) } };
                case float f: return new Dictionary<string, object> { { "doubleValue", (double)f } };
                case double d: return new Dictionary<string, object> { { "doubleValue", d } };
                case DateTime t: return new Dictionary<string, object> { { "timestampValue", t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) } };
                case Dictionary<string, object> m:
                    return new Dictionary<string, object> { { "mapValue", new Dictionary<string, object> { { "fields", EncodeFields(m) } } } };
                case System.Collections.IEnumerable list:
                    var values = new List<object>();
                    foreach (object item in list) values.Add(EncodeValue(item));
                    return new Dictionary<string, object> { { "arrayValue", new Dictionary<string, object> { { "values", values } } } };
                default: return new Dictionary<string, object> { { "stringValue", Convert.ToString(v, CultureInfo.InvariantCulture) } };
            }
        }

        public static Dictionary<string, object> DecodeFields(Dictionary<string, object> fields)
        {
            var o = new Dictionary<string, object>();
            if (fields == null) return o;
            foreach (var kv in fields) o[kv.Key] = DecodeValue(kv.Value as Dictionary<string, object>);
            return o;
        }

        public static object DecodeValue(Dictionary<string, object> v)
        {
            if (v == null) return null;
            if (v.TryGetValue("stringValue", out object s)) return s as string;
            if (v.TryGetValue("integerValue", out object i)) return MiniJson.Long(v, "integerValue");
            if (v.TryGetValue("doubleValue", out object d)) return d is long dl ? dl : Convert.ToDouble(d, CultureInfo.InvariantCulture);
            if (v.TryGetValue("booleanValue", out object b)) return b is bool bb && bb;
            if (v.TryGetValue("timestampValue", out object t))
            {
                return DateTime.TryParse(t as string, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt) ? (object)dt : null;
            }
            if (v.TryGetValue("mapValue", out object m)) return DecodeFields(MiniJson.Obj(m as Dictionary<string, object>, "fields"));
            if (v.TryGetValue("arrayValue", out object a))
            {
                var list = new List<object>();
                if ((a as Dictionary<string, object>)?.TryGetValue("values", out object vals) == true && vals is List<object> items)
                {
                    foreach (object item in items) list.Add(DecodeValue(item as Dictionary<string, object>));
                }
                return list;
            }
            return null;
        }
    }
}
