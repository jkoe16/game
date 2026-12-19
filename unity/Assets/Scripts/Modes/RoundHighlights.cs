using System;
using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 결과 화면 하이라이트: 한 판 동안 가장 멀리 날아간 사람, 가장 많이 넘어진 사람, 다이브를 가장 많이 한 사람.
    /// 서버(또는 혼자 하기 호스트)가 매 틱 몸 상태를 알려 주고, 판이 끝나면 보여 줄 만한 것만 한 줄씩 만든다.
    /// </summary>
    public class RoundHighlights
    {
        /// <summary>이보다 짧게 날았거나 적게 넘어지고 던졌으면 하이라이트가 아니다</summary>
        public const float MinFlight = 3f;
        public const int MinKnocks = 2, MinDives = 3;
        /// <summary>한 번에 이보다 멀리 "날았다"면 떨어져서 순간이동한 것 → 세지 않는다</summary>
        const float MaxFlight = 40f;

        class Stat
        {
            public bool Stunned, Flying;
            public float Dive;
            public Vector3 FlyFrom, LastPos;
            public bool Seen;
            public float Farthest;
            public int Knocks, Dives;
        }

        readonly SortedDictionary<int, Stat> _stats = new SortedDictionary<int, Stat>();

        public void Reset() => _stats.Clear();

        /// <summary>이번 판 한 사람의 집계 (넘어진 수, 다이브 수, 가장 멀리 난 거리). 본 적 없으면 0</summary>
        public void Get(int peerId, out int knocks, out int dives, out float farthest)
        {
            knocks = dives = 0;
            farthest = 0f;
            if (!_stats.TryGetValue(peerId, out Stat s)) return;
            knocks = s.Knocks;
            dives = s.Dives;
            farthest = s.Farthest;
        }

        /// <summary>한 틱의 몸 상태. stunned = 넘어진 중, dive = PlayerBody.DiveTime</summary>
        public void Track(int peerId, Vector3 pos, bool stunned, bool onFloor, float dive)
        {
            if (!_stats.TryGetValue(peerId, out Stat s)) _stats[peerId] = s = new Stat();
            if (stunned && !s.Stunned)
            {
                s.Knocks++;
                s.Flying = true;
                s.FlyFrom = s.Seen ? s.LastPos : pos; // 넘어뜨린 틱에 이미 한 틱만큼 날아갔다 → 직전 자리부터
            }
            if (s.Flying && (onFloor || !stunned))
            {
                s.Flying = false;
                float d = new Vector2(pos.x - s.FlyFrom.x, pos.z - s.FlyFrom.z).magnitude;
                if (d <= MaxFlight) s.Farthest = Mathf.Max(s.Farthest, d);
            }
            if (dive > 0f && s.Dive <= 0f) s.Dives++;
            s.Stunned = stunned;
            s.Dive = dive;
            s.LastPos = pos;
            s.Seen = true;
        }

        /// <summary>보여 줄 줄 (없으면 빈 목록). name: 번호 → 별명. 같은 기록이면 번호가 작은 사람</summary>
        public List<string> Build(Func<int, string> name)
        {
            var lines = new List<string>();
            int flyer = Best(s => s.Farthest), knocked = Best(s => s.Knocks), diver = Best(s => s.Dives);
            if (flyer != int.MinValue && _stats[flyer].Farthest >= MinFlight)
                lines.Add($"가장 멀리 날아간 사람: {name(flyer)} ({_stats[flyer].Farthest.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}m)");
            if (knocked != int.MinValue && _stats[knocked].Knocks >= MinKnocks)
                lines.Add($"가장 많이 넘어진 사람: {name(knocked)} ({_stats[knocked].Knocks}번)");
            if (diver != int.MinValue && _stats[diver].Dives >= MinDives)
                lines.Add($"다이브 왕: {name(diver)} ({_stats[diver].Dives}번)");
            return lines;
        }

        int Best(Func<Stat, float> value)
        {
            int best = int.MinValue;
            float top = 0f;
            foreach (var kv in _stats)
            {
                float v = value(kv.Value);
                if (v > top) { top = v; best = kv.Key; }
            }
            return best;
        }
    }
}
