using System.Collections.Generic;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 별똥별 피하기: 바닥에 그림자가 생기고 잠시 뒤 별똥별이 떨어진다. 맞으면 멀리 날아가고, 섬에서 떨어지면 탈락.
    /// 떨어질 자리와 때는 맵(MeteorMap)이 씨앗으로 계산해 서버와 화면이 같다. 맞았는지는 서버가 정한다.
    /// </summary>
    public class MeteorMode : LastStandingMode
    {
        int _next;

        public MeteorMode() { RoundTicks = 75 * 60; }

        public override string ModeId => "meteor";
        public override string Title => "별똥별 피하기";
        public override string RulesText => "바닥의 그림자를 보고 피해요! 별똥별에 맞으면 멀리 날아가요. 점점 많이 떨어져요. 섬에서 떨어지면 탈락!";
        public override string[] EventPool => new[] { "부스트 출발", "보호막 출발", BrawlEvent, ChaosRules.LowGravity, ChaosRules.Slippery, ChaosRules.BigHead };

        MeteorMap Sky => (MeteorMap)Map;

        protected override void OnRoundStart()
        {
            base.OnRoundStart();
            _next = 0;
            Sky.Begin(Rng.Next(1, 1 << 20), RoundStartTick);
        }

        protected override void OnReset() => Sky.Begin(0, 0);

        protected override void ModeTick()
        {
            while (_next < Sky.Count && Sky.Land(_next) <= Tick) Hit(Sky.Spot(_next++));
        }

        void Hit(Vector3 at)
        {
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                Vector3 d = Server.GetPlayerPos(e.PeerId) - at;
                if (d.y > 3f) continue;
                d.y = 0f;
                if (d.magnitude > MeteorMap.HitRadius) continue;
                Vector3 away = d.magnitude > 0.2f ? d.normalized : at.magnitude > 0.2f ? at.normalized : Vector3.forward;
                if (Server.KnockPlayer(e.PeerId, away * 14f + Vector3.up * 8f, 0.9f)) Server.NotifyPlayer(e.PeerId, "!별똥별에 맞았다!");
            }
        }

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "meteor", new List<object> { Sky.Seed, Sky.Start } },
        };
    }
}
