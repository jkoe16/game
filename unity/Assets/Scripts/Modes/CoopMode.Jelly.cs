using System.Collections.Generic;
using System.Linq;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 협동의 젤리 몬스터: 벽 쪽에서 솟아나 발판에 선 사람에게 통통 튀어 온다. 닿으면 사람이 밀려나고, 밀치면 젤리가 날아간다.
    /// 날아가는 젤리는 다른 젤리도 함께 쓸어 간다. 마지막 발판에는 여러 번 밀쳐야 하는 대왕 젤리가 나온다.
    /// 움직임은 "언제 어디서 어디까지"의 짧은 구간이라, 튈 때만 상태를 보내고 화면은 그 구간을 이어 그린다.
    /// </summary>
    public partial class CoopMode
    {
        public class Jelly
        {
            public int Id, Hp, T0, T1, NextHop, SafeUntil;
            public bool King;
            /// <summary>밀쳐 날린 사람 (0 = 스스로 뛰는 중)</summary>
            public int FlungBy;
            public Vector3 From, To;

            public float Radius => King ? 1.15f : 0.55f;

            public Vector3 At(int tick) => Vector3.Lerp(From, To, T1 > T0 ? Mathf.Clamp01((tick - T0) / (float)(T1 - T0)) : 1f);
        }

        const int HopTicks = 22, HopRest = 22, KingHopTicks = 26, KingHopRest = 30, RiseTicks = 45;
        const float HopLen = 1.7f, KingHopLen = 1.4f, FlingLen = 9f, ChipLen = 3.5f;
        const int FlingTicks = 34, TouchSafeTicks = 90;
        /// <summary>방마다 솟아나는 간격(틱)과 한 번에 있을 수 있는 수 (여럿일 때 기준)</summary>
        static readonly int[] SpawnEvery = { 210, 165, 140 };
        static readonly int[] MaxAlive = { 2, 3, 4 };

        public readonly List<Jelly> Jellies = new List<Jelly>();
        int _nextJelly, _jellyId;
        bool _jellySeen, _kingDone;

        public override bool AllowShove => true;
        /// <summary>협동에서는 친구가 아니라 젤리만 밀린다</summary>
        protected override bool ShovePlayers => false;

        /// <summary>마지막으로 젤리를 밀친 틱 (사람 번호별)</summary>
        readonly Dictionary<int, int> _lastFling = new Dictionary<int, int>();

        /// <summary>요즘 젤리를 막고 있는 사람인지 (최근 10초 안에 밀침)</summary>
        public bool IsGuarding(int peerId) => _lastFling.TryGetValue(peerId, out int t) && Tick - t < 600;

        void ResetJellies()
        {
            Jellies.Clear();
            _lastFling.Clear();
            _nextJelly = 0;
            _jellySeen = _kingDone = false;
        }

        void NextRoomJellies()
        {
            Jellies.Clear();
            _nextJelly = 0;
        }

        protected override void InitEntry(Entry e) => e.Data["jelly"] = 0;

        // ------------------------------------------------------------------ 솟아나기

        public Jelly AddJelly(Vector3 at, bool king, int hp)
        {
            at.y = 0f;
            var j = new Jelly { Id = ++_jellyId, King = king, Hp = hp, From = at, To = at, T0 = Tick, T1 = Tick, NextHop = Tick + RiseTicks, SafeUntil = Tick + RiseTicks };
            Jellies.Add(j);
            Dirty = true;
            return j;
        }

        void SpawnTick()
        {
            List<Vector3> team = Entries.Values.Where(e => e.Status == "playing").Select(e => Server.GetPlayerPos(e.PeerId)).ToList();
            if (!team.Any(p => Rooms.InRoom(Stage, p))) return; // 아직 아무도 안 들어온 방
            bool alone = team.Count == 1;
            if (_nextJelly == 0) _nextJelly = Tick + 90;
            if (!_kingDone && Stage == StepsPerRoom.Length - 1 && Step == StepsPerRoom[Stage] - 1)
            {
                _kingDone = true;
                int hp = alone ? 2 : 3;
                AddJelly(SpawnPoint(team), true, hp);
                Announce($"대왕 젤리 등장! {hp}번 밀쳐요");
                return;
            }
            if (Tick < _nextJelly || Jellies.Count >= (alone ? MaxAlive[Stage] - 1 : MaxAlive[Stage])) return;
            _nextJelly = Tick + SpawnEvery[Stage] * (alone ? 3 : 2) / 2 - Mathf.Min(team.Count, 4) * SpawnEvery[Stage] / 8;
            AddJelly(SpawnPoint(team), false, 1);
            if (_jellySeen) return;
            _jellySeen = true;
            Announce("젤리 몬스터가 와요! 밀치기로 날려요");
        }

        /// <summary>아무 구멍이나 둘 골라 사람에게서 더 먼 쪽 (발밑에서 솟지 않게)</summary>
        Vector3 SpawnPoint(List<Vector3> team)
        {
            Vector3[] holes = Rooms.JellyHoles(Stage);
            Vector3 a = holes[Rng.Next(holes.Length)], b = holes[Rng.Next(holes.Length)];
            float Near(Vector3 h) => team.Min(p => Flat(p - h));
            return Near(a) >= Near(b) ? a : b;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        // ------------------------------------------------------------------ 움직임

        void JellyTick()
        {
            SpawnTick();
            foreach (Jelly j in Jellies.ToList())
            {
                if (!Jellies.Contains(j)) continue;
                if (j.FlungBy != 0) FlyTick(j);
                else if (!TouchTick(j) && Tick >= j.NextHop) Hop(j);
            }
        }

        void Move(Jelly j, Vector3 to, int ticks)
        {
            j.From = j.At(Tick);
            j.To = Rooms.ClampToRoom(Stage, to, j.Radius);
            j.T0 = Tick;
            j.T1 = Tick + ticks;
            Dirty = true;
        }

        /// <summary>빛나는 발판에 선 사람을 먼저, 없으면 가까운 사람을 향해 한 번 튄다</summary>
        void Hop(Jelly j)
        {
            int hop = j.King ? KingHopTicks : HopTicks;
            j.NextHop = Tick + hop + (j.King ? KingHopRest : HopRest);
            Vector3 me = j.At(Tick);
            int[] active = ActivePlates(Stage, Step, Required);
            Vector3? goal = null;
            float best = float.PositiveInfinity;
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing") continue;
                Vector3 p = Server.GetPlayerPos(e.PeerId);
                if (!Rooms.InRoom(Stage, p)) continue;
                float d = Flat(p - me);
                if (!active.Any(k => Flat(p - Rooms.StagePlates[Stage][k]) <= CoopRoomsMap.PlateRadius)) d += 100f;
                if (d >= best) continue;
                best = d;
                goal = p;
            }
            if (goal == null) return;
            Vector3 to = goal.Value - me;
            to.y = 0f;
            float len = Mathf.Min(to.magnitude, j.King ? KingHopLen : HopLen);
            if (len < 0.1f) return;
            // 똑바로만 오면 한 줄로 겹치므로 조금씩 비스듬히
            to = Quaternion.Euler(0f, (float)(Rng.NextDouble() - 0.5) * 40f, 0f) * to.normalized;
            Move(j, me + to * len, hop);
        }

        /// <summary>닿은 사람을 밀어내고 자기도 튕겨 나간다. 점프하면 넘을 수 있다</summary>
        bool TouchTick(Jelly j)
        {
            if (Tick < j.SafeUntil) return false;
            Vector3 me = j.At(Tick);
            foreach (Entry e in Entries.Values)
            {
                if (e.Status != "playing" || IsShoveSafe(e.PeerId)) continue;
                Vector3 p = Server.GetPlayerPos(e.PeerId);
                if (p.y > (j.King ? 1.7f : 0.9f) || Flat(p - me) > j.Radius + 0.4f) continue;
                Vector3 away = p - me;
                away.y = 0f;
                away = away.magnitude > 0.05f ? away.normalized : Vector3.forward;
                MakeShoveSafe(e.PeerId, TouchSafeTicks);
                if (Server.KnockPlayer(e.PeerId, away * (j.King ? 11f : 8f) + Vector3.up * 5f, j.King ? 0.8f : 0.6f))
                {
                    Server.ShowHit("bowl", e.PeerId, new List<int> { e.PeerId });
                    Server.NotifyPlayer(e.PeerId, j.King ? "!대왕 젤리에게 튕겼다!" : "!젤리에게 튕겼다!");
                }
                Move(j, me - away * 1.8f, 24);
                j.SafeUntil = Tick + 50;
                j.NextHop = Tick + 60;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 밀쳐 날리기

        protected override void OnShoveSwing(Entry me, Vector3 from, Vector3 fwd)
        {
            if (Phase != "playing") return;
            foreach (Jelly j in Jellies.ToList())
            {
                if (j.FlungBy != 0) continue;
                Vector3 d = j.At(Tick) - from;
                if (Mathf.Abs(d.y) > 2f) continue;
                d.y = 0f;
                float dist = d.magnitude;
                if (dist > ShoveRange + j.Radius - 0.5f) continue;
                Vector3 dir = dist > 0.05f ? d / dist : fwd;
                if (dist > 0.8f && Vector3.Dot(dir, fwd) < 0.45f) continue;
                Fling(j, (dir + fwd).normalized, me.PeerId);
            }
        }

        void Fling(Jelly j, Vector3 dir, int by)
        {
            _lastFling[by] = Tick;
            j.Hp--;
            j.FlungBy = by;
            Vector3 me = j.At(Tick);
            Vector3 to = Rooms.ClampToRoom(Stage, me + dir * (j.Hp > 0 ? ChipLen : FlingLen), j.Radius);
            Move(j, to, Mathf.Max(8, Mathf.RoundToInt(FlingTicks * Flat(to - me) / FlingLen)));
            if (j.Hp > 0 || !Entries.TryGetValue(by, out Entry e)) return;
            e.Data["jelly"] = e.I("jelly") + 1;
        }

        void FlyTick(Jelly j)
        {
            Vector3 me = j.At(Tick), dir = j.To - j.From;
            dir.y = 0f;
            foreach (Jelly o in Jellies.ToList())
            {
                if (o == j || o.FlungBy != 0 || dir.magnitude < 0.5f || Flat(o.At(Tick) - me) > j.Radius + o.Radius + 0.2f) continue;
                Fling(o, dir.normalized, j.FlungBy);
                Server.NotifyPlayer(j.FlungBy, "!스트라이크! 젤리가 젤리를 날렸다");
            }
            if (Tick < j.T1) return;
            if (j.Hp > 0)
            {
                j.FlungBy = 0;
                j.NextHop = Tick + 30;
                j.SafeUntil = Tick + 20;
                Dirty = true;
                return;
            }
            Jellies.Remove(j);
            Dirty = true;
            if (!j.King) return;
            Announce($"{(Entries.TryGetValue(j.FlungBy, out Entry e) ? e.Nickname : "우리 팀")}이(가) 대왕 젤리를 터뜨렸다!");
            Vector3 side = Vector3.Cross(Vector3.up, dir.normalized) * 1.2f;
            AddJelly(Rooms.ClampToRoom(Stage, me + side, 0.55f), false, 1);
            AddJelly(Rooms.ClampToRoom(Stage, me - side, 0.55f), false, 1);
        }

        /// <summary>[번호, 대왕, 시작 x, z, 도착 x, z, 시작 틱, 도착 틱, 날아가는 중, 남은 횟수]</summary>
        List<object> JellyState() => Jellies.Select(j => (object)new List<object>
        {
            j.Id, j.King ? 1 : 0, Num(j.From.x), Num(j.From.z), Num(j.To.x), Num(j.To.z), j.T0, j.T1, j.FlungBy != 0 ? 1 : 0, j.Hp,
        }).ToList();
    }
}
