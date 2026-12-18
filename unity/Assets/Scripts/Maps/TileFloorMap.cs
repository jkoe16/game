using System.Collections.Generic;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Maps
{
    /// <summary>
    /// 타일 바닥 (색깔 발판 · 기억 타일 공용): 허공 위 격자 타일. 한 "부름"마다 타일에 색이 정해지고, 부른 색만 남고 나머지가 잠깐 떨어진다.
    ///  - 색깔 발판: 색이 늘 보이고, 부르는 시간이 점점 짧아진다.
    ///  - 기억 타일: 색을 잠깐 보여 준 뒤 모두 하얗게 가리고 색을 부른다 (기억해 둔 자리로).
    /// 모든 것이 Start(라운드 시작 틱)·Seed 와 틱 번호만으로 정해진다 → 서버와 클라이언트가 같은 계산을 한다.
    /// </summary>
    public abstract class TileFloorMap : GameMap
    {
        public static readonly Color[] Colors =
        {
            new Color(1f, 0.5f, 0.66f), new Color(1f, 0.86f, 0.3f), new Color(0.45f, 0.88f, 0.55f),
            new Color(0.45f, 0.7f, 1f), new Color(0.72f, 0.55f, 1f), new Color(1f, 0.62f, 0.3f),
        };
        public static readonly string[] ColorNames = { "분홍", "노랑", "초록", "파랑", "보라", "주황" };
        static readonly Color Hidden = new Color(0.97f, 0.95f, 0.92f);

        public enum Step { Intro, Show, Hide, Warn, Drop, Rest, Off }

        /// <summary>한 부름의 시간표 (초)</summary>
        public struct Call
        {
            public int Index;
            public Step Step;
            /// <summary>이번 단계가 끝나는 틱</summary>
            public int StepEnd;
            public int Target;
        }

        /// <summary>라운드 시작 틱 (0 = 멈춤: 타일이 모두 단단하고 색만 보인다)</summary>
        public int Start;
        public int Seed = 1;

        protected int Cols = 7;
        protected float Cell = 2.4f;
        protected int ColorCount = 5;
        /// <summary>기억 타일이면 true (색을 가린다)</summary>
        protected bool Memory;
        const float IntroSec = 2.5f, DropSec = 2.2f, RestSec = 1.3f, HideSec = 0.7f;

        class Tile
        {
            public GameObject Go;
            public Collider Col;
            public Renderer Rend;
            public Vector3 Base; // Godot
            public bool Solid = true;
            public Color Shown = new Color(-1, 0, 0);
        }

        readonly List<Tile> _tiles = new List<Tile>();
        TextMesh _sign;
        int _cacheCall = -1;
        int[] _cacheColors;

        public int TileCount => _tiles.Count;

        protected void BuildGrid()
        {
            KillHeight = -9f;
            float half = Cols * Cell * 0.5f;
            for (int z = 0; z < Cols; z++)
            {
                for (int x = 0; x < Cols; x++)
                {
                    var pos = new Vector3(-half + (x + 0.5f) * Cell, -0.5f, -half + (z + 0.5f) * Cell);
                    GameObject go = AddBox(pos, new Vector3(Cell - 0.12f, 1f, Cell - 0.12f), Hidden);
                    go.name = "Tile";
                    _tiles.Add(new Tile { Go = go, Col = go.GetComponent<Collider>(), Rend = go.GetComponent<Renderer>(), Base = pos });
                }
            }
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * 2f * i / 8f + 0.3f;
                SpawnPoints.Add(G(Mathf.Sin(a) * half * 0.45f, 0.5f, Mathf.Cos(a) * half * 0.45f));
            }
            // 관전석 (떨어진 사람이 구경하는 곳)
            AddBox(new Vector3(0, 6f, -half - 7f), new Vector3(10, 1, 5), new Color(0.85f, 0.82f, 0.95f));
            AddBox(new Vector3(0, 7f, -half - 4.6f), new Vector3(10, 1.2f, 0.3f), new Color(0.85f, 0.82f, 0.95f));
            if (Headless) return;
            AddLabel(new Vector3(0, 8.8f, -half - 7f), "관전석", 60, Color.white);
            var sign = new GameObject("CallSign");
            sign.transform.SetParent(transform, false);
            sign.transform.localPosition = G(0, 7.5f, half + 3f);
            _sign = MakeText(sign, "", 2.2f, Color.white);
            sign.AddComponent<Billboard>();
            // 둘레 장식: 줄무늬 기둥과 깃발
            for (int i = 0; i < 12; i++)
            {
                float a = Mathf.PI * 2f * i / 12f;
                var p = new Vector3(Mathf.Sin(a) * (half + 5f), -2f, Mathf.Cos(a) * (half + 5f));
                AddCone(p, 0.5f, 0.7f, 5f, i % 2 == 0 ? new Color(1f, 0.6f, 0.75f) : new Color(0.6f, 0.75f, 1f), 16);
                AddSphere(p + new Vector3(0, 3f, 0), 0.8f, Colors[i % Colors.Length]);
            }
            AddCone(new Vector3(0, -12f, 0), half * 2.2f, half * 2.2f, 0.4f, new Color(0.55f, 0.5f, 0.9f), 48);
        }

        public Vector3 SpectatorPoint() => G(0, 7f, -Cols * Cell * 0.5f - 7.5f);

        // ------------------------------------------------------------------ 시간표 (서버·클라이언트 공통)

        /// <summary>부름 k 의 단계별 길이 (초): 보여 주기, 가리기, 경고(색 부름), 떨어짐, 쉬기</summary>
        protected abstract float ShowSec(int k);
        protected abstract float WarnSec(int k);
        float HideLen => Memory ? HideSec : 0f;

        /// <summary>지금 틱의 부름 (Start = 0 이면 Off)</summary>
        public Call CallAt(int tick)
        {
            if (Start <= 0) return new Call { Index = -1, Step = Step.Off, Target = -1 };
            float t = (tick - Start) / 60f;
            if (t < IntroSec) return new Call { Index = -1, Step = Step.Intro, StepEnd = Start + Sec(IntroSec), Target = -1 };
            float at = IntroSec;
            for (int k = 0; k < 400; k++)
            {
                float[] len = { ShowSec(k), HideLen, WarnSec(k), DropSec, RestSec };
                Step[] steps = { Step.Show, Step.Hide, Step.Warn, Step.Drop, Step.Rest };
                for (int s = 0; s < len.Length; s++)
                {
                    at += len[s];
                    if (t < at) return new Call { Index = k, Step = steps[s], StepEnd = Start + Sec(at), Target = TargetOf(k) };
                }
            }
            return new Call { Index = -1, Step = Step.Off, Target = -1 };
        }

        static int Sec(float s) => Mathf.RoundToInt(s * 60f);

        System.Random RngFor(int k) => new System.Random(Seed * 7919 + k * 104729 + 17);

        /// <summary>부름 k 에서 부를 색</summary>
        public int TargetOf(int k) => RngFor(k).Next(ColorCount);

        /// <summary>부름 k 의 타일 색: 색마다 거의 같은 수 (부른 색이 늘 넉넉하다)</summary>
        public int[] ColorsOf(int k)
        {
            if (k == _cacheCall && _cacheColors != null) return _cacheColors;
            System.Random rng = RngFor(k);
            rng.Next(); // TargetOf 와 같은 첫 값은 건너뛴다
            int n = Cols * Cols;
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            var colors = new int[n];
            for (int i = 0; i < n; i++) colors[order[i]] = i % ColorCount;
            _cacheCall = k;
            _cacheColors = colors;
            return colors;
        }

        public bool TileSolid(int i, int tick)
        {
            Call c = CallAt(tick);
            return c.Step != Step.Drop || ColorsOf(c.Index)[i] == c.Target;
        }

        /// <summary>타일 가운데 (Unity 좌표, 윗면)</summary>
        public Vector3 TileTop(int i) => G(_tiles[i].Base + new Vector3(0, 0.5f, 0));

        /// <summary>Unity 좌표가 어느 타일 위인지 (-1 = 바깥)</summary>
        public int TileAt(Vector3 p)
        {
            Vector3 g = G(p);
            float half = Cols * Cell * 0.5f;
            int x = Mathf.FloorToInt((g.x + half) / Cell), z = Mathf.FloorToInt((g.z + half) / Cell);
            return x < 0 || z < 0 || x >= Cols || z >= Cols ? -1 : z * Cols + x;
        }

        /// <summary>봇: 지금 가야 할 타일 (부른 색 중 가장 가까운 것). remember = 기억 타일에서 색을 기억했는지</summary>
        public Vector3? BotTile(Vector3 pos, int tick, bool remember, int botId)
        {
            Call c = CallAt(tick);
            if (c.Step != Step.Warn && c.Step != Step.Drop) return null;
            int[] colors = ColorsOf(c.Index);
            if (!remember)
            {
                // 잘못 기억한 봇: 엉뚱한 색 하나를 믿고 간다
                int wrong = (c.Target + 1 + (botId + c.Index) % (ColorCount - 1)) % ColorCount;
                return Nearest(pos, colors, wrong);
            }
            return Nearest(pos, colors, c.Target);
        }

        Vector3? Nearest(Vector3 pos, int[] colors, int want)
        {
            Vector3? best = null;
            float bestD = float.PositiveInfinity;
            for (int i = 0; i < colors.Length; i++)
            {
                if (colors[i] != want) continue;
                Vector3 p = TileTop(i);
                float d = new Vector2(p.x - pos.x, p.z - pos.z).sqrMagnitude;
                if (d >= bestD) continue;
                bestD = d;
                best = p;
            }
            return best;
        }

        // ------------------------------------------------------------------ 틱마다

        protected override void OnUpdateWorld(int tick)
        {
            Call c = CallAt(tick);
            int[] colors = c.Index >= 0 ? ColorsOf(c.Index) : null;
            bool hide = Memory && (c.Step == Step.Hide || c.Step == Step.Warn || c.Step == Step.Drop);
            float left = (c.StepEnd - tick) / 60f;
            for (int i = 0; i < _tiles.Count; i++)
            {
                Tile tl = _tiles[i];
                bool solid = c.Step != Step.Drop || colors[i] == c.Target;
                if (solid != tl.Solid)
                {
                    tl.Solid = solid;
                    tl.Col.enabled = solid;
                }
                if (Headless || tl.Rend == null) continue;
                if (!solid)
                {
                    float ft = DropSec - left;
                    tl.Go.transform.localPosition = G(tl.Base + new Vector3(0, -5f * ft * ft, 0));
                    tl.Rend.enabled = ft < 2f;
                    continue;
                }
                tl.Rend.enabled = true;
                tl.Go.transform.localPosition = G(tl.Base);
                Color want;
                if (colors == null || c.Step == Step.Rest) want = Hidden;
                else if (hide) want = c.Step == Step.Drop ? Colors[colors[i]] : Hidden; // 떨어질 때는 정답을 보여 준다
                else want = Colors[colors[i]];
                // 색깔 발판: 떨어지기 직전 0.8초 동안 사라질 타일이 깜빡인다
                if (!Memory && c.Step == Step.Warn && left < 0.8f && colors[i] != c.Target && (tick / 6) % 2 == 0) want = Shade(want, 0.6f);
                if (want == tl.Shown) continue;
                tl.Shown = want;
                tl.Rend.sharedMaterial = Mat(want);
            }
            UpdateSign(c, left);
        }

        void UpdateSign(Call c, float left)
        {
            if (_sign == null) return;
            string text = "";
            Color col = Color.white;
            switch (c.Step)
            {
                case Step.Intro: text = Memory ? "색을 잘 기억하세요!" : "부르는 색으로!"; break;
                case Step.Show: text = Memory ? $"기억하세요! {Mathf.CeilToInt(left)}" : ""; break;
                case Step.Warn:
                case Step.Drop:
                    text = ColorNames[c.Target] + "!";
                    col = Colors[c.Target];
                    break;
            }
            _sign.text = text;
            _sign.color = col;
        }

        public override string HudLine(int tick)
        {
            Call c = CallAt(tick);
            float left = Mathf.Max(0f, (c.StepEnd - tick) / 60f);
            switch (c.Step)
            {
                case Step.Show: return Memory ? $"색을 기억하세요! {Mathf.CeilToInt(left)}초" : null;
                case Step.Hide: return "어디에 무슨 색이었지?";
                case Step.Warn: return $"{ColorNames[c.Target]} 발판으로! {Mathf.CeilToInt(left)}초";
                case Step.Drop: return $"{ColorNames[c.Target]}만 남아요!";
                default: return null;
            }
        }

        public override Color HudColor(int tick)
        {
            Call c = CallAt(tick);
            return c.Target >= 0 && (c.Step == Step.Warn || c.Step == Step.Drop) ? Colors[c.Target] : base.HudColor(tick);
        }

        /// <summary>첫 색을 부르기 전(소개)에는 밀치기 없음: 시작하자마자 밀려 떨어지지 않게</summary>
        public override bool ShoveOpen(int tick) => CallAt(tick).Step != Step.Intro;

        public override Vector3? GetBotTarget(Vector3 pos, Dictionary<string, object> state, int myId)
        {
            float a = (((myId % 8) + 8) % 8) / 8f * Mathf.PI * 2f;
            return G(Mathf.Sin(a) * Cell, 0, Mathf.Cos(a) * Cell);
        }

        public override void ApplyModeState(Dictionary<string, object> state)
        {
            var tiles = MiniJson.Obj(MiniJson.Obj(state, "extra"), "tiles");
            if (tiles == null) return;
            Start = (int)MiniJson.Long(tiles, "start");
            int seed = (int)MiniJson.Long(tiles, "seed");
            if (seed != Seed) _cacheCall = -1;
            Seed = seed;
        }

        public void SetSeed(int seed)
        {
            Seed = seed;
            _cacheCall = -1;
        }
    }

    /// <summary>색깔 발판: 7×7 · 5색, 색이 늘 보이고 부르는 시간이 점점 짧아진다</summary>
    public class ColorGridMap : TileFloorMap
    {
        public override void Build()
        {
            MapId = "color_grid";
            DisplayName = "무지개 발판";
            SkyColor = new Color(0.98f, 0.72f, 0.85f);
            Cols = 7;
            Cell = 2.4f;
            ColorCount = 5;
            Memory = false;
            BuildGrid();
        }

        protected override float ShowSec(int k) => 1.2f;
        protected override float WarnSec(int k) => Mathf.Max(1.4f, 3.6f - 0.25f * k);
    }

    /// <summary>기억 타일: 5×5 · 6색, 보여 주는 시간이 점점 짧아진다</summary>
    public class MemoryGridMap : TileFloorMap
    {
        public override void Build()
        {
            MapId = "memory_grid";
            DisplayName = "기억의 무대";
            SkyColor = new Color(0.55f, 0.62f, 0.98f);
            Cols = 5;
            Cell = 3.1f;
            ColorCount = 6;
            Memory = true;
            BuildGrid();
        }

        protected override float ShowSec(int k) => Mathf.Max(2.2f, 5f - 0.4f * k);
        protected override float WarnSec(int k) => 3f;
    }
}
