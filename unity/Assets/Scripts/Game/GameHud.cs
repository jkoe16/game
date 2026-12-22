using System;
using System.Collections.Generic;
using PartyWorld.Auth;
using PartyWorld.Net;
using PartyWorld.UI;
using PartyWorld.Sound;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 게임 화면 표시 중 Godot HUD 에서 옮긴 것들 (Bootstrap.OnGUI 가 부른다):
    ///  - 함께 있는 사람 목록, 핑·서버 보정·FPS·버전 줄, 초대 링크 복사 + 안내 쪽지
    ///  - 가운데 큰 글자 (3·2·1·출발!, 탈락·완주, 마지막 5초) 톡 튀어나오기
    ///  - 결과 배너 (우승! / N위! / 미션 성공!) + 1~3위 색종이
    ///  - 접속·이동 중 화면 덮개 (월드가 생기면 부드럽게 걷힌다)
    /// </summary>
    public class GameHud
    {
        static readonly Dictionary<string, Color> BigColors = new Dictionary<string, Color>
        {
            { "3", new Color(1f, 0.5f, 0.55f) }, { "2", new Color(1f, 0.8f, 0.35f) }, { "1", new Color(0.45f, 0.85f, 0.6f) },
            { "출발!", new Color(1f, 0.55f, 0.8f) },
        };
        static readonly Color[] Medals = { new Color(1f, 0.78f, 0.25f), new Color(0.78f, 0.8f, 0.9f), new Color(0.92f, 0.62f, 0.42f) };
        static readonly Color FadeColor = new Color(0.78f, 0.84f, 1f);

        string _big = "";
        float _bigAt;
        Color _bigColor;
        string _lastPhase = "";
        string _banner = "";
        Color _bannerColor;
        float _bannerAt;
        string _toast = "";
        float _toastUntil;
        float _fade = 1f;
        float _lastTime = -1f;

        struct Confetto
        {
            public Vector2 Pos, Vel;
            public Color Color;
            public float Spin, Size;
        }
        readonly List<Confetto> _confetti = new List<Confetto>();

        public static Color MedalColor(int rank) => rank >= 1 && rank <= 3 ? Medals[rank - 1] : Color.white;

        public void Toast(string text, float secs = 4f)
        {
            _toast = text;
            _toastUntil = Time.realtimeSinceStartup + secs;
        }

        /// <summary>초대 링크: 웹은 지금 페이지 주소, 그 밖은 공식 웹 주소 + ?room=코드</summary>
        public static string InviteLink(string code)
        {
            string page = Application.absoluteURL;
            string baseUrl = "https://game-28f1b.web.app/";
            if (!string.IsNullOrEmpty(page) && Uri.TryCreate(page, UriKind.Absolute, out Uri u) && (u.Scheme == "http" || u.Scheme == "https"))
                baseUrl = u.GetLeftPart(UriPartial.Path);
            return baseUrl + "?room=" + code;
        }

        /// <summary>웹 주소의 ?room=코드 (초대 링크로 들어온 경우). 없으면 ""</summary>
        public static string InvitedRoom()
        {
            string page = Application.absoluteURL;
            if (string.IsNullOrEmpty(page) || !Uri.TryCreate(page, UriKind.Absolute, out Uri u)) return "";
            foreach (string part in u.Query.TrimStart('?').Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0 || part.Substring(0, eq) != "room") continue;
                string code = Uri.UnescapeDataString(part.Substring(eq + 1)).Trim().ToUpperInvariant();
                return GatewayApi.RoomRe.IsMatch(code) ? code : "";
            }
            return "";
        }

        /// <summary>왼쪽 위 사람 목록·정보 줄. 다음 줄을 그릴 y 를 돌려준다.</summary>
        public float DrawInfo(float s, GameClient c, float y, float fps)
        {
            float w = Screen.width - 300 * s;
            if (!c.Offline && c.LocalBody != null)
            {
                var names = new List<string> { $"나({c.Nickname})" };
                foreach (RemotePlayer r in c.Remotes.Values) names.Add(r.Nickname);
                string shown = string.Join(", ", names.GetRange(0, Mathf.Min(8, names.Count)));
                string more = names.Count > 8 ? $" 외 {names.Count - 8}명" : "";
                UiStyle.Text(new Rect(12 * s, y, w, 26 * s), $"함께 있는 사람 {names.Count}명: {shown}{more}", Mathf.RoundToInt(17 * s), new Color(1, 1, 1, 0.95f));
                y += 25 * s;
            }
            if (c.Offline) return y; // 오프라인: 윗줄에 FPS 가 이미 있다
            string info;
            {
                int corr = c.Controller != null ? c.Controller.Corrections : 0;
                float ping = c.Controller != null ? c.Controller.PingMs : -1f;
                string p = ping >= 0f ? $"{ping:0} ms" : "-";
                info = $"핑 {p} · 서버 보정 {corr}회 · FPS {fps:0} · 버전 {BuildInfo.Version}/서버 {c.ServerVersion}";
            }
            UiStyle.Text(new Rect(12 * s, y, w, 22 * s), info, Mathf.RoundToInt(14 * s), new Color(1, 1, 1, 0.8f));
            return y + 24 * s;
        }

        // 화면 위쪽 가운데 글자는 위에서부터 안내 줄 → 알림 → 돌풍 → 큰 글자 순서로 쌓는다 (서로 겹치지 않게)

        /// <summary>안내 줄이 있으면 알림은 그 아래, 협동은 발판 진행 막대 아래</summary>
        public static float AnnounceTop(float sh, float s, bool coop, bool line) =>
            Mathf.Max(sh * 0.2f, Mathf.Max(coop ? 176f * s : 0f, line ? sh * 0.15f + 48f * s : 0f));

        /// <summary>돌풍 예고 자리</summary>
        public static float GustTop(float sh, float s, bool coop, bool line, bool announce) =>
            announce ? AnnounceTop(sh, s, coop, line) + 56f * s : Mathf.Max(sh * 0.22f, line ? sh * 0.15f + 48f * s : 0f);

        /// <summary>큰 글자의 가운데 높이</summary>
        public static float BigCenter(float sh, float s, bool coop, bool line, bool announce) =>
            Mathf.Max(sh * 0.32f, announce ? AnnounceTop(sh, s, coop, line) + 118f * s : 0f);

        /// <summary>큰 글자가 보이는 정도: 숫자는 계속, 말은 2초 뒤 사라져 경기를 가리지 않는다</summary>
        public static float BigAlpha(string big, float age) => int.TryParse(big, out _) ? 1f : Mathf.Clamp01((2.4f - age) / 0.4f);

        public static bool ShowsAnnounce(GameClient c) => c.Announce != "" && Time.realtimeSinceStartup < c.AnnounceUntil;
        public static bool IsCoop(GameClient c) => c.ModeState != null && MiniJson.Str(c.ModeState, "mode") == "coop";
        public static bool HasLine(GameClient c) => !string.IsNullOrEmpty(c.HudLine(out _)) || c.StarsLeft(out _) > 0f;

        // ---- 순위표와 겹치지 않기

        /// <summary>이번 프레임의 순위표 자리 (내 순위 글자 포함, 없으면 폭 0). Bootstrap 이 위쪽 글자보다 먼저 정한다</summary>
        public Rect Board;

        /// <summary>순위표 폭: 가장 긴 줄이 들어가게 넓히되 limit 까지만. 조금씩 바뀌는 숫자에 폭이 떨리지 않게 20단위로 올린다</summary>
        public static float BoardWidth(float longestRow, float s, float least, float limit) =>
            Mathf.Min(Mathf.Max(least, Mathf.Ceil((longestRow + 28f * s) / (20f * s)) * 20f * s), limit);

        /// <summary>
        /// 가운데 글자를 놓을 자리와 크기 배율: 순위표와 높이가 겹치면 닿지 않을 만큼만 왼쪽으로 밀고, 그래도 넘치면 줄인다.
        /// 순위표가 없거나 높이가 다르면 화면 폭에만 맞춘다.
        /// </summary>
        public static (Rect rect, float shrink) FitCenter(float textWidth, float y, float h, float sw, float s, Rect board)
        {
            float gap = 12f * s;
            bool beside = board.width > 0f && y < board.yMax && y + h > board.yMin;
            float right = beside ? board.xMin - gap : sw - gap;
            float shrink = Mathf.Min(1f, (right - gap) / Mathf.Max(1f, textWidth));
            float w = textWidth * shrink;
            float x = Mathf.Max(gap, Mathf.Min((sw - w) * 0.5f, right - w));
            return (new Rect(x, y, w, h), shrink);
        }

        const float SmallestShrink = 0.7f;

        /// <summary>가운데에서 가장 가까운 빈칸에서 두 줄로 나눈다 (빈칸이 없으면 그대로)</summary>
        public static string SplitMiddle(string text)
        {
            int best = -1;
            for (int i = 1; i < text.Length - 1; i++)
                if (text[i] == ' ' && (best < 0 || Mathf.Abs(i * 2 - text.Length) < Mathf.Abs(best * 2 - text.Length))) best = i;
            return best < 0 ? text : text.Substring(0, best).TrimEnd() + "\n" + text.Substring(best).TrimStart();
        }

        /// <summary>화면 위쪽 가운데 글자. 순위표를 피해 그린다. steady = 자리를 잴 때 쓰는 크기 (톡톡 튀는 글자가 좌우로 흔들리지 않게)</summary>
        public void DrawCentered(float s, float y, float h, string text, int size, Color color, int steady = 0)
        {
            GUIStyle style = UiStyle.Label(steady > 0 ? steady : size, Color.white);
            var (r, shrink) = FitCenter(style.CalcSize(new GUIContent(text)).x, y, h, Screen.width, s, Board);
            string two = shrink < SmallestShrink ? SplitMiddle(text) : text;
            if (two != text)
            {
                // 세로로 든 휴대폰: 읽을 수 없게 작아지느니 같은 높이 안에 두 줄로
                (r, shrink) = FitCenter(style.CalcSize(new GUIContent(two)).x, y, h, Screen.width, s, Board);
                shrink = Mathf.Min(shrink, h / (2.5f * size));
                text = two;
            }
            UiStyle.Text(r, text, Mathf.Max(1, Mathf.FloorToInt(size * shrink)), color, TextAnchor.MiddleCenter);
        }

        /// <summary>퀵메시지 판의 맨 위 (판 높이 104). 아이템 칸이 있으면 그 이름 위로 올린다</summary>
        public static float QuickChatTop(float sh, float s, bool touch, bool item) => touch ? sh * 0.2f : sh - (item ? 280f : 240f) * s;

        /// <summary>아이템 이름 줄의 맨 위</summary>
        public static float ItemNameTop(float sh, float s) => sh - (92f + 46f + 34f) * s;

        /// <summary>가운데 큰 글자·결과 배너·색종이·쪽지·덮개 (다른 UI 위에 맨 나중에)</summary>
        public void DrawOverlays(float s, GameClient c)
        {
            float now = Time.realtimeSinceStartup;
            float dt = _lastTime < 0f ? 0f : Mathf.Min(0.1f, now - _lastTime);
            if (Event.current.type == EventType.Repaint) _lastTime = now;
            else dt = 0f;
            float sw = Screen.width, sh = Screen.height;

            UpdateMode(c, now);
            UpdateScore(c, now);
            DrawPops(s, sw, sh, now);
            DrawBomb(s, sw, sh, c);
            DrawModeLine(s, sw, sh, c);
            DrawGust(s, sw, sh, c, now);
            DrawItem(s, sw, sh, c, now);
            DrawLevelUp(s, sw, sh, now);

            // 가운데 큰 글자: 1.7배에서 0.35초 동안 톡 튀며 줄어든다
            if (_big != "")
            {
                float t = Mathf.Clamp01((now - _bigAt) / 0.35f);
                float scale = Mathf.Lerp(1.7f, 1f, BackOut(t));
                float a = Mathf.Clamp01((now - _bigAt) / 0.15f) * BigAlpha(_big, now - _bigAt);
                int size = Mathf.RoundToInt(96 * s * scale);
                float mid = BigCenter(sh, s, IsCoop(c), HasLine(c), ShowsAnnounce(c));
                DrawCentered(s, mid - size * 0.6f, size * 1.2f, _big, size, new Color(_bigColor.r, _bigColor.g, _bigColor.b, a), Mathf.RoundToInt(96 * s));
            }

            // 결과 배너: 0.3배에서 튀어나와 커진다
            if (_banner != "")
            {
                float t = Mathf.Clamp01((now - _bannerAt) / 0.5f);
                float scale = Mathf.Lerp(0.3f, 1f, ElasticOut(t));
                int size = Mathf.RoundToInt(64 * s * scale);
                DrawCentered(s, sh * 0.14f, 90 * s, _banner, size, _bannerColor, Mathf.RoundToInt(64 * s));
            }

            DrawConfetti(dt, s);

            if (_toast != "" && now < _toastUntil)
            {
                float a = Mathf.Clamp01((_toastUntil - now) / 0.4f);
                float w = Mathf.Min(640 * s, sw - 40 * s);
                var r = new Rect((sw - w) * 0.5f, 60 * s, w, 76 * s);
                UiStyle.Panel(r, new Color(0.16f, 0.17f, 0.36f, 0.85f * a));
                GUI.Label(r, _toast, UiStyle.Label(Mathf.RoundToInt(19 * s), new Color(1, 1, 1, a), TextAnchor.MiddleCenter));
            }

            // 화면 덮개: 월드가 없으면(접속·이동 중) 덮고, 생기면 걷어 낸다
            float target = c.LocalBody != null ? 0f : 1f;
            _fade = Mathf.MoveTowards(_fade, target, dt * (target > _fade ? 4f : 1.8f));
            if (_fade > 0.01f)
            {
                GUI.color = new Color(FadeColor.r, FadeColor.g, FadeColor.b, _fade);
                GUI.DrawTexture(new Rect(0, 0, sw, sh), Texture2D.whiteTexture);
                GUI.color = Color.white;
                if (c.LocalBody == null)
                    GUI.Label(new Rect(0, sh * 0.45f, sw, 40 * s), c.Status, UiStyle.Label(Mathf.RoundToInt(24 * s), new Color(0.25f, 0.3f, 0.55f, _fade), TextAnchor.MiddleCenter));
            }
        }

        void UpdateMode(GameClient c, float now)
        {
            Dictionary<string, object> st = c.ModeState;
            string phase = st != null ? MiniJson.Str(st, "phase") : "";
            string big = "";
            if (st != null)
            {
                float secs = Mathf.Max(0f, (MiniJson.Long(st, "phase_end_tick") - c.LatestTick) / (float)NetConfig.TickRate);
                if (phase == "countdown") big = secs > 0.05f ? Mathf.CeilToInt(secs).ToString() : "출발!";
                else if (phase == "playing")
                {
                    string my = MyStatus(st, c.MyId);
                    if (my == "out") big = "탈락!";
                    else if (my == "finished") big = "완주!";
                    else if (my == "late") big = "다음 판을 기다려요";
                    else if (secs > 0f && secs <= 5f) big = Mathf.CeilToInt(secs).ToString(); // 마지막 5초 카운트
                }
            }
            if (big != _big)
            {
                _big = big;
                _bigAt = now;
                PlayBigSound(big, phase);
                _bigColor = BigColors.TryGetValue(big, out Color col) ? col : new Color(1f, 0.6f, 0.75f);
            }

            bool showResults = phase == "results" && st != null && st.TryGetValue("results", out object ro) && ro is List<object> rl && rl.Count > 0;
            if (showResults && _lastPhase != "results") OnResults(c, st, now);
            if (!showResults) _banner = "";
            _lastPhase = phase;
        }

        // ---- 점수 팝업·콤보
        struct Pop
        {
            public string Text;
            public Color Color;
            public float At;
        }
        readonly List<Pop> _pops = new List<Pop>();
        Dictionary<string, object> _scoreState;
        long _score;
        long _combo;
        float _comboAt = -10f;

        /// <summary>보물 수집: 점수가 바뀌면 캐릭터 위로 "+3"이 떠오른다</summary>
        void UpdateScore(GameClient c, float now)
        {
            Dictionary<string, object> st = c.ModeState;
            if (st == null || ReferenceEquals(st, _scoreState)) return;
            _scoreState = st;
            if (MiniJson.Str(st, "mode") != "party" || MiniJson.Str(st, "phase") != "playing")
            {
                _score = _combo = 0;
                return;
            }
            Dictionary<string, object> me = MiniJson.Obj(MiniJson.Obj(st, "players"), c.MyId.ToString());
            long d = MiniJson.Long(me, "score") - _score, combo = MiniJson.Long(me, "combo");
            _score += d;
            if (d != 0) _pops.Add(new Pop { Text = d > 0 ? "+" + d : d.ToString(), Color = d < 0 ? new Color(1f, 0.45f, 0.45f) : d >= 3 ? new Color(1f, 0.6f, 0.85f) : new Color(1f, 0.9f, 0.4f), At = now });
            if (combo != _combo) _comboAt = now;
            _combo = combo;
        }

        void DrawPops(float s, float sw, float sh, float now)
        {
            _pops.RemoveAll(p => now - p.At > 0.9f);
            foreach (Pop p in _pops)
            {
                float t = (now - p.At) / 0.9f;
                int size = Mathf.RoundToInt(44 * s * Mathf.Lerp(1.5f, 1f, BackOut(Mathf.Clamp01(t * 4f))));
                DrawShadowed(new Rect(0, sh * (0.42f - 0.1f * t), sw, 60 * s), p.Text, size, new Color(p.Color.r, p.Color.g, p.Color.b, Mathf.Clamp01((1f - t) * 3f)));
            }
            float left = 2.5f - (now - _comboAt);
            if (_combo < 2 || left <= 0f) return;
            DrawShadowed(new Rect(0, sh * 0.7f, sw, 50 * s), $"{_combo}콤보", Mathf.RoundToInt(34 * s * (1f + 0.25f * Mathf.Clamp01(1f - (now - _comboAt) * 6f))), new Color(1f, 0.72f, 0.3f, Mathf.Clamp01(left)));
        }

        string _itemShown = "";
        float _itemAt;

        /// <summary>레이스: 들고 있는 아이템 칸(터치 화면은 버튼이 대신한다)과 슬립스트림 안내</summary>
        void DrawItem(float s, float sw, float sh, GameClient c, float now)
        {
            if (c.Drafting) DrawShadowed(new Rect(0, sh * 0.68f, sw, 40 * s), "바람 타는 중...", Mathf.RoundToInt(26 * s), new Color(0.75f, 0.95f, 1f));
            if (!c.HasItemSlot || UI.TouchControls.IsTouchActive) return;
            string item = c.CanUseItem || c.LocalBody != null && c.LocalBody.StunTime > 0f ? c.HeldItem : "";
            if (item != _itemShown)
            {
                _itemShown = item;
                _itemAt = now;
            }
            float size = 92 * s, pop = item == "" ? 1f : Mathf.Lerp(1.45f, 1f, BackOut(Mathf.Clamp01((now - _itemAt) / 0.3f)));
            var box = new Rect((sw - size) * 0.5f, sh - size - 46 * s, size, size);
            UiStyle.Panel(box, new Color(0.16f, 0.17f, 0.36f, item == "" ? 0.35f : 0.75f));
            if (item == "") return;
            float icon = size * 0.8f * pop;
            GUI.DrawTexture(new Rect(box.center.x - icon * 0.5f, box.center.y - icon * 0.5f, icon, icon), UI.MenuArt.Icon(item));
            DrawShadowed(new Rect(box.x - 150 * s, ItemNameTop(sh, s), size + 300 * s, 32 * s), $"Q  {Modes.GameMode.ItemName(item)} 쓰기", Mathf.RoundToInt(21 * s), new Color(1f, 0.92f, 0.5f));
        }

        /// <summary>미니게임 안내 한 줄 (부른 색, 팀 점수, 리본): 화면 위쪽 가운데</summary>
        void DrawModeLine(float s, float sw, float sh, GameClient c)
        {
            string line = c.HudLine(out Color color);
            if (string.IsNullOrEmpty(line)) return;
            DrawCentered(s, sh * 0.15f, 50 * s, line, Mathf.RoundToInt(34 * s), color);
        }

        bool _gustWarned;
        static readonly string[] Arrows = { "↑", "↗", "→", "↘", "↓", "↙", "←", "↖" };

        /// <summary>돌풍 이벤트: 불기 1.2초 전부터 바람 방향 화살표(내 화면 기준)와 "돌풍!", 예고가 시작될 때 소리 한 번</summary>
        void DrawGust(float s, float sw, float sh, GameClient c, float now)
        {
            if (!c.GustInfo(out Vector3 dir, out float secs))
            {
                _gustWarned = false;
                return;
            }
            if (!_gustWarned)
            {
                _gustWarned = true;
                GameAudio.Play(Sfx.Boost, 0.8f);
            }
            Camera cam = Camera.main;
            Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            float ang = Vector3.SignedAngle(fwd.sqrMagnitude > 0.001f ? fwd : Vector3.forward, dir, Vector3.up);
            string arrow = Arrows[((Mathf.RoundToInt(ang / 45f) % 8) + 8) % 8];
            string text = secs > 0f ? $"돌풍 온다! {arrow}" : $"돌풍! {arrow}";
            float beat = 1f + 0.08f * Mathf.Abs(Mathf.Sin(now * 9f));
            DrawCentered(s, GustTop(sh, s, IsCoop(c), HasLine(c), ShowsAnnounce(c)), 60 * s, text, Mathf.RoundToInt(38 * s * beat), new Color(0.6f, 0.9f, 1f), Mathf.RoundToInt(38 * s));
        }

        /// <summary>폭탄 돌리기: 내가 들었으면 크게, 아니면 누가 들었는지</summary>
        void DrawBomb(float s, float sw, float sh, GameClient c)
        {
            if (c.BombHolder == 0) return;
            int left = Mathf.CeilToInt(c.BombLeft);
            if (c.BombHolder == c.MyId)
            {
                float beat = 1f + 0.12f * Mathf.Abs(Mathf.Sin(c.BombLeft * Mathf.PI * (c.BombLeft < 3f ? 3f : 1f)));
                DrawShadowed(new Rect(0, sh * 0.66f, sw, 60 * s), $"폭탄 {left}초! 밀쳐서 넘겨요", Mathf.RoundToInt(36 * s * beat), new Color(1f, 0.4f, 0.35f));
                return;
            }
            string who = c.Remotes.TryGetValue(c.BombHolder, out RemotePlayer r) ? r.Nickname : "";
            DrawShadowed(new Rect(0, sh * 0.7f, sw, 40 * s), $"{who}에게 폭탄 {left}초{(c.CanShove ? " · 도망쳐요" : "")}", Mathf.RoundToInt(24 * s), new Color(1f, 0.8f, 0.4f));
        }

        static void PlayBigSound(string big, string phase)
        {
            if (big == "출발!") GameAudio.Play(Sfx.Go);
            else if (big == "완주!") GameAudio.Play(Sfx.Finish);
            else if (big.StartsWith("탈락")) GameAudio.Play(Sfx.Out);
            else if (int.TryParse(big, out int _)) GameAudio.Play(Sfx.Tick, phase == "countdown" ? 1f : 0.7f);
        }

        static string MyStatus(Dictionary<string, object> st, int myId)
        {
            Dictionary<string, object> players = MiniJson.Obj(st, "players");
            Dictionary<string, object> me = players != null ? MiniJson.Obj(players, myId.ToString()) : null;
            return me != null ? MiniJson.Str(me, "status") : "";
        }

        void OnResults(GameClient c, Dictionary<string, object> st, float now)
        {
            c.ClearAnnounce();
            Dictionary<string, object> mine = null;
            foreach (object o in (List<object>)st["results"])
                if (o is Dictionary<string, object> r && MiniJson.Long(r, "peer_id") == c.MyId) mine = r;
            int rank = mine != null ? (int)MiniJson.Long(mine, "rank") : 0;
            bool win = mine != null && mine.TryGetValue("win", out object w) && w is bool wb && wb;
            if (MiniJson.Str(st, "mode") == "coop")
            {
                _banner = win ? "미션 성공!" : "아쉬워요! 다음엔 꼭";
                _bannerColor = win ? new Color(0.4f, 0.85f, 0.6f) : new Color(0.55f, 0.65f, 1f);
                rank = win ? 1 : 99; // 성공하면 색종이
            }
            else if (rank == 1 && win)
            {
                _banner = "우승!";
                _bannerColor = new Color(1f, 0.72f, 0.2f);
            }
            else if (rank > 0 && (rank <= 3 || win))
            {
                _banner = $"{rank}위! 잘했어요";
                _bannerColor = new Color(1f, 0.55f, 0.7f);
            }
            else if (rank > 0)
            {
                _banner = $"아쉬워요! {rank}위";
                _bannerColor = new Color(0.55f, 0.65f, 1f);
            }
            else
            {
                _banner = "결과 발표";
                _bannerColor = new Color(1f, 0.6f, 0.75f);
            }
            _bannerAt = now;
            GameAudio.Play(win || (rank > 0 && rank <= 3) ? Sfx.Win : Sfx.Lose);
            if (rank > 0 && rank <= 3) SpawnConfetti();
            if (!c.Offline && mine != null)
            {
                // 오늘의 미션: 이번 판에 끝낸 것과 보너스 경험치 (결과표의 xp 에는 보너스가 빠져 있다)
                Dictionary<string, object> daily = MiniJson.Obj(mine, "daily");
                long bonus = daily != null ? MiniJson.Long(daily, "bonus_xp") : 0;
                if (daily != null && PlayerData.Instance.IsAvailable) PlayerData.Instance.ApplyDailyLocally(daily);
                string cleared = DailyMissions.ClearedText(daily);
                if (cleared != "") Toast(cleared, 6f);
                OnXp(MiniJson.Long(mine, "xp") + bonus, now);
            }
        }

        string _levelUp = "";
        float _levelUpAt;

        /// <summary>판이 끝나 레벨이 오르면 새로 열린 보상과 함께 알린다</summary>
        void OnXp(long xp, float now)
        {
            PlayerData data = PlayerData.Instance;
            if (!data.IsAvailable) return;
            int before = data.Level;
            data.AddXpLocally(xp);
            if (data.Level <= before) return;
            var rewards = new List<string>();
            for (int lv = before + 1; lv <= data.Level; lv++) if (Appearance.RewardAt(lv) != "") rewards.Add(Appearance.RewardAt(lv));
            _levelUp = $"레벨 업!  Lv {data.Level}" + (rewards.Count > 0 ? $"\n새 보상: {string.Join(", ", rewards)}  (메뉴 > 프로필에서 바꿔요)" : "");
            _levelUpAt = now;
            SpawnConfetti();
        }

        void DrawLevelUp(float s, float sw, float sh, float now)
        {
            float left = 7f - (now - _levelUpAt);
            if (_levelUp == "" || left <= 0f) return;
            string[] lines = _levelUp.Split('\n');
            float w = Mathf.Min(700 * s, sw - 40 * s), h = (lines.Length > 1 ? 96 : 62) * s, a = Mathf.Clamp01(left);
            var r = new Rect((sw - w) * 0.5f, sh * 0.76f, w, h);
            UiStyle.Panel(r, new Color(0.45f, 0.25f, 0.6f, 0.9f * a));
            DrawShadowed(new Rect(r.x, r.y + 8 * s, w, 46 * s), lines[0], Mathf.RoundToInt(34 * s), new Color(1f, 0.86f, 0.4f, a));
            if (lines.Length > 1) GUI.Label(new Rect(r.x, r.y + 56 * s, w, 30 * s), lines[1], UiStyle.Label(Mathf.RoundToInt(18 * s), new Color(1, 1, 1, a), TextAnchor.MiddleCenter));
        }

        void SpawnConfetti()
        {
            Color[] cols = { new Color(1f, 0.5f, 0.6f), new Color(1f, 0.8f, 0.3f), new Color(0.5f, 0.85f, 0.6f), new Color(0.5f, 0.7f, 1f), new Color(0.8f, 0.6f, 1f) };
            for (int i = 0; i < 90; i++)
            {
                _confetti.Add(new Confetto
                {
                    Pos = new Vector2(UnityEngine.Random.value * Screen.width, -10f - UnityEngine.Random.value * 120f),
                    Vel = new Vector2(UnityEngine.Random.Range(-60f, 60f), UnityEngine.Random.Range(140f, 260f)),
                    Color = cols[i % cols.Length],
                    Spin = UnityEngine.Random.Range(0f, 360f),
                    Size = UnityEngine.Random.Range(6f, 11f),
                });
            }
        }

        void DrawConfetti(float dt, float s)
        {
            for (int i = _confetti.Count - 1; i >= 0; i--)
            {
                Confetto p = _confetti[i];
                p.Pos += p.Vel * dt * s;
                p.Vel.y += 60f * dt;
                p.Spin += 240f * dt;
                _confetti[i] = p;
                if (p.Pos.y > Screen.height + 20f)
                {
                    _confetti.RemoveAt(i);
                    continue;
                }
                float wv = p.Size * s * Mathf.Abs(Mathf.Cos(p.Spin * Mathf.Deg2Rad)) + 2f;
                GUI.color = p.Color;
                GUI.DrawTexture(new Rect(p.Pos.x - wv * 0.5f, p.Pos.y, wv, p.Size * s * 0.6f), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        static void DrawShadowed(Rect r, string text, int size, Color color)
        {
            UiStyle.Text(r, text, size, color, TextAnchor.MiddleCenter);
        }

        static float BackOut(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }

        static float ElasticOut(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return Mathf.Pow(2f, -10f * t) * Mathf.Sin((t * 10f - 0.75f) * (2f * Mathf.PI / 3f)) + 1f;
        }
    }
}
