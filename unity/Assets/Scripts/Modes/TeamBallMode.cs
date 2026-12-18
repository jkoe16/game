using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 팀 공놀이 (팀 유형): 빨강·파랑 두 팀이 커다란 공을 상대 골대에 넣는다. 몸으로 부딪히면 공이 굴러가고, 밀치기(E)는 세게 찬다.
    /// 시간이 끝나면 골이 많은 팀 승리. 같으면 30초 골든골, 그래도 같으면 공을 많이 건드린 팀.
    /// 공은 서버가 움직이고, 속도가 바뀔 때만 [x, z, vx, vz, 틱] 구간을 보낸다 (화면은 같은 마찰 공식으로 이어 그린다).
    /// 좌표는 Unity 좌표. 빨강(0)은 -Z 쪽에서 +Z 골대로, 파랑(1)은 반대로 공격한다.
    /// </summary>
    public class TeamBallMode : GameMode
    {
        public const float BallRadius = 0.85f;
        const float TouchReach = 0.55f, KickSpeed = 17f, GoalPause = 2f;
        const int OvertimeTicks = 30 * 60;

        public Vector2 BallPos, BallVel;
        public int BallTick;
        public readonly int[] Score = new int[2];
        readonly int[] _touches = new int[2];
        readonly Dictionary<int, Vector3> _lastPos = new Dictionary<int, Vector3>();
        int _resumeTick;
        bool _overtime;
        /// <summary>마지막으로 공을 건드린 사람 (골 기록용)</summary>
        int _lastTouch;

        public TeamBallMode() { RoundTicks = 100 * 60; }

        public override string ModeId => "team_ball";
        public override string Title => "팀 공놀이";
        public override string RulesText => "커다란 공을 상대 골대에 넣어요! 몸으로 밀면 굴러가고, 밀치기(E)는 세게 차요. 골이 많은 팀이 이겨요.";
        protected override string[] EventPool => new[] { "부스트 출발", BrawlEvent };

        BallFieldMap Field => (BallFieldMap)Map;

        protected override void InitEntry(Entry e)
        {
            e.Data["team"] = 0;
            e.Data["goals"] = 0;
        }

        public static int AttackSign(int team) => team == 0 ? 1 : -1;

        public int TeamOf(int peerId) => Entries.TryGetValue(peerId, out Entry e) ? e.I("team") : 0;

        protected override void OnRoundStart()
        {
            Score[0] = Score[1] = 0;
            _touches[0] = _touches[1] = 0;
            _overtime = false;
            _lastTouch = 0;
            _lastPos.Clear();
            int i = 0;
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                e.Data["team"] = i % 2;
                Server.TeleportPlayer(e.PeerId, Map.GetStartPoint(i));
                i++;
            }
            ResetBall(Tick);
        }

        protected override void OnReset()
        {
            ResetBall(0);
            Score[0] = Score[1] = 0;
        }

        void ResetBall(int resume)
        {
            BallPos = Vector2.zero;
            BallVel = Vector2.zero;
            BallTick = Tick;
            _resumeTick = resume;
            Dirty = true;
        }

        void SetBall(Vector2 vel)
        {
            BallVel = vel;
            BallTick = Tick;
            Dirty = true;
        }

        protected override void ModeTick()
        {
            if (Tick < _resumeTick) return;
            // 움직임 (한 틱): 위치 → 마찰. 화면도 같은 식으로 계산한다 (BallFieldMap.BallAt)
            BallPos += BallVel / 60f;
            BallVel *= BallFieldMap.FrictionPerTick;
            if (BallVel.sqrMagnitude < 0.0004f && BallVel != Vector2.zero) SetBall(Vector2.zero);
            Walls();
            Touches();
        }

        void Walls()
        {
            float hw = BallFieldMap.HalfWidth - BallRadius, hl = BallFieldMap.HalfLength - BallRadius;
            bool mouth = Mathf.Abs(BallPos.x) < BallFieldMap.GoalHalf - BallRadius * 0.5f;
            if (mouth && Mathf.Abs(BallPos.y) > BallFieldMap.HalfLength + BallRadius)
            {
                Goal(BallPos.y > 0 ? 0 : 1);
                return;
            }
            bool bounced = false;
            if (Mathf.Abs(BallPos.x) > hw && !(Mathf.Abs(BallPos.y) > hl && mouth))
            {
                BallPos.x = Mathf.Sign(BallPos.x) * hw;
                BallVel.x = -BallVel.x * 0.75f;
                bounced = true;
            }
            if (Mathf.Abs(BallPos.y) > hl && !mouth)
            {
                BallPos.y = Mathf.Sign(BallPos.y) * hl;
                BallVel.y = -BallVel.y * 0.75f;
                bounced = true;
            }
            // 골대 안: 옆·뒤 그물
            if (Mathf.Abs(BallPos.y) > hl && mouth && Mathf.Abs(BallPos.x) > BallFieldMap.GoalHalf - BallRadius)
            {
                BallPos.x = Mathf.Sign(BallPos.x) * (BallFieldMap.GoalHalf - BallRadius);
                BallVel.x = -BallVel.x * 0.6f;
                bounced = true;
            }
            if (bounced) SetBall(BallVel);
        }

        void Touches()
        {
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                Vector3 p = Server.GetPlayerPos(e.PeerId);
                Vector3 last = _lastPos.TryGetValue(e.PeerId, out Vector3 l) ? l : p;
                _lastPos[e.PeerId] = p;
                if (p.y > BallRadius * 2f + 0.3f) continue;
                var d = new Vector2(BallPos.x - p.x, BallPos.y - p.z);
                if (d.magnitude > BallRadius + TouchReach) continue;
                var pv = new Vector2(p.x - last.x, p.z - last.z) * 60f;
                if (pv.magnitude > 20f) pv = Vector2.zero; // 순간이동
                Vector2 dir = d.magnitude > 0.05f ? d.normalized : (pv.magnitude > 0.1f ? pv.normalized : Vector2.up);
                float closing = Vector2.Dot(pv - BallVel, dir);
                if (closing <= 0.2f) continue; // 이미 멀어지는 중
                // 몸으로 밀기: 내 속도의 1.35배 + 조금, 공을 내 앞쪽으로
                Vector2 vel = BallVel - Vector2.Dot(BallVel, dir) * dir + dir * (pv.magnitude * 1.35f + 2f);
                BallPos = new Vector2(p.x, p.z) + dir * (BallRadius + TouchReach + 0.02f);
                Touch(e, vel);
                return; // 한 틱에 한 사람
            }
        }

        void Touch(Entry e, Vector2 vel)
        {
            _touches[e.I("team")]++;
            _lastTouch = e.PeerId;
            SetBall(Vector2.ClampMagnitude(vel, 22f));
        }

        protected override void OnShoveSwing(Entry me, Vector3 from, Vector3 fwd)
        {
            if (Phase != "playing" || Tick < _resumeTick) return;
            var d = new Vector2(BallPos.x - from.x, BallPos.y - from.z);
            if (d.magnitude > ShoveRange + BallRadius - 0.3f) return;
            var f = new Vector2(fwd.x, fwd.z).normalized;
            Vector2 dir = d.magnitude > 0.05f ? d.normalized : f;
            if (d.magnitude > 1.2f && Vector2.Dot(dir, f) < 0.3f) return;
            Touch(me, (dir + f).normalized * KickSpeed);
            Server.ShowHit("bowl", me.PeerId, new List<int>());
        }

        void Goal(int team)
        {
            Score[team]++;
            if (Entries.TryGetValue(_lastTouch, out Entry by) && by.I("team") == team) by.Data["goals"] = by.I("goals") + 1;
            string who = by != null ? by.Nickname : "";
            Announce($"{BallFieldMap.TeamNames[team]} 팀 골! {Score[0]} : {Score[1]}" + (who != "" && by.I("team") == team ? $" ({who})" : ""));
            ResetBall(Tick + Mathf.RoundToInt(GoalPause * 60f));
            if (_overtime) PhaseEndTick = Tick + Mathf.RoundToInt(GoalPause * 60f); // 골든골: 바로 끝
        }

        protected override bool IsOver()
        {
            if (Tick < PhaseEndTick - 1 || Score[0] != Score[1] || _overtime) return false;
            // 동점으로 시간이 끝나기 직전 → 골든골 연장
            _overtime = true;
            PhaseEndTick += OvertimeTicks;
            Announce("동점! 30초 골든골 연장, 먼저 넣는 팀이 이겨요");
            return false;
        }

        /// <summary>이긴 팀 (동점이면 공을 더 많이 건드린 팀)</summary>
        public int Winner => Score[0] != Score[1] ? (Score[0] > Score[1] ? 0 : 1) : (_touches[0] >= _touches[1] ? 0 : 1);

        protected override List<Entry> Ranked()
        {
            int w = Winner;
            var arr = Entries.Values.ToList();
            arr.Sort((a, b) =>
            {
                bool aw = a.I("team") == w, bw = b.I("team") == w;
                if (aw != bw) return aw ? -1 : 1;
                return b.I("goals").CompareTo(a.I("goals"));
            });
            return arr;
        }

        protected override string ScoreText(Entry e) =>
            $"{BallFieldMap.TeamNames[e.I("team")]} {Score[e.I("team")]}:{Score[1 - e.I("team")]}" + (e.I("goals") > 0 ? $" · {e.I("goals")}골" : "");

        protected override bool IsWin(Entry e, int rank) => e.I("team") == Winner;

        protected override bool CanQualify(Entry e) => e.I("team") == Winner;

        static double Num3(float v) => System.Math.Round(v, 3);

        protected override Dictionary<string, object> ExtraState() => new Dictionary<string, object>
        {
            { "ball", new List<object> { Num3(BallPos.x), Num3(BallPos.y), Num3(BallVel.x), Num3(BallVel.y), BallTick, _resumeTick } },
            { "score", new List<object> { Score[0], Score[1] } },
        };
    }
}
