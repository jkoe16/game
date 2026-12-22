using System.Collections.Generic;
using PartyWorld.Auth;
using PartyWorld.Net;
using PartyWorld.Sandbox;
using PartyWorld.Sound;
using PartyWorld.UI;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>시작 메뉴 · 꾸미기 · 설정 화면 (배치는 MenuLayout, 캐릭터는 MenuStage)</summary>
    public partial class Bootstrap
    {
        struct GameCard
        {
            public string Mode, Name, Hint;
            public Color Color;
        }

        static readonly GameCard[] GameCards =
        {
            new GameCard { Mode = "show_race", Name = "파티 쇼", Hint = "5라운드 탈락전", Color = new Color(0.98f, 0.66f, 0.16f) },
            new GameCard { Mode = "obstacle_race", Name = "장애물 레이스", Hint = "피하고 뛰어넘기", Color = new Color(0.3f, 0.66f, 0.98f) },
            new GameCard { Mode = "survival", Name = "최후의 생존자", Hint = "끝까지 버티기", Color = new Color(0.62f, 0.47f, 0.95f) },
            new GameCard { Mode = "racing", Name = "레이싱", Hint = "트랙 달리기", Color = new Color(1f, 0.56f, 0.32f) },
            new GameCard { Mode = "coop", Name = "협동 미션", Hint = "함께 발판 밟기", Color = new Color(0.26f, 0.74f, 0.56f) },
            new GameCard { Mode = "party", Name = "보물 수집", Hint = "금화 많이 모으기", Color = new Color(0.96f, 0.45f, 0.62f) },
            new GameCard { Mode = "color_floor", Name = "색깔 발판", Hint = "부르는 색으로", Color = new Color(0.95f, 0.5f, 0.78f) },
            new GameCard { Mode = "memory_tiles", Name = "기억 타일", Hint = "색 자리 기억하기", Color = new Color(0.45f, 0.52f, 0.95f) },
            new GameCard { Mode = "ribbon_tag", Name = "리본 뺏기", Hint = "밀쳐서 뺏기", Color = new Color(0.98f, 0.42f, 0.55f) },
            new GameCard { Mode = "team_ball", Name = "팀 공놀이", Hint = "골대에 넣기", Color = new Color(0.32f, 0.72f, 0.45f) },
            new GameCard { Mode = "jump_club", Name = "줄넘기 무대", Hint = "막대 뛰어넘기", Color = new Color(0.66f, 0.42f, 0.92f) },
            new GameCard { Mode = "hill", Name = "언덕 차지하기", Hint = "원 안에서 버티기", Color = new Color(0.9f, 0.66f, 0.2f) },
            new GameCard { Mode = "meteor", Name = "별똥별 피하기", Hint = "그림자 피하기", Color = new Color(0.36f, 0.44f, 0.88f) },
            new GameCard { Mode = "hex_fall", Name = "육각 타일", Hint = "멈추면 떨어져요", Color = new Color(0.95f, 0.5f, 0.66f) },
            new GameCard { Mode = "bomb_tag", Name = "폭탄 돌리기", Hint = "밀쳐서 넘기기", Color = new Color(0.42f, 0.38f, 0.58f) },
            new GameCard { Mode = "trap_race", Name = "함정 레이스", Hint = "함정 놓고 달리기", Color = new Color(0.24f, 0.68f, 0.7f) },
        };

        static readonly Color Pink = new Color(1f, 0.45f, 0.6f);
        static readonly Color Blue = new Color(0.43f, 0.49f, 0.92f);
        static readonly Color Cream = new Color(1f, 0.88f, 0.5f);

        /// <summary>서버 주소 입력·이동 시험장·내 PC로 서버 열기는 개발과 같은 와이파이 놀이용이라 PC판에만 둔다</summary>
        static bool IsPc => Application.platform != RuntimePlatform.WebGLPlayer && !Application.isMobilePlatform;

        MenuStage _stage;
        Screen _settingsFrom = Screen.Menu;
        string _oldNickname = ""; // 꾸미기를 취소하면 되돌릴 값
        int _oldColor, _oldHat;

        /// <summary>메뉴 화면일 때만 캐릭터 무대를 세워 둔다</summary>
        void UpdateStage()
        {
            bool show = _client == null && _sandbox == null && _server == null && (_screen == Screen.Menu || _screen == Screen.Profile);
            if (!show) CloseStage();
            else if (_stage == null) _stage = MenuStage.Open(_color, _hat);
            else _stage.Wear(_color, _hat);
        }

        void CloseStage()
        {
            if (_stage == null) return;
            _stage.Close();
            _stage = null;
        }

        /// <summary>캐릭터를 누르면 인사·춤·만세</summary>
        void TouchStage(Rect r)
        {
            if (_stage == null) return;
            if (Event.current.type != EventType.MouseDown || !r.Contains(Event.current.mousePosition)) return;
            Event.current.Use();
            GameAudio.Play(Sfx.Click);
            _stage.Trick();
        }

        // ------------------------------------------------------------------ 시작 메뉴

        void DrawMenu()
        {
            MenuLayout l = MenuLayout.Compute(UnityEngine.Screen.width, UnityEngine.Screen.height);
            float s = l.S;
            DrawProfileChip(l.Profile, s);
            if (UiStyle.ColorButton(l.Settings, "설정", Px(18, s), Blue)) OpenSettings();

            DrawTitle(l.Title, s, l.Wide);
            if (_stage != null) _stage.Draw(l.Character);
            if (!_offline && Auth.IsSignedIn && Data.IsAvailable) DrawDaily(l.Daily, s);
            // 꾸미기 버튼은 캐릭터 위에 겹칠 수 있다: 그리기는 캐릭터 먼저, 누르기는 버튼 먼저
            if (UiStyle.ColorButton(l.Dress, "꾸미기", Px(19, s), Blue)) OpenDress();
            TouchStage(l.Character);

            if (UiStyle.ColorButton(l.Play, "친구들과 놀기", Px(34, s), Pink)) JoinOnline("quick");
            _roomCode = TextInput.Field("room", l.Code, _roomCode, 8, Px(21, s), TextInput.Kind.RoomCode, "친구 방 코드");
            if (UiStyle.ColorButton(l.Enter, "방 입장", Px(20, s), Blue)) JoinOnline("room");
            if (UiStyle.ColorButton(l.Create, "방 만들기", Px(20, s), Blue)) JoinOnline("create");
            if (_message != "") DrawNote(l.Note, _message, _messageIsError ? new Color(1f, 0.78f, 0.7f) : Color.white, s);
            else if (_inviteNote != "") DrawNote(l.Note, _inviteNote, Cream, s);
            else if (Modes.WeekendEvent.At(System.DateTime.UtcNow) is Modes.WeekendEvent weekend) DrawNote(l.Note, $"{weekend.Name}!  온라인 경험치 +{Modes.WeekendEvent.BonusPercent}%", Cream, s);

            UiStyle.Text(l.CardsLabel, l.Wide ? "봇과 바로 하기  (연습이라 경험치는 안 쌓여요)" : "봇과 바로 하기 (연습)", Px(21, s), Color.white, TextAnchor.MiddleLeft);
            if (UiStyle.ColorButton(l.Plaza, "혼자 광장", Px(17, s), Blue)) Join(true, "");
            for (int i = 0; i < GameCards.Length; i++)
            {
                if (DrawCard(l.Cards[i], GameCards[i], s)) Join(true, "", "", null, CardMode(GameCards[i].Mode));
            }
            string server = _wake.Label();
            UiStyle.Text(l.Footer, (server != "" ? server + "  ·  " : "") + "버전 " + BuildInfo.Version, Px(14, s),
                _wake.Status == ServerWake.State.Failed ? new Color(1f, 0.85f, 0.6f) : Color.white, TextAnchor.MiddleLeft);
        }

        static int Px(float size, float s) => Mathf.RoundToInt(size * s);

        /// <summary>오늘의 미션 3개와 진행 (서버가 세고, 판이 끝나 메뉴로 오면 다시 읽은 기록)</summary>
        void DrawDaily(Rect r, float s)
        {
            UiStyle.Panel(r, new Color(0.16f, 0.17f, 0.36f, 0.72f));
            float pad = 8 * s, line = (r.height - pad * 2f) / 4f;
            UiStyle.Text(new Rect(r.x + pad, r.y + pad, r.width - pad * 2f, line), "오늘의 미션", Px(15, s), Cream, TextAnchor.MiddleLeft);
            var view = DailyMissions.View(Data.Daily, DailyMissions.DayKey(System.DateTime.UtcNow));
            var style = new GUIStyle(UiStyle.Label(Px(13, s), Color.white, TextAnchor.MiddleLeft)) { richText = true, clipping = TextClipping.Clip };
            for (int i = 0; i < view.Count; i++)
            {
                var m = view[i];
                string text = m.done ? $"<color=#7CF08A>완료</color>  {m.text}" : $"{m.text}  <color=#FFE08A>{m.p}/{m.target}</color>";
                GUI.Label(new Rect(r.x + pad, r.y + pad + line * (i + 1), r.width - pad * 2f, line), text, style);
            }
        }

        static void DrawTitle(Rect r, float s, bool wide)
        {
            TextAnchor anchor = wide ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
            UiStyle.Text(new Rect(r.x, r.y, r.width, r.height * 0.68f), "3D PARTY WORLD", Px(wide ? 52 : 44, s), Cream, anchor);
            UiStyle.Text(new Rect(r.x, r.y + r.height * 0.68f, r.width, r.height * 0.32f), "친구들과 함께하는 하늘 위 파티 게임", Px(18, s), Color.white, anchor);
        }

        static void DrawNote(Rect r, string text, Color color, float s)
        {
            UiStyle.Panel(r, UiStyle.PanelColor);
            var style = new GUIStyle(UiStyle.Label(Px(16, s), color, TextAnchor.MiddleCenter)) { wordWrap = true };
            GUI.Label(new Rect(r.x + 10 * s, r.y, r.width - 20 * s, r.height), text, style);
        }

        /// <summary>왼쪽 위 이름표: 레벨, 닉네임, 다음 레벨까지 막대 (로그인하지 않았으면 닉네임만)</summary>
        void DrawProfileChip(Rect r, float s)
        {
            UiStyle.Panel(r, UiStyle.PanelColor);
            bool guestOnly = _offline || !Auth.IsSignedIn;
            float pad = 12 * s, badge = guestOnly ? 0f : 62 * s;
            if (!guestOnly)
            {
                UiStyle.Panel(new Rect(r.x + 6 * s, r.y + 7 * s, badge, r.height - 14 * s), new Color(1f, 0.72f, 0.2f).linear);
                GUI.Label(new Rect(r.x + 6 * s, r.y + 7 * s, badge, r.height - 14 * s), "Lv " + Data.Level, UiStyle.Label(Px(17, s), new Color(0.28f, 0.16f, 0.05f), TextAnchor.MiddleCenter));
            }
            float x = r.x + badge + pad, w = r.xMax - pad - x;
            GUI.Label(new Rect(x, r.y + 5 * s, w, 24 * s), _nickname, UiStyle.Label(Px(18, s), Color.white, TextAnchor.MiddleLeft));
            var line = new Rect(x, r.y + 31 * s, w, 14 * s);
            if (guestOnly)
            {
                GUI.Label(line, "로그인하면 기록이 남아요", UiStyle.Label(Px(13, s), new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleLeft));
                return;
            }
            GUI.color = new Color(0f, 0f, 0.1f, 0.5f);
            GUI.DrawTexture(new Rect(line.x, line.y + 2 * s, line.width, 8 * s), Texture2D.whiteTexture);
            GUI.color = Cream.linear;
            GUI.DrawTexture(new Rect(line.x, line.y + 2 * s, line.width * Progression.Progress(Data.Xp), 8 * s), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        /// <summary>쇼 카드는 1라운드 미니게임을 무작위로 고른다</summary>
        static string CardMode(string mode)
        {
            if (mode != Modes.ShowPlan.First.Id) return mode;
            List<Modes.ShowPlan.Stage> first = Modes.ShowPlan.Round(0);
            return first[UnityEngine.Random.Range(0, first.Count)].Id;
        }

        static bool DrawCard(Rect r, GameCard card, float s)
        {
            bool pressed = UiStyle.ColorButton(r, "", 10, card.Color);
            if (Event.current.type == EventType.Repaint)
            {
                bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
                float grow = hover ? 1.08f : 1f;
                if (r.width >= 190 * s)
                {
                    // 가로로 긴 카드: 그림 왼쪽, 이름·설명 오른쪽
                    float icon = (r.height - 10 * s) * grow;
                    GUI.DrawTexture(new Rect(r.x + 6 * s + (r.height - 10 * s - icon) * 0.5f, r.center.y - icon * 0.5f, icon, icon), MenuArt.Icon(card.Mode));
                    float tx = r.x + r.height, tw = r.xMax - tx - 4 * s;
                    UiStyle.Text(new Rect(tx, r.center.y - 25 * s, tw, 26 * s), card.Name, Px(18, s), Color.white, TextAnchor.MiddleLeft);
                    UiStyle.Text(new Rect(tx, r.center.y + 2 * s, tw, 20 * s), card.Hint, Px(13, s), new Color(1f, 1f, 1f, 0.95f), TextAnchor.MiddleLeft);
                }
                else
                {
                    // 좁은 카드: 그림 위, 이름 아래
                    float text = 24 * s, icon = Mathf.Min(r.height - text - 8 * s, r.width * 0.7f) * grow;
                    var center = new Vector2(r.center.x, r.y + 4 * s + (r.height - text - 4 * s) * 0.5f);
                    GUI.DrawTexture(new Rect(center.x - icon * 0.5f, center.y - icon * 0.5f, icon, icon), MenuArt.Icon(card.Mode));
                    UiStyle.Text(new Rect(r.x, r.yMax - text - 2 * s, r.width, text), card.Name, Px(r.width < 100 * s ? 13 : 15, s), Color.white, TextAnchor.MiddleCenter);
                }
            }
            return pressed;
        }

        // ------------------------------------------------------------------ 꾸미기

        void OpenDress()
        {
            _oldNickname = _nickname;
            _oldColor = _color;
            _oldHat = _hat;
            _message = "";
            _screen = Screen.Profile;
        }

        /// <summary>색·모자를 고르면 캐릭터가 바로 갈아입는다. 잠긴 것도 입혀 볼 수 있지만 저장은 안 된다.</summary>
        void DrawProfile()
        {
            MenuLayout l = MenuLayout.Compute(UnityEngine.Screen.width, UnityEngine.Screen.height);
            float s = l.S;
            if (_stage != null) _stage.Draw(l.DressCharacter);
            TouchStage(l.DressCharacter);
            Rect p = l.DressPanel;
            UiStyle.Panel(p, UiStyle.PanelColor);
            float x = p.x + 22 * s, w = p.width - 44 * s, y = p.y + 14 * s;
            bool first = !_offline && Auth.IsSignedIn && !Data.HasProfile;
            UiStyle.Text(new Rect(x, y, w, 32 * s), first ? "처음 오셨네요! 캐릭터를 만들어 주세요" : "꾸미기", Px(23, s), Cream, TextAnchor.MiddleCenter);
            y += 38 * s;
            y = Field("닉네임 (2~16자, 한글·영문·숫자·_)", ref _nickname, x, y, w, s);

            Caption(x, y, w, s, "몸 색", Appearance.ColorNames[_color], Appearance.ColorLevel(_color));
            y += 30 * s;
            float cell = w / 8f;
            for (int i = 0; i < Appearance.BodyColors.Length; i++)
            {
                var r = new Rect(x + i % 8 * cell + 3 * s, y + i / 8 * 50 * s, cell - 6 * s, 44 * s);
                if (i == _color) UiStyle.Panel(new Rect(r.x - 4 * s, r.y - 4 * s, r.width + 8 * s, r.height + 8 * s), Color.white);
                if (UiStyle.ColorButton(r, LockText(Appearance.ColorLevel(i)), Px(14, s), Appearance.BodyColors[i])) _color = i;
            }
            y += 106 * s;

            Caption(x, y, w, s, "모자", Appearance.HatNames[_hat], Appearance.HatLevel(_hat));
            y += 30 * s;
            cell = w / 4f;
            for (int i = 0; i < Appearance.HatNames.Length; i++)
            {
                var r = new Rect(x + i % 4 * cell + 3 * s, y + i / 4 * 55 * s, cell - 6 * s, 49 * s);
                string locked = LockText(Appearance.HatLevel(i));
                if (UiStyle.ColorButton(r, locked == "" ? Appearance.HatNames[i] : "", Px(15, s), i == _hat ? Pink : Blue)) _hat = i;
                if (locked == "") continue;
                UiStyle.Text(new Rect(r.x, r.y + 3 * s, r.width, 22 * s), Appearance.HatNames[i], Px(15, s), Color.white, TextAnchor.MiddleCenter);
                UiStyle.Text(new Rect(r.x, r.y + 24 * s, r.width, 17 * s), locked, Px(12, s), Cream, TextAnchor.MiddleCenter);
            }
            y += 168 * s;

            if (_message != "")
            {
                var style = new GUIStyle(UiStyle.Label(Px(15, s), _messageIsError ? new Color(1f, 0.75f, 0.65f) : Color.white, TextAnchor.MiddleCenter)) { wordWrap = true };
                GUI.Label(new Rect(x, y, w, 36 * s), _message, style);
            }
            y = p.yMax - 66 * s;
            float half = (w - 10 * s) * 0.5f;
            if (!first && UiStyle.ColorButton(new Rect(x, y, half, 50 * s), "취소", Px(21, s), Blue))
            {
                _nickname = _oldNickname;
                _color = _oldColor;
                _hat = _oldHat;
                _message = "";
                _screen = Screen.Menu;
                return;
            }
            Rect save = first ? new Rect(x, y, w, 50 * s) : new Rect(x + half + 10 * s, y, half, 50 * s);
            int need = Mathf.Max(Appearance.ColorLevel(_color), Appearance.HatLevel(_hat));
            if (need > Data.Level) UiStyle.Text(save, $"Lv {need}에 열려요", Px(20, s), new Color(1f, 0.78f, 0.62f), TextAnchor.MiddleCenter);
            else if (UiStyle.ColorButton(save, _offline || !Auth.IsSignedIn ? "확인" : "저장", Px(21, s), Pink)) ConfirmDress();
        }

        void ConfirmDress()
        {
            if (!_offline && Auth.IsSignedIn)
            {
                _ = SaveProfile();
                return;
            }
            string nick = GameServer.SanitizeNickname(_nickname);
            if (nick == "")
            {
                SetMessage("닉네임은 2~16자, 한글·영문·숫자·_ 만 쓸 수 있어요", true);
                return;
            }
            _nickname = nick;
            _message = "";
            _screen = Screen.Menu;
        }

        string LockText(int level) => level > Data.Level ? "Lv " + level : "";

        void Caption(float x, float y, float w, float s, string label, string value, int level)
        {
            GUI.Label(new Rect(x, y, w, 26 * s), $"{label}:  {value}{(level > Data.Level ? $"  (Lv {level}에 열려요)" : "")}", UiStyle.Label(Px(17, s), Color.white, TextAnchor.MiddleLeft));
        }

        // ------------------------------------------------------------------ 설정

        void OpenSettings()
        {
            _settingsFrom = _screen;
            _message = "";
            _screen = Screen.Settings;
        }

        float _settingsHeight = 400f; // 지난번에 그린 내용의 높이 (판을 여기에 맞춘다)

        void DrawSettings(float s)
        {
            float w = Mathf.Min(520 * s, UnityEngine.Screen.width - 64 * s), h = _settingsHeight * s;
            float x = (UnityEngine.Screen.width - w) * 0.5f, top = Mathf.Max(20 * s, (UnityEngine.Screen.height - h) * 0.5f);
            UiStyle.Panel(new Rect(x - 24 * s, top - 18 * s, w + 48 * s, h + 30 * s), UiStyle.PanelColor);
            UiStyle.Text(new Rect(x, top, w, 34 * s), "설정", Px(26, s), Cream, TextAnchor.MiddleCenter);
            float y = DrawOptions(x, top + 44 * s, w, s) + 4 * s;
            if (_message != "")
            {
                DrawNote(new Rect(x, y, w, 44 * s), _message, _messageIsError ? new Color(1f, 0.78f, 0.7f) : Color.white, s);
                y += 54 * s;
            }
            y = DrawSettingRows(x, y, w, s);
            if (Event.current.type == EventType.Repaint) _settingsHeight = (y - top) / s;
        }

        float DrawSettingRows(float x, float y, float w, float s)
        {
            float half = (w - 10 * s) * 0.5f;
            if (_settingsFrom == Screen.Menu && Auth.IsConfigured)
            {
                if (_offline || !Auth.IsSignedIn)
                {
                    if (Button(new Rect(x, y, w, 46 * s), "로그인하기", s, 20))
                    {
                        _screen = Screen.Login;
                        _message = "";
                    }
                }
                else
                {
                    GUI.Label(new Rect(x, y, w, 24 * s), $"{Auth.DisplayAccount}  ·  {MiniJson.Long(Data.Stats, "matches")}판 · {MiniJson.Long(Data.Stats, "wins")}승",
                        UiStyle.Label(Px(16, s), new Color(0.9f, 0.95f, 1f), TextAnchor.MiddleCenter));
                    y = DrawTitlePicker(x, y + 32 * s, w, s);
                    bool guest = Auth.IsAnonymous;
                    if (guest && Button(new Rect(x, y, half, 46 * s), "계정 저장", s, 20))
                    {
                        _screen = Screen.LinkEmail;
                        SetMessage("게스트 기록을 이메일 계정에 옮겨 둬요 (다른 기기에서도 이어서)", false);
                    }
                    if (Button(guest ? new Rect(x + half + 10 * s, y, half, 46 * s) : new Rect(x, y, w, 46 * s), "로그아웃", s, 20)) SignOut();
                }
                y += 56 * s;
            }
            if (IsPc && _settingsFrom == Screen.Menu)
            {
                y = Field("서버 주소", ref _url, x, y, w, s, TextInput.Kind.Url);
                if (Button(new Rect(x, y, half, 42 * s), "내 PC로 서버 열기", s, 17)) HostLocal();
                if (Button(new Rect(x + half + 10 * s, y, half, 42 * s), "이동 시험장", s, 17))
                {
                    _screen = Screen.Menu;
                    _message = "";
                    CloseStage();
                    _sandbox = new GameObject("MovementSandbox").AddComponent<MovementSandbox>();
                    _sandbox.ShowHud = false;
                    return y;
                }
                y += 52 * s;
            }
            if (Button(new Rect(x, y, w, 50 * s), "닫기", s, 22, true))
            {
                _screen = _settingsFrom;
                _message = "";
            }
            return y + 58 * s;
        }
    }
}
