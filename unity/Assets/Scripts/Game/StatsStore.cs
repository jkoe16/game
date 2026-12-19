using System.Collections.Generic;
using System.Threading.Tasks;
using PartyWorld.Auth;

namespace PartyWorld.Game
{
    /// <summary>서버가 쓰는 플레이 기록(stats/{uid}) 읽기·저장. 시험에서는 가짜로 바꿔 끼운다</summary>
    public interface IStatsStore
    {
        Task<DocResult> Read(string uid);
        /// <summary>한 판 기록: fields(예: daily)와 증가값(경기 수·경험치…)을 한 번의 쓰기로</summary>
        Task<DocResult> SaveRound(string uid, Dictionary<string, object> fields, Dictionary<string, long> increments);
    }

    public sealed class FirestoreStatsStore : IStatsStore
    {
        readonly FirestoreClient _fs;
        public FirestoreStatsStore(FirestoreClient fs) { _fs = fs; }
        public Task<DocResult> Read(string uid) => _fs.GetDoc("stats/" + uid);
        public Task<DocResult> SaveRound(string uid, Dictionary<string, object> fields, Dictionary<string, long> increments) =>
            _fs.UpdateAndIncrement("stats/" + uid, fields, increments, new[] { "lastMatch" });
    }
}
