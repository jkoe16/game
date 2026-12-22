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
            // 레벨 보상
            new Color(1.00f, 0.74f, 0.16f), new Color(0.24f, 0.28f, 0.62f), new Color(1.00f, 0.32f, 0.72f), new Color(0.55f, 0.30f, 0.90f),
        };
        public static readonly string[] ColorNames = { "딸기우유", "하늘", "바나나", "민트", "라벤더", "귤", "구름", "먹구름", "체리", "소다", "초코", "라임", "황금", "밤하늘", "네온 핑크", "은하수" };
        /// <summary>새 항목은 뒤에만 추가 (저장된 프로필이 번호로 가리킴)</summary>
        public static readonly string[] HatNames = { "새싹", "없음", "캡모자", "왕관", "리본", "고양이 귀", "토끼 귀", "꽃 핀", "파티 모자", "선글라스", "마법사 모자", "천사 고리" };

        /// <summary>레벨 보상: 처음 12색·모자 8개는 누구나, 그 뒤는 이 레벨부터 (번호 순서대로)</summary>
        public const int FreeColors = 12, FreeHats = 8;
        static readonly int[] ColorLevels = { 2, 4, 6, 8 };
        static readonly int[] HatLevels = { 3, 5, 7, 10 };
        public static int ColorLevel(int i) => i < FreeColors ? 1 : ColorLevels[i - FreeColors];
        public static int HatLevel(int i) => i < FreeHats ? 1 : HatLevels[i - FreeHats];
        public static int RandomFreeColor() => Random.Range(0, FreeColors);

        /// <summary>그 레벨에 열리는 보상 이름 ("" = 없음)</summary>
        public static string RewardAt(int level)
        {
            int c = System.Array.IndexOf(ColorLevels, level), h = System.Array.IndexOf(HatLevels, level);
            return c >= 0 ? $"몸 색 '{ColorNames[FreeColors + c]}'" : h >= 0 ? $"'{HatNames[FreeHats + h]}'" : "";
        }

        /// <summary>다음 보상이 있는 레벨 (더 없으면 0)</summary>
        public static int NextRewardLevel(int level)
        {
            for (int lv = level + 1; lv <= 10; lv++) if (RewardAt(lv) != "") return lv;
            return 0;
        }

        /// <summary>멀리서 보면 헷갈릴 만큼 비슷한 색인지 (바나나·황금, 하늘·소다 등)</summary>
        public static bool LooksAlike(int a, int b)
        {
            Color d = BodyColors[SanitizeColor(a)] - BodyColors[SanitizeColor(b)];
            return new Vector3(d.r, d.g, d.b).magnitude < 0.35f;
        }

        public static int SanitizeColor(long v) => v >= 0 && v < BodyColors.Length ? (int)v : 0;
        public static int SanitizeHat(long v) => v >= 0 && v < HatNames.Length ? (int)v : 0;
        /// <summary>아직 열리지 않은 것은 기본값으로 (서버가 입장할 때 확인)</summary>
        public static int AllowedColor(int color, int level) => level >= ColorLevel(color) ? color : 0;
        public static int AllowedHat(int hat, int level) => level >= HatLevel(hat) ? hat : 0;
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
        public int Level => Progression.LevelForXp(Xp);

        /// <summary>방금 끝난 판의 경험치를 화면용으로 더한다 (저장은 게임 서버가 하고, 메뉴로 돌아가면 다시 읽는다)</summary>
        public void AddXpLocally(long xp) => Stats["xp"] = Xp + xp;

        /// <summary>오늘의 미션 진행 (stats.daily)</summary>
        public DailyState Daily => DailyState.FromMap(MiniJson.Obj(Stats, "daily"));

        /// <summary>방금 끝난 판의 미션 진행을 화면용으로 반영 (저장은 게임 서버가 했다)</summary>
        public void ApplyDailyLocally(Dictionary<string, object> rowDaily) => DailyMissions.ApplyDailyTo(Stats, rowDaily);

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
            if (Level < Appearance.ColorLevel(color) || Level < Appearance.HatLevel(hat)) return "locked";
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
