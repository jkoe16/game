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

        /// <summary>틱 tick 에 밀치기를 쓸 수 있는지 (타일 게임은 소개 시간에 막는다). 서버·클라이언트 공통</summary>
        public virtual bool ShoveOpen(int tick) => true;
    }
}
