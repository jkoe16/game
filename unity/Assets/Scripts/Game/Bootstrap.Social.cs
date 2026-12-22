using System.Collections.Generic;
using PartyWorld.Auth;
using PartyWorld.Modes;
using PartyWorld.Net;
using PartyWorld.UI;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>게임 중 "함께" 창(사람들·친구·주간 랭킹)과 퀵메시지, 응원, 한 판 더, 처음 하는 게임 안내</summary>
    public partial class Bootstrap
    {
        enum SocialTab { People, Friends, Rank }

        SocialTab _socialTab = SocialTab.People;
        int _socialPage;
        int _reportPeer; // 신고 까닭을 고르는 중인 사람 (0 = 없음)
        float _askedAt = -100f;
        const int SocialRows = 6;

        static readonly Color Dim = new Color(1f, 1f, 1f, 0.75f);

        // ------------------------------------------------------------------ 화면에 겹치는 것들

        /// <summary>퀵메시지 줄 · 소식 · 탈락 뒤 할 일 (DrawInGame 이 매번 부른다)</summary>
        void DrawPlayTogether(float s)
        {
            float sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
            DrawFeed(s, sh);
            if (_client.ChatOpen) DrawQuickChat(s, sw, sh);

            float bw = 230 * s, y = sh * 0.6f;
            bool cheer = _client.CanCheer, next = _client.CanPickNextShow, watch = _client.CanWatchNext;
            int n = (cheer ? 1 : 0) + (next ? 1 : 0) + (watch ? 1 : 0);
            float x = (sw - (bw + 12 * s) * n + 12 * s) * 0.5f;
            if (_client.WatchName != "")
                UiStyle.Text(new Rect(0, y - 40 * s, sw, 34 * s), $"{_client.WatchName} 관전 중", Px(23, s), Color.white, TextAnchor.MiddleCenter);
            if (watch)
            {
                if (UiStyle.ColorButton(new Rect(x, y, bw, 48 * s), KeyHint("다음 사람 보기", "V"), Px(20, s), Blue)) _client.WatchNext();
                x += bw + 12 * s;
            }
            if (cheer)
            {
                float wait = _client.CheerWait;
                string text = wait > 0f ? $"응원 {Mathf.CeilToInt(wait)}초" : KeyHint("응원 보내기", "C");
                GUI.enabled = wait <= 0f;
                if (UiStyle.ColorButton(new Rect(x, y, bw, 48 * s), text, Px(20, s), Pink)) _client.RequestCheer();
                GUI.enabled = true;
                x += bw + 12 * s;
            }
            if (next && UiStyle.ColorButton(new Rect(x, y, bw, 48 * s), _client.NextShow ? "✓ 끝나면 다음 쇼로" : KeyHint("바로 다음 쇼 하기", "N"), Px(20, s), _client.NextShow ? new Color(0.3f, 0.75f, 0.5f) : Blue))
                _client.ToggleNextShow();
        }

        static string KeyHint(string text, string key) => TouchControls.IsTouchActive ? text : $"{text} ({key})";

        void DrawFeed(float s, float sh)
        {
            float now = Time.realtimeSinceStartup, y = sh * 0.4f;
            foreach (GameClient.Line line in _client.Feed)
            {
                float left = 6f - (now - line.At);
                if (left <= 0f) continue;
                UiStyle.Text(new Rect(14 * s, y, 420 * s, 26 * s), line.Text, Px(18, s), new Color(1f, 1f, 1f, Mathf.Clamp01(left)), TextAnchor.MiddleLeft);
                y += 27 * s;
            }
        }

        void DrawQuickChat(float s, float sw, float sh)
        {
            float w = 164 * s, h = 38 * s, gap = 8 * s, x0 = (sw - (w * 4f + gap * 3f)) * 0.5f;
            float y0 = GameHud.QuickChatTop(sh, s, TouchControls.IsTouchActive, _client.HasItemSlot);
            UiStyle.Panel(new Rect(x0 - 12 * s, y0 - 10 * s, w * 4f + gap * 3f + 24 * s, h * 2f + gap + 20 * s), new Color(0.16f, 0.17f, 0.36f, 0.8f));
            for (int i = 0; i < QuickChat.Messages.Length; i++)
            {
                var r = new Rect(x0 + i % 4 * (w + gap), y0 + i / 4 * (h + gap), w, h);
                string text = TouchControls.IsTouchActive ? QuickChat.Messages[i] : $"{i + 1}  {QuickChat.Messages[i]}";
                if (UiStyle.ColorButton(r, text, Px(17, s), Blue)) _client.RequestSay(i);
            }
        }

        /// <summary>결과 화면: 한 판 더 투표. 다음 줄을 그릴 y 를 돌려준다</summary>
        float DrawAgain(float s, float y)
        {
            if (!_client.CanVoteAgain) return y;
            var v = _client.AgainVotes();
            string text = (v.mine ? "✓ " : "") + KeyHint("한 판 더!", "R") + (v.all > 1 ? $"  {v.yes}/{v.all}" : "");
            if (UiStyle.ColorButton(new Rect(12 * s, y + 4 * s, 220 * s, 46 * s), text, Px(21, s), v.mine ? new Color(0.3f, 0.75f, 0.5f) : Pink)) _client.RequestAgain();
            return y + 54 * s;
        }

        /// <summary>방장: 다음 게임 규칙 바꾸기. 방장이 아니면 지금 규칙만 보인다</summary>
        float DrawHostRule(float s, float y)
        {
            Dictionary<string, object> x = MiniJson.Obj(_client.ModeState, "extra");
            if (x == null || !x.ContainsKey("rule")) return y;
            string rule = GameMode.RuleName(MiniJson.Str(x, "rule"));
            if (_client.IsHost)
            {
                if (Button(new Rect(12 * s, y + 2 * s, 250 * s, 38 * s), $"게임 규칙: {rule} ▶", s, 17)) _client.NextHostRule();
                return y + 46 * s;
            }
            if (MiniJson.Str(x, "rule") == "") return y;
            UiStyle.Text(new Rect(12 * s, y, 500 * s, 28 * s), $"방장이 고른 규칙: {rule}", Px(18, s), new Color(0.8f, 0.94f, 1f));
            return y + 28 * s;
        }

        /// <summary>광장: 주말 이벤트, 이번 주 공동 목표, 별 모으기</summary>
        float DrawPlazaNews(float s, float y)
        {
            WeekendEvent w = WeekendEvent.At(System.DateTime.UtcNow);
            if (w != null)
            {
                UiStyle.Text(new Rect(12 * s, y, 600 * s, 28 * s), $"{w.Name}!  모든 게임 경험치 +{WeekendEvent.BonusPercent}%", Px(19, s), new Color(1f, 0.72f, 0.85f));
                y += 28 * s;
            }
            Dictionary<string, object> x = MiniJson.Obj(_client.ModeState, "extra");
            if (x != null && x.TryGetValue("goal", out object go) && go is List<object> g && g.Count >= 3)
            {
                long n = System.Convert.ToInt64(g[0]), target = System.Convert.ToInt64(g[1]);
                string line = n >= target ? $"이번 주 함께 목표 달성! 일요일까지 경험치 +{g[2]}%" : $"이번 주 함께 목표: {n}/{target}판  (달성하면 모두 경험치 +{g[2]}%)";
                UiStyle.Text(new Rect(12 * s, y, 600 * s, 28 * s), line, Px(18, s), new Color(0.7f, 1f, 0.8f));
                y += 28 * s;
            }
            float left = _client.StarsLeft(out int mine);
            if (left > 0f)
                UiStyle.Text(new Rect(0, UnityEngine.Screen.height * 0.15f, UnityEngine.Screen.width, 50 * s), $"별 모으기!  {Mathf.CeilToInt(left)}초  ·  나 {mine}개", Px(32, s), new Color(1f, 0.92f, 0.45f), TextAnchor.MiddleCenter);
            return y;
        }

        // ------------------------------------------------------------------ 처음 하는 미니게임: 그림과 한 줄

        string _guideMode = "";
        bool _guideNew;

        /// <summary>처음 하는 미니게임이면 그림과 한 줄을 그리고 true (규칙 글 대신). 판이 시작되면 다음부터는 안 나온다</summary>
        bool DrawGuide(string mode, string phase, float s, float sw, float sh)
        {
            string line = ModeGuide.Line(mode);
            if (line == "") return false;
            string key = "guide_" + mode;
            if (_guideMode != mode)
            {
                _guideMode = mode;
                _guideNew = PlayerPrefs.GetInt(key, 0) == 0;
            }
            if (!_guideNew) return false;
            if (phase == "playing")
            {
                _guideNew = false;
                PlayerPrefs.SetInt(key, 1);
                PlayerPrefs.Save();
                return false;
            }
            float w = Mathf.Min(620 * s, sw - 40 * s), h = 150 * s, x = (sw - w) * 0.5f, y = sh * 0.54f, icon = 118 * s;
            UiStyle.Panel(new Rect(x, y, w, h), new Color(0.16f, 0.17f, 0.36f, 0.82f));
            GUI.DrawTexture(new Rect(x + 16 * s, y + (h - icon) * 0.5f, icon, icon), MenuArt.Icon(mode));
            float tx = x + icon + 32 * s, tw = w - icon - 44 * s;
            var big = new GUIStyle(UiStyle.Label(Px(25, s), new Color(1f, 0.92f, 0.5f), TextAnchor.MiddleLeft)) { wordWrap = true };
            GUI.Label(new Rect(tx, y + 12 * s, tw, 78 * s), line, big);
            bool shove = mode != "coop";
            string keys = TouchControls.IsTouchActive ? "왼쪽: 움직이기 · 오른쪽: 점프·다이브" + (shove ? "·밀치기" : "") : "WASD 이동 · Space 점프" + (shove ? " · E 밀치기" : "");
            GUI.Label(new Rect(tx, y + 96 * s, tw, 36 * s), keys, UiStyle.Label(Px(17, s), Color.white, TextAnchor.MiddleLeft));
            return true;
        }

        // ------------------------------------------------------------------ "함께" 창

        void OpenSocial(bool open)
        {
            _client.SocialOpen = open;
            _reportPeer = 0;
            _socialPage = 0;
            _askedAt = -100f;
            if (!open) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        void DrawSocial(float s)
        {
            float sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
            float w = Mathf.Min(600 * s, sw - 48 * s), h = Mathf.Min(470 * s, sh - 70 * s), x = (sw - w) * 0.5f, y = Mathf.Max(58 * s, (sh - h) * 0.5f);
            UiStyle.Panel(new Rect(x - 16 * s, y - 14 * s, w + 32 * s, h + 24 * s), new Color(0.13f, 0.14f, 0.32f, 0.94f));
            string[] tabs = { "사람들", "친구", "주간 랭킹" };
            float tw = (w - 64 * s) / 3f;
            for (int i = 0; i < tabs.Length; i++)
            {
                if (!UiStyle.ColorButton(new Rect(x + i * tw, y, tw - 8 * s, 42 * s), tabs[i], Px(18, s), (int)_socialTab == i ? Pink : Blue)) continue;
                _socialTab = (SocialTab)i;
                _socialPage = 0;
                _reportPeer = 0;
                _askedAt = -100f;
            }
            if (UiStyle.ColorButton(new Rect(x + w - 52 * s, y, 52 * s, 42 * s), "X", Px(18, s), new Color(0.5f, 0.5f, 0.62f)))
            {
                OpenSocial(false);
                return;
            }
            var body = new Rect(x, y + 54 * s, w, h - 54 * s);
            switch (_socialTab)
            {
                case SocialTab.People: DrawPeople(body, s); break;
                case SocialTab.Friends: DrawFriends(body, s); break;
                case SocialTab.Rank: DrawRank(body, s); break;
            }
        }

        static void RowText(Rect r, string text, float s, Color color) => GUI.Label(r, text, UiStyle.Label(Px(17, s), color, TextAnchor.MiddleLeft));

        /// <summary>아래쪽 쪽 넘기기. 줄이 한 쪽에 다 들어가면 그리지 않는다</summary>
        void DrawPages(Rect body, float s, int count)
        {
            int pages = Mathf.Max(1, (count + SocialRows - 1) / SocialRows);
            _socialPage = Mathf.Clamp(_socialPage, 0, pages - 1);
            if (pages == 1) return;
            float y = body.yMax - 40 * s;
            if (Button(new Rect(body.x, y, 70 * s, 36 * s), "◀", s, 17)) _socialPage = (_socialPage + pages - 1) % pages;
            GUI.Label(new Rect(body.x, y, body.width, 36 * s), $"{_socialPage + 1} / {pages}", UiStyle.Label(Px(16, s), Color.white, TextAnchor.MiddleCenter));
            if (Button(new Rect(body.xMax - 70 * s, y, 70 * s, 36 * s), "▶", s, 17)) _socialPage = (_socialPage + 1) % pages;
        }

        void DrawPeople(Rect body, float s)
        {
            var people = new List<RemotePlayer>();
            foreach (RemotePlayer r in _client.Remotes.Values) if (r != null && !BotBrain.IsBot(r.PeerId)) people.Add(r);
            if (people.Count == 0)
            {
                GUI.Label(body, "지금은 혼자예요. 초대 링크로 친구를 불러 보세요!", UiStyle.Label(Px(18, s), Dim, TextAnchor.MiddleCenter));
                return;
            }
            float row = 50 * s, bw = 84 * s, y = body.y;
            for (int i = _socialPage * SocialRows; i < people.Count && i < (_socialPage + 1) * SocialRows; i++)
            {
                RemotePlayer r = people[i];
                bool blocked = BlockList.Has(r.Nickname);
                string title = Titles.Name(r.Title);
                RowText(new Rect(body.x + 4 * s, y, body.width - 3f * bw - 8 * s, 42 * s), blocked ? "(차단함)" : (r.Level > 0 ? $"Lv{r.Level} " : "") + r.Nickname + (title != "" ? $"  「{title}」" : ""), s, Color.white);
                if (_reportPeer == r.PeerId)
                {
                    float rw = body.width / (ReportReasons.Names.Length + 1);
                    UiStyle.Panel(new Rect(body.x, y - 2 * s, body.width, 46 * s), new Color(0.13f, 0.14f, 0.32f, 1f));
                    for (int k = 0; k < ReportReasons.Names.Length; k++)
                        if (Button(new Rect(body.x + k * rw, y, rw - 6 * s, 42 * s), ReportReasons.Names[k], s, 14) && _client.Report(r.PeerId, k)) _reportPeer = 0;
                    if (Button(new Rect(body.x + ReportReasons.Names.Length * rw, y, rw - 6 * s, 42 * s), "취소", s, 15)) _reportPeer = 0;
                }
                else
                {
                    float bx = body.xMax - bw * 3f;
                    if (!blocked && Button(new Rect(bx, y, bw - 6 * s, 42 * s), "친구", s, 16)) _client.AskFriend(r.PeerId);
                    if (Button(new Rect(bx + bw, y, bw - 6 * s, 42 * s), blocked ? "차단 풀기" : "차단", s, blocked ? 14 : 16)) _client.SetBlocked(r.PeerId, !blocked);
                    if (Button(new Rect(bx + bw * 2f, y, bw - 6 * s, 42 * s), "신고", s, 16)) _reportPeer = r.PeerId;
                }
                y += row;
            }
            DrawPages(body, s, people.Count);
        }

        /// <summary>창이 열려 있는 동안 처음 한 번, 그 뒤 15초마다 새로 묻는다</summary>
        void AskAgain(string what)
        {
            if (Time.realtimeSinceStartup - _askedAt < 15f || !_client.AskSocial(what)) return;
            _askedAt = Time.realtimeSinceStartup;
        }

        static List<object> Rows(Dictionary<string, object> data) => data != null && data.TryGetValue("rows", out object o) ? o as List<object> : null;

        static bool IsOk(Dictionary<string, object> data) => data != null && data.TryGetValue("ok", out object o) && o is bool b && b;

        void DrawFriends(Rect body, float s)
        {
            AskAgain("friends");
            List<object> rows = Rows(_client.FriendsData);
            string empty = rows == null ? "불러오는 중..." : !IsOk(_client.FriendsData) ? "로그인하면 친구를 만들 수 있어요" : rows.Count == 0 ? "아직 친구가 없어요. '사람들'에서 친구를 눌러 보세요!\n서로 누르면 친구가 돼요" : "";
            if (empty != "")
            {
                GUI.Label(body, empty, UiStyle.Label(Px(18, s), Dim, TextAnchor.MiddleCenter));
                return;
            }
            float y = body.y, bw = 92 * s;
            for (int i = _socialPage * SocialRows; i < rows.Count && i < (_socialPage + 1) * SocialRows; i++)
            {
                if (!(rows[i] is Dictionary<string, object> f)) continue;
                bool on = f.TryGetValue("on", out object ob) && ob is bool b && b;
                string room = MiniJson.Str(f, "room");
                RowText(new Rect(body.x + 4 * s, y, body.width - 2f * bw, 42 * s), $"{(on ? "●" : "○")} {MiniJson.Str(f, "nick")}   {(on ? (room != "" ? $"방 {room}에서 노는 중" : "접속 중") : "")}", s, on ? new Color(0.6f, 1f, 0.7f) : Dim);
                bool here = room != "" && room == GatewayApi.RoomCodeOf(_client.Url);
                if (on && room != "" && !here && Button(new Rect(body.xMax - bw * 2f, y, bw - 6 * s, 42 * s), "따라가기", s, 15))
                {
                    FollowFriend(room);
                    return;
                }
                if (Button(new Rect(body.xMax - bw, y, bw - 6 * s, 42 * s), "친구 끊기", s, 14)) _client.RemoveFriend(MiniJson.Str(f, "key"));
                y += 50 * s;
            }
            DrawPages(body, s, rows.Count);
        }

        void FollowFriend(string room)
        {
            _roomCode = room;
            BackToMenu();
            JoinOnline("room");
        }

        void DrawRank(Rect body, float s)
        {
            AskAgain("rank");
            List<object> rows = Rows(_client.RankData);
            string empty = rows == null ? "불러오는 중..." : !IsOk(_client.RankData) ? "지금은 랭킹을 볼 수 없어요" : rows.Count == 0 ? "이번 주 첫 기록의 주인공이 되어 보세요!" : "";
            if (empty != "")
            {
                GUI.Label(body, empty, UiStyle.Label(Px(18, s), Dim, TextAnchor.MiddleCenter));
                return;
            }
            float y = body.y, line = Mathf.Min(34 * s, (body.height - 34 * s) / GameServer.RankSize);
            for (int i = 0; i < rows.Count && i < GameServer.RankSize; i++)
            {
                if (!(rows[i] is Dictionary<string, object> r)) continue;
                string nick = MiniJson.Str(r, "nick");
                Color c = nick == _client.Nickname ? new Color(1f, 0.65f, 0.8f) : GameHud.MedalColor(i + 1);
                RowText(new Rect(body.x + 8 * s, y, body.width * 0.65f, line), $"{i + 1}위   {(BlockList.Has(nick) ? "(차단함)" : nick)}", s, c);
                GUI.Label(new Rect(body.x, y, body.width - 8 * s, line), $"{MiniJson.Long(r, "xp")} XP", UiStyle.Label(Px(17, s), c, TextAnchor.MiddleRight));
                y += line;
            }
            GUI.Label(new Rect(body.x, body.yMax - 30 * s, body.width, 28 * s), "월요일마다 새로 시작해요", UiStyle.Label(Px(15, s), Dim, TextAnchor.MiddleCenter));
        }

        // ------------------------------------------------------------------ 칭호 고르기 (설정)

        const string TitleKey = "title_id";

        int ChosenTitle => _offline || !Auth.IsSignedIn ? 0 : Titles.Allowed(PlayerPrefs.GetInt(TitleKey, 0), Data.Stats);

        float DrawTitlePicker(float x, float y, float w, float s)
        {
            List<int> ids = Titles.EarnedIds(Data.Stats);
            int now = ChosenTitle, at = Mathf.Max(0, ids.IndexOf(now));
            string name = now == 0 ? "없음" : Titles.Name(now);
            GUI.Label(new Rect(x, y, LabelWidth * s, 42 * s), $"칭호 {ids.Count - 1}/{Titles.All.Length - 1}", UiStyle.Label(Px(18, s), Color.white, TextAnchor.MiddleLeft));
            if (Button(new Rect(x + LabelWidth * s, y, w - LabelWidth * s, 42 * s), ids.Count == 1 ? "첫 판을 하면 칭호가 생겨요" : $"{name} ▶", s, 17) && ids.Count > 1)
            {
                PlayerPrefs.SetInt(TitleKey, ids[(at + 1) % ids.Count]);
                PlayerPrefs.Save();
            }
            return y + 52 * s;
        }
    }
}
