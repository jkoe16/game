using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace PartyWorld.Auth
{
    /// <summary>캐릭터 외형 목록과 검사 (Godot appearance.gd 와 같은 순서·개수 — Firestore 규칙 범위와 맞춰야 함)</summary>
    public static class Appearance
    {
        public static readonly Color[] BodyColors =
        {
            new Color(1.00f, 0.66f, 0.74f), new Color(0.55f, 0.80f, 1.00f), new Color(1.00f, 0.85f, 0.40f),
            new Color(0.60f, 0.90f, 0.60f), new Color(0.78f, 0.65f, 1.00f), new Color(1.00f, 0.62f, 0.40f),
            new Color(0.95f, 0.95f, 0.95f), new Color(0.45f, 0.45f, 0.55f), new Color(0.95f, 0.38f, 0.45f),
            new Color(0.40f, 0.86f, 0.86f), new Color(0.66f, 0.47f, 0.36f), new Color(0.80f, 0.94f, 0.40f),
        };
        public static readonly string[] ColorNames = { "딸기우유", "하늘", "바나나", "민트", "라벤더", "귤", "구름", "먹구름", "체리", "소다", "초코", "라임" };
        /// <summary>새 항목은 뒤에만 추가 (저장된 프로필이 번호로 가리킴)</summary>
        public static readonly string[] HatNames = { "새싹", "없음", "캡모자", "왕관", "리본", "고양이 귀", "토끼 귀", "꽃 핀" };

        public static int SanitizeColor(long v) => v >= 0 && v < BodyColors.Length ? (int)v : 0;
        public static int SanitizeHat(long v) => v >= 0 && v < HatNames.Length ? (int)v : 0;
    }

    /// <summary>경험치 → 레벨 (Lv2=40, Lv3=160, Lv5=640, Lv10=3240)</summary>
    public static class Progression
    {
        public static int LevelForXp(long xp) => 1 + (int)Mathf.Floor(Mathf.Sqrt(Mathf.Max(xp, 0) / 40f));
        public static long XpForLevel(int level) => 40L * (level - 1) * (level - 1);

        public static float Progress(long xp)
        {
            int lv = LevelForXp(xp);
            long a = XpForLevel(lv), b = XpForLevel(lv + 1);
            return Mathf.Clamp01((float)(xp - a) / (b - a));
        }
    }

    /// <summary>
    /// 로그인한 플레이어 자신의 Firestore 데이터 (클라이언트 쪽).
    ///  profiles/{uid}: 닉네임·외형 — 본인만 수정 (보안 규칙이 형식 검사)
    ///  stats/{uid}: 플레이 기록 — 읽기만 (게임 서버만 기록)
    /// </summary>
    public class PlayerData
    {
        public static PlayerData Instance { get; } = new PlayerData(FirebaseAuth.Instance);

        readonly FirebaseAuth _auth;
        readonly FirestoreClient _fs;

        public string Nickname = "";
        public int Color;
        public int Hat;
        public bool HasProfile;
        public Dictionary<string, object> Stats = new Dictionary<string, object>();

        public PlayerData(FirebaseAuth auth)
        {
            _auth = auth;
            _fs = new FirestoreClient(auth.Config.projectId, auth.GetValidIdToken, auth.Config.FirestoreBaseUrl);
        }

        public bool IsAvailable => _auth.IsConfigured && _auth.IsSignedIn;
        public long Xp => MiniJson.Long(Stats, "xp");
        public long Sessions => MiniJson.Long(Stats, "sessions");
        public long PlaySeconds => MiniJson.Long(Stats, "playSeconds");

        /// <summary>오류 문장 ("" = 성공). 프로필이 아직 없으면 성공 + HasProfile=false</summary>
        public async Task<string> LoadProfile()
        {
            if (!IsAvailable) return "not_signed_in";
            DocResult r = await _fs.GetDoc("profiles/" + _auth.Uid);
            if (r.Ok)
            {
                Nickname = Game.GameServer.SanitizeNickname(MiniJson.Str(r.Data, "nickname"));
                Dictionary<string, object> app = MiniJson.Obj(r.Data, "appearance");
                Color = Appearance.SanitizeColor(MiniJson.Long(app, "color"));
                Hat = Appearance.SanitizeHat(MiniJson.Long(app, "hat"));
                HasProfile = Nickname != "";
                return "";
            }
            if (r.Status == 404)
            {
                HasProfile = false;
                return "";
            }
            return r.Error;
        }

        public async Task<string> SaveProfile(string nickname, int color, int hat)
        {
            if (!IsAvailable) return "not_signed_in";
            string nick = Game.GameServer.SanitizeNickname(nickname);
            if (nick == "") return "bad_nickname";
            color = Appearance.SanitizeColor(color);
            hat = Appearance.SanitizeHat(hat);
            if (HasProfile && nick == Nickname && color == Color && hat == Hat) return ""; // 바뀐 것 없음
            DocResult r = await _fs.SetFields("profiles/" + _auth.Uid, new Dictionary<string, object>
            {
                { "nickname", nick },
                { "appearance", new Dictionary<string, object> { { "color", color }, { "hat", hat } } },
            });
            if (!r.Ok) return r.Error;
            Nickname = nick;
            Color = color;
            Hat = hat;
            HasProfile = true;
            return "";
        }

        public async Task<string> LoadStats()
        {
            if (!IsAvailable) return "not_signed_in";
            DocResult r = await _fs.GetDoc("stats/" + _auth.Uid);
            Stats = r.Ok ? r.Data : new Dictionary<string, object>();
            return r.Ok || r.Status == 404 ? "" : r.Error;
        }

        public void Clear()
        {
            Nickname = "";
            Color = Hat = 0;
            HasProfile = false;
            Stats = new Dictionary<string, object>();
        }
    }
}
