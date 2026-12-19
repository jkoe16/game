using System.Collections.Generic;
using PartyWorld.Auth;

namespace PartyWorld.Game
{
    /// <summary>결과 화면에서 응원 포즈를 할 사람: phase 가 results 일 때 win 이 true 인 줄의 peer_id</summary>
    public static class ResultPoses
    {
        public static HashSet<long> Winners(Dictionary<string, object> modeState)
        {
            var set = new HashSet<long>();
            if (modeState == null || MiniJson.Str(modeState, "phase") != "results") return set;
            if (!modeState.TryGetValue("results", out object ro) || !(ro is List<object> rows)) return set;
            foreach (object o in rows)
            {
                if (!(o is Dictionary<string, object> r) || !r.ContainsKey("peer_id")) continue;
                if (r.TryGetValue("win", out object w) && w is bool win && win) set.Add(MiniJson.Long(r, "peer_id"));
            }
            return set;
        }
    }
}
