using PartyWorld.Maps;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 대소동 규칙: 판 이벤트 이름 → 맵의 이번 판 배율. 서버(GameMode)와 클라이언트(GameClient)가 같은 함수로 켠다.
    /// </summary>
    public static class ChaosRules
    {
        public const string LowGravity = "저중력", Slippery = "미끄러운 바닥", Gust = "돌풍", BigHead = "대왕 머리";

        /// <summary>이벤트 ev 에 맞게 맵 배율을 정한다. "" 나 다른 이벤트면 모두 기본값</summary>
        public static void Apply(GameMap map, string ev)
        {
            if (map == null) return;
            map.GravityScale = ev == LowGravity ? 0.45f : 1f;
            map.GroundGrip = ev == Slippery ? 0.12f : 1f;
            map.Gusts = ev == Gust;
            map.BigHeads = ev == BigHead;
        }
    }
}
