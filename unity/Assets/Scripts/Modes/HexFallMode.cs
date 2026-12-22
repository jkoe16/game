using System.Collections.Generic;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 사라지는 육각 타일: 밟은 타일은 0.6초 뒤 사라진다. 3층 아래까지 떨어지면 탈락, 마지막까지 남으면 승리.
    /// 타일이 사라질 틱을 서버가 정해 미리 알려 주므로(HexFallMap) 화면에서도 같은 순간에 사라진다.
    /// </summary>
    public class HexFallMode : LastStandingMode
    {
        const int GraceTicks = 150;

        public HexFallMode() { RoundTicks = 120 * 60; }

        public override string ModeId => "hex_fall";
        public override string Title => "사라지는 육각 타일";
        public override string RulesText => "밟은 타일은 금방 사라져요! 멈추지 말고 달려요. 아래층으로 떨어져도 계속할 수 있지만, 3층 아래로 떨어지면 탈락!";
        public override string[] EventPool => new[] { ChaosRules.LowGravity, ChaosRules.BigHead };

        HexFallMap Hex => (HexFallMap)Map;

        protected override void OnRoundStart()
        {
            base.OnRoundStart();
            Hex.Clear();
        }

        protected override void OnReset() => Hex.Clear();

        protected override void ModeTick()
        {
            if (Tick - RoundStartTick < GraceTicks) return;
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                int i = Hex.StoodOn(Server.GetPlayerPos(e.PeerId), Tick);
                if (i < 0 || Hex.VanishAt(i) != 0) continue;
                Hex.Touch(i, Tick + HexFallMap.WarnTicks);
                Dirty = true;
            }
        }

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object> { { "hex", Hex.Pack(Tick) } };
    }
}
