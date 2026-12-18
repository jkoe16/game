using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 이번 판 대소동 규칙이 바꾸는 값 (ChaosRules.Apply 가 켠다). 서버와 내 화면 예측이 같은 값을 쓴다:
    /// 서버는 판 이벤트를 정할 때, 클라이언트는 모드 상태의 extra.event 를 받을 때.
    /// </summary>
    public abstract partial class GameMap
    {
        /// <summary>중력 배율 (저중력 0.45)</summary>
        public float GravityScale = 1f;
        /// <summary>땅 가속·감속 배율 (미끄러운 바닥 0.12)</summary>
        public float GroundGrip = 1f;
        /// <summary>돌풍 이벤트 중인지</summary>
        public bool Gusts;
        /// <summary>대왕 머리 이벤트 중인지 (화면만)</summary>
        public bool BigHeads;

        // 돌풍 시각표: 판 시작(RoundStartTick) 6초 뒤 첫 돌풍, 그 뒤 7초마다 1.5초 동안 7 m/s.
        // 방향은 판 시작 틱과 돌풍 번호로 정해서 서버와 화면이 같다. 예고는 부는 1.2초 전부터 (HUD).
        const float GustFirstSec = 6f, GustEverySec = 7f, GustLenSec = 1.5f, GustSpeed = 7f;
        public const float GustWarnSec = 1.2f;

        int GustStartTick(int k) => RoundStartTick + Mathf.RoundToInt((GustFirstSec + k * GustEverySec) * 60f);

        /// <summary>k 번째 돌풍 방향 (Unity, 수평 단위 벡터)</summary>
        Vector3 GustDir(int k)
        {
            float a = (float)(new System.Random(RoundStartTick * 31 + k).NextDouble() * Mathf.PI * 2.0);
            return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
        }

        /// <summary>틱 tick 이 속한(또는 다음) 돌풍 번호. 돌풍 이벤트가 아니면 -1</summary>
        int GustIndex(int tick)
        {
            if (!Gusts || RoundStartTick <= 0) return -1;
            float t = (tick - RoundStartTick) / 60f - GustFirstSec;
            return t < 0f ? 0 : Mathf.FloorToInt(t / GustEverySec);
        }

        /// <summary>돌풍 이벤트 바람 (Unity 좌표, m/s). 꺼져 있거나 바람이 쉬는 동안 zero</summary>
        public Vector3 EventGustAt(int tick)
        {
            int k = GustIndex(tick);
            if (k < 0) return Vector3.zero;
            int start = GustStartTick(k);
            return tick >= start && tick < start + Mathf.RoundToInt(GustLenSec * 60f) ? GustDir(k) * GustSpeed : Vector3.zero;
        }

        /// <summary>지금 불거나 다음에 불 돌풍의 방향 (예고 화살표용). 돌풍 이벤트가 아니면 zero</summary>
        public Vector3 EventGustDir(int tick)
        {
            int start = NextEventGustTick(tick);
            return start < 0 ? Vector3.zero : GustDir(GustIndex(start));
        }

        /// <summary>지금 불고 있거나 다음에 불 돌풍의 시작 틱 (예고용). 돌풍 이벤트가 아니면 -1</summary>
        public int NextEventGustTick(int tick)
        {
            int k = GustIndex(tick);
            if (k < 0) return -1;
            int start = GustStartTick(k);
            return tick < start + Mathf.RoundToInt(GustLenSec * 60f) ? start : GustStartTick(k + 1);
        }

        /// <summary>틱 tick 에 밀치기를 쓸 수 있는지 (타일 게임은 소개 시간에 막는다). 서버·클라이언트 공통</summary>
        public virtual bool ShoveOpen(int tick) => true;
    }
}
