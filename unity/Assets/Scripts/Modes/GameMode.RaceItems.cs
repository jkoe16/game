using System.Collections.Generic;
using System.Linq;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>
    /// 레이스 전용 재미 요소: 아이템을 한 칸에 들고 있다가 원할 때 쓰기(Q / 터치 버튼), 바닥에 놓는 바나나, 던지는 물풍선,
    /// 앞사람 바로 뒤를 달리면 빨라지는 슬립스트림. MysteryItems 가 켜진 모드에서만 쓴다.
    /// </summary>
    public abstract partial class GameMode
    {
        /// <summary>레이스 상자에서 나오는 아이템</summary>
        public static readonly string[] RaceKinds = { "speed", "shield", "bolt", "shock", "banana", "water" };
        /// <summary>순위별 가중치: 1등 → 꼴찌</summary>
        static readonly float[] RaceLead = { 1.5f, 3f, 0f, 1.5f, 4f, 1f };
        static readonly float[] RaceLast = { 4f, 1f, 3f, 1f, 1f, 3f };

        public static string ItemName(string kind) => ItemNames.TryGetValue(kind ?? "", out string n) ? n : "";

        // ------------------------------------------------------------------ 들고 쓰기

        /// <summary>들고 있는 아이템 ("" = 없음)</summary>
        public string HeldItem(int peerId) =>
            MysteryItems && Entries.TryGetValue(peerId, out Entry e) && e.Data.TryGetValue("item", out object v) ? v as string ?? "" : "";

        public void Hold(Entry e, string kind)
        {
            e.Data["item"] = kind;
            Dirty = true;
        }

        /// <summary>순위에 따라 아이템: 앞서면 지키는 것(바나나·보호막), 뒤처지면 따라잡는 것(속도·번개·물풍선)</summary>
        string MysteryKind(List<Entry> ranked, Entry e)
        {
            int n = ranked.Count;
            float r = n >= 2 ? (float)ranked.IndexOf(e) / (n - 1) : 0f;
            var w = new float[RaceKinds.Length];
            for (int k = 0; k < w.Length; k++) w[k] = Mathf.Lerp(RaceLead[k], RaceLast[k], r);
            double roll = Rng.NextDouble() * w.Sum();
            for (int k = 0; k < w.Length; k++)
            {
                roll -= w[k];
                if (roll < 0) return RaceKinds[k];
            }
            return RaceKinds[0];
        }

        /// <summary>들고 있던 아이템을 쓴다. 쓸 수 없으면 false (아이템은 그대로)</summary>
        public virtual bool UseItem(int peerId, float yawDeg)
        {
            string kind = HeldItem(peerId);
            if (kind == "" || Phase != "playing" || !Entries.TryGetValue(peerId, out Entry e) || e.Status != "playing") return false;
            List<Entry> ranked = Ranked();
            Vector3 pos = Server.GetPlayerPos(peerId);
            Vector3 fwd = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
            switch (kind)
            {
                case "bolt": UseBolt(ranked, e); break;
                case "shock": UseShock(e); break;
                case "banana": if (!DropBanana(e, pos, fwd)) return false; break;
                case "water": ThrowWater(e, pos, fwd); break;
                default:
                    // 역전 기회: 뒤처진 절반은 효과가 1.5배 길다
                    bool behind = ranked.Count >= 2 && ranked.IndexOf(e) >= ranked.Count / 2;
                    Server.GiveItem(peerId, kind, (kind == "speed" ? 3f : 6f) * (behind ? 1.5f : 1f));
                    Server.NotifyPlayer(peerId, "!" + ItemName(kind) + (behind ? " (역전 찬스 1.5배!)" : ""));
                    break;
            }
            Hold(e, "");
            return true;
        }

        // ------------------------------------------------------------------ 바나나

        const int TrapLife = 40 * 60, TrapOwnerSafe = 60;
        /// <summary>바닥에 놓일 수 있는 최대 개수 (넘으면 오래된 바나나부터 사라진다)</summary>
        protected virtual int TrapMax => 12;
        /// <summary>지금 밟으면 걸리는지</summary>
        protected virtual bool TrapsArmed => true;
        /// <summary>victim 이 함정 t 에 걸렸을 때 (모드별 덤)</summary>
        protected virtual void OnTrapHit(Trap t, Entry victim) { }
        const float TrapRadius = 0.95f;

        public class Trap
        {
            public int Id, Owner, Born;
            public Vector3 Pos;
            /// <summary>"banana" 미끄러짐, "spring" 뒤로 튕겨 나감</summary>
            public string Kind = "banana";
            /// <summary>함정 놓기 레이스: 시간이 지나도 사라지지 않고 여러 번 걸린다</summary>
            public bool Fixed;
            public int Uses = 1;
        }

        protected void AddTrap(Trap t)
        {
            t.Id = ++_nextProp;
            t.Born = Tick;
            Traps.Add(t);
        }

        public readonly List<Trap> Traps = new List<Trap>();
        int _nextProp;

        const int GroundMask = ~(1 << PlayerBody.PlayerLayer);

        protected static bool Ground(Vector3 p, out Vector3 at)
        {
            at = p;
            if (!Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 6f, GroundMask, QueryTriggerInteraction.Ignore)) return false;
            at = hit.point;
            return true;
        }

        /// <summary>바로 뒤에 놓는다. 뒤가 낭떠러지면 발밑, 그것도 없으면(떨어지는 중) 못 놓는다</summary>
        bool DropBanana(Entry e, Vector3 pos, Vector3 fwd)
        {
            if (!Ground(pos - fwd * 1.5f, out Vector3 at) && !Ground(pos, out at)) return false;
            int oldest = Traps.Count >= TrapMax ? Traps.FindIndex(t => !t.Fixed) : -1;
            if (oldest >= 0) Traps.RemoveAt(oldest);
            AddTrap(new Trap { Owner = e.PeerId, Pos = at });
            return true;
        }

        void TrapsTick()
        {
            if (!TrapsArmed) return;
            for (int i = Traps.Count - 1; i >= 0; i--)
            {
                Trap t = Traps[i];
                if (!t.Fixed && Tick - t.Born > TrapLife)
                {
                    Traps.RemoveAt(i);
                    Dirty = true;
                    continue;
                }
                foreach (Entry e in Entries.Values)
                {
                    if (e.Status != "playing" || (e.PeerId == t.Owner && Tick - t.Born < TrapOwnerSafe)) continue;
                    Vector3 d = Server.GetPlayerPos(e.PeerId) - t.Pos;
                    if (Mathf.Abs(d.y) > 0.8f || new Vector2(d.x, d.z).magnitude > TrapRadius) continue; // 점프로 넘을 수 있다
                    Vector3 go = VelocityOf(e.PeerId);
                    go.y = 0f;
                    go = go.magnitude > 1f ? go.normalized : -new Vector3(d.x, 0f, d.z).normalized;
                    if (t.Fixed && IsShoveSafe(e.PeerId)) continue; // 막 걸린 사람이 같은 자리에서 또 걸리지 않게
                    bool spring = t.Kind == "spring";
                    string name = t.Fixed ? "함정" : "바나나";
                    if (Server.KnockPlayer(e.PeerId, spring ? go * -7f + Vector3.up * 10f : go * 6f + Vector3.up * 5f, 1f))
                    {
                        Server.ShowHit("slip", e.PeerId, new List<int> { e.PeerId });
                        Server.NotifyPlayer(e.PeerId, spring ? "!용수철에 튕겼다!" : "!바나나에 미끄러졌다!");
                        if (e.PeerId != t.Owner) Server.NotifyPlayer(t.Owner, $"!{e.Nickname}이(가) 내 {name}에 걸렸다!");
                        OnTrapHit(t, e);
                    }
                    if (t.Fixed) MakeShoveSafe(e.PeerId, 150);
                    Dirty = true;
                    if (--t.Uses > 0) continue;
                    Traps.RemoveAt(i);
                    Dirty = true;
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ 물풍선

        const float WaterMin = 4f, WaterMax = 16f, WaterPlain = 10f, WaterRadius = 2.8f;

        public class Shot
        {
            public int Id, Owner, Start, End;
            public Vector3 From, To;
        }

        public readonly List<Shot> Shots = new List<Shot>();

        /// <summary>앞쪽에 사람이 있으면 그 사람이 있을 자리로, 없으면 10m 앞으로 던진다</summary>
        void ThrowWater(Entry e, Vector3 pos, Vector3 fwd)
        {
            Vector3 to = pos + fwd * WaterPlain;
            float best = WaterMax;
            foreach (Entry o in Entries.Values)
            {
                if (o == e || o.Status != "playing") continue;
                Vector3 op = Server.GetPlayerPos(o.PeerId);
                var d = new Vector3(op.x - pos.x, 0f, op.z - pos.z);
                if (d.magnitude >= best || d.magnitude < 1f || Mathf.Abs(op.y - pos.y) > 5f || Vector3.Dot(d.normalized, fwd) < 0.86f) continue;
                best = d.magnitude;
                Vector3 v = VelocityOf(o.PeerId);
                v.y = 0f;
                Vector3 aim = d + v * (FlyTime(d.magnitude) / 60f);
                to = pos + aim.normalized * Mathf.Clamp(aim.magnitude, WaterMin, WaterMax + 4f);
                to.y = op.y;
            }
            if (Ground(to + Vector3.up, out Vector3 at)) to = at;
            int fly = FlyTime(Vector3.Distance(pos, to));
            Shots.Add(new Shot { Id = ++_nextProp, Owner = e.PeerId, Start = Tick, End = Tick + fly, From = pos + Vector3.up * 1.2f, To = to });
        }

        static int FlyTime(float dist) => Mathf.RoundToInt(24f + dist * 2.2f);

        void ShotsTick()
        {
            for (int i = Shots.Count - 1; i >= 0; i--)
            {
                Shot s = Shots[i];
                if (Tick < s.End) continue;
                Shots.RemoveAt(i);
                Dirty = true;
                var hit = new List<string>();
                foreach (Entry o in Entries.Values)
                {
                    if (o.PeerId == s.Owner || o.Status != "playing") continue;
                    Vector3 d = Server.GetPlayerPos(o.PeerId) - s.To;
                    if (Mathf.Abs(d.y) > 2.5f) continue;
                    d.y = 0f;
                    if (d.magnitude > WaterRadius) continue;
                    Vector3 away = d.magnitude > 0.2f ? d.normalized : Vector3.zero;
                    if (!Server.KnockPlayer(o.PeerId, away * 5f + Vector3.up * 7f, 1f)) continue;
                    hit.Add(o.Nickname);
                    Server.NotifyPlayer(o.PeerId, $"!{(Entries.TryGetValue(s.Owner, out Entry w) ? w.Nickname : "누군가")}의 물풍선에 맞았다!");
                }
                if (hit.Count > 0) Server.NotifyPlayer(s.Owner, $"!명중! {string.Join(", ", hit)}");
            }
        }

        // ------------------------------------------------------------------ 슬립스트림

        const int DraftTicks = 40, DraftRest = 4 * 60;
        const float DraftMin = 1f, DraftMax = 5.5f, DraftSide = 1.1f, DraftSpeed = 4f, DraftSecs = 1.3f;

        class Runner
        {
            public Vector3 Pos, Vel;
            public int Draft, Rest;
        }

        readonly Dictionary<int, Runner> _runners = new Dictionary<int, Runner>();

        protected Vector3 VelocityOf(int peerId) => _runners.TryGetValue(peerId, out Runner r) ? r.Vel : Vector3.zero;

        void RunnersTick()
        {
            foreach (Entry e in Entries.Values)
            {
                Vector3 p = Server.GetPlayerPos(e.PeerId);
                if (!_runners.TryGetValue(e.PeerId, out Runner r)) _runners[e.PeerId] = r = new Runner { Pos = p };
                Vector3 v = (p - r.Pos) * 60f;
                r.Pos = p;
                // 입력이 몰려 와도 흔들리지 않게 부드럽게. 순간이동은 뺀다
                r.Vel = v.magnitude > 60f ? Vector3.zero : Vector3.Lerp(r.Vel, v, 0.15f);
            }
            foreach (Entry e in Entries.Values)
            {
                Runner r = _runners[e.PeerId];
                bool on = e.Status == "playing" && Tick >= r.Rest && InDraft(e, r);
                r.Draft = on ? r.Draft + 1 : Mathf.Max(0, r.Draft - 3);
                if (r.Draft >= DraftTicks)
                {
                    r.Draft = 0;
                    r.Rest = Tick + DraftRest;
                    Server.GiveItem(e.PeerId, "speed", DraftSecs);
                    Server.NotifyPlayer(e.PeerId, "!슬립스트림! 추월 찬스");
                }
                // 바람을 타는 중인지 (화면 표시용). 잠깐 스친 것은 알리지 않는다
                bool show = r.Draft >= 10;
                if (show == (e.I("draft") == 1)) continue;
                e.Data["draft"] = show ? 1 : 0;
                Dirty = true;
            }
        }

        bool InDraft(Entry e, Runner me)
        {
            var dir = new Vector3(me.Vel.x, 0f, me.Vel.z);
            if (dir.magnitude < DraftSpeed) return false;
            dir.Normalize();
            foreach (Entry o in Entries.Values)
            {
                if (o == e || o.Status != "playing" || !_runners.TryGetValue(o.PeerId, out Runner lead)) continue;
                Vector3 d = lead.Pos - me.Pos;
                if (Mathf.Abs(d.y) > 2f) continue;
                d.y = 0f;
                float ahead = Vector3.Dot(d, dir);
                if (ahead < DraftMin || ahead > DraftMax || (d - dir * ahead).magnitude > DraftSide) continue;
                if (Vector3.Dot(lead.Vel, dir) >= DraftSpeed) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ 공통

        void RaceTick()
        {
            if (!MysteryItems) return;
            RunnersTick();
            TrapsTick();
            ShotsTick();
        }

        void ClearRaceProps()
        {
            Traps.Clear();
            Shots.Clear();
            _runners.Clear();
            foreach (Entry e in Entries.Values)
            {
                if (MysteryItems) e.Data["item"] = "";
                e.Data.Remove("draft");
            }
        }

        protected static object Num(float v) => (double)Mathf.Round(v * 100f) / 100.0;

        void AddRaceState(Dictionary<string, object> extra)
        {
            if (!MysteryItems) return;
            extra["traps"] = Traps.Select(t => (object)new List<object> { t.Id, Num(t.Pos.x), Num(t.Pos.y), Num(t.Pos.z), t.Kind == "spring" ? 1 : 0 }).ToList();
            extra["shots"] = Shots.Select(s => (object)new List<object>
            {
                s.Id, Num(s.From.x), Num(s.From.y), Num(s.From.z), Num(s.To.x), Num(s.To.y), Num(s.To.z), s.Start, s.End,
            }).ToList();
        }
    }
}
