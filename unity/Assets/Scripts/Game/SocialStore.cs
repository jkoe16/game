using System.Collections.Generic;
using System.Threading.Tasks;
using PartyWorld.Auth;

namespace PartyWorld.Game
{
    /// <summary>
    /// 친구·랭킹·공동 목표·신고 저장소. 게임 서버만 읽고 쓴다 (클라이언트는 이 문서들에 직접 닿지 못한다 → 보안 규칙을 바꿀 필요가 없다).
    /// 시험에서는 가짜로 바꿔 끼운다.
    ///   stats/{uid}.friends     [{uid, nick}]  서로 받아들인 친구
    ///   presence/{uid}          {nick, mode, room, at}  접속 중 표시 (at = 유닉스 초)
    ///   rank_{주}/{uid}         {nick, xp}
    ///   community/{주}          {rounds}
    ///   reports/{번호}          신고 (Firebase 콘솔에서 확인)
    /// </summary>
    public interface ISocialStore
    {
        Task<DocResult> Read(string path);
        Task<DocResult> Write(string path, Dictionary<string, object> fields);
        Task<DocResult> Add(string path, Dictionary<string, object> fields, Dictionary<string, long> increments);
        /// <summary>field 가 큰 문서부터 count 개 (실패하면 null)</summary>
        Task<List<Dictionary<string, object>>> Top(string collection, string field, int count);
    }

    public sealed class FirestoreSocialStore : ISocialStore
    {
        readonly FirestoreClient _fs;
        public FirestoreSocialStore(FirestoreClient fs) { _fs = fs; }
        public Task<DocResult> Read(string path) => _fs.GetDoc(path);
        public Task<DocResult> Write(string path, Dictionary<string, object> fields) => _fs.SetFields(path, fields);
        public Task<DocResult> Add(string path, Dictionary<string, object> fields, Dictionary<string, long> increments) =>
            _fs.UpdateAndIncrement(path, fields, increments);
        public Task<List<Dictionary<string, object>>> Top(string collection, string field, int count) => _fs.ListTop(collection, field, count);
    }

    /// <summary>친구 한 명</summary>
    public sealed class Friend
    {
        public string Uid = "", Nick = "";

        public static List<Friend> FromList(object list)
        {
            var r = new List<Friend>();
            if (!(list is List<object> rows)) return r;
            foreach (object o in rows)
            {
                if (!(o is Dictionary<string, object> m)) continue;
                string uid = MiniJson.Str(m, "uid");
                if (uid != "" && !r.Exists(f => f.Uid == uid)) r.Add(new Friend { Uid = uid, Nick = MiniJson.Str(m, "nick") });
            }
            return r;
        }

        public static List<object> ToList(List<Friend> friends)
        {
            var r = new List<object>();
            foreach (Friend f in friends) r.Add(new Dictionary<string, object> { { "uid", f.Uid }, { "nick", f.Nick } });
            return r;
        }
    }
}
