using UnityEngine;

namespace PartyWorld.UI
{
    /// <summary>
    /// 시작 메뉴·꾸미기 화면의 배치. 화면 크기만으로 정해지므로 그리지 않고도 검사할 수 있다.
    /// 가로 화면: 왼쪽 캐릭터, 오른쪽 큰 버튼, 아래 게임 카드 16장 (8장씩 2줄, 그림 위·이름 아래).
    /// 세로 화면: 위에서 아래로 쌓고 카드는 4장씩 4줄 (그림 위·이름 아래).
    /// </summary>
    public struct MenuLayout
    {
        public const int CardCount = 16;
        public const int CardsPerRow = 4, CardsPerWideRow = 8;

        public float S; // 배율 (이 값 × 설계 크기 = 픽셀)
        public bool Wide;
        // 시작 메뉴
        public Rect Profile, Settings, Title, Character, Dress, Play, Code, Enter, Create, Note, CardsLabel, Plaza, Footer;
        /// <summary>오늘의 미션 판: 캐릭터 자리 왼쪽 위에 겹쳐 그린다 (꾸미기 버튼과는 안 겹침)</summary>
        public Rect Daily;
        public Rect[] Cards;
        // 꾸미기
        public Rect DressCharacter, DressPanel;

        public static MenuLayout Compute(float sw, float sh)
        {
            var l = new MenuLayout { Wide = sw >= sh * 1.25f, Cards = new Rect[CardCount] };
            l.S = Mathf.Max(0.3f, l.Wide ? Mathf.Min(sh / 640f, sw / 1000f) : Mathf.Min(sh / 760f, sw / 520f));
            float w = sw / l.S, h = sh / l.S;
            if (l.Wide) l.PlaceWide(w, h);
            else l.PlaceTall(w, h);
            l.ToPixels();
            return l;
        }

        void PlaceWide(float w, float h)
        {
            float cw = Mathf.Min(w - 40f, 1180f), x = (w - cw) * 0.5f;
            Profile = new Rect(x, 14f, 330f, 52f);
            Settings = new Rect(x + cw - 110f, 18f, 110f, 44f);

            // 화면이 길면 가운데 영역이 커지고, 그래도 남으면 위아래로 나눈다
            float hero = Mathf.Min(h - 324f, 460f);
            float y = 72f + (h - 324f - hero) * 0.5f;
            float left = cw * 0.4f, gap = 24f;
            float inset = Mathf.Min(130f, left * 0.27f); // 왼쪽 위 미션 판이 얼굴을 가리지 않게 오른쪽으로
            Character = new Rect(x + inset, y, left - inset, hero - 54f);
            Dress = new Rect(Character.center.x - 90f, y + hero - 48f, 180f, 46f);
            Daily = new Rect(x, y, Mathf.Min(250f, left * 0.55f), Mathf.Min(112f, hero - 110f));

            float rx = x + left + gap, rw = cw - left - gap, ry = y + (hero - 326f) * 0.5f;
            Title = new Rect(rx, ry, rw, 92f);
            Play = new Rect(rx, ry + 106f, rw, 92f);
            PlaceRoom(rx, ry + 212f, rw);
            Note = new Rect(rx, ry + 272f, rw, 48f);

            y += hero + 8f;
            CardsLabel = new Rect(x, y, cw - 170f, 34f);
            Plaza = new Rect(x + cw - 160f, y - 2f, 160f, 36f);
            y += 40f;
            float card = (cw - (CardsPerWideRow - 1) * 8f) / CardsPerWideRow;
            for (int i = 0; i < CardCount; i++) Cards[i] = new Rect(x + i % CardsPerWideRow * (card + 8f), y + i / CardsPerWideRow * 84f, card, 76f);
            Footer = new Rect(x, h - 40f, cw, 28f);

            float panel = Mathf.Min(560f, cw * 0.56f), total = Mathf.Min(cw, panel + 460f), dx = (w - total) * 0.5f;
            DressCharacter = new Rect(dx, 40f, total - panel - 20f, h - 80f);
            DressPanel = new Rect(dx + total - panel, (h - 600f) * 0.5f, panel, 600f);
        }

        void PlaceTall(float w, float h)
        {
            float cw = Mathf.Min(w - 32f, 620f), x = (w - cw) * 0.5f;
            Profile = new Rect(x, 12f, cw - 120f, 52f);
            Settings = new Rect(x + cw - 108f, 16f, 108f, 44f);

            float cardH = Mathf.Clamp(h * 0.064f, 48f, 78f);
            float fixedH = 72f + 78f + 88f + 60f + 46f + 40f + cardH * 4f + 24f + 48f;
            float hero = Mathf.Clamp(h - fixedH, 100f, 440f);
            float y = 72f + Mathf.Max(0f, h - fixedH - hero) * 0.5f;
            Title = new Rect(x, y, cw, 72f);
            y += 78f;
            Character = new Rect(x, y, cw, hero - 8f);
            Dress = new Rect(x + cw - 120f, y + hero - 54f, 120f, 44f);
            Daily = new Rect(x, y, Mathf.Min(250f, cw * 0.5f), Mathf.Min(112f, hero - 8f));
            y += hero;
            Play = new Rect(x, y, cw, 78f);
            y += 88f;
            PlaceRoom(x, y, cw);
            y += 60f;
            Note = new Rect(x, y, cw, 42f);
            y += 46f;
            CardsLabel = new Rect(x, y, cw - 140f, 34f);
            Plaza = new Rect(x + cw - 130f, y - 1f, 130f, 36f);
            y += 40f;
            float card = (cw - (CardsPerRow - 1) * 8f) / CardsPerRow;
            for (int i = 0; i < CardCount; i++) Cards[i] = new Rect(x + i % CardsPerRow * (card + 8f), y + i / CardsPerRow * (cardH + 8f), card, cardH);
            Footer = new Rect(x, h - 40f, cw, 28f);

            float panelW = Mathf.Min(cw, 560f), top = Mathf.Max(0f, h - 600f - 24f);
            DressPanel = new Rect((w - panelW) * 0.5f, h - 612f, panelW, 600f);
            DressCharacter = new Rect(x, 6f, cw, top);
        }

        void PlaceRoom(float x, float y, float w)
        {
            float b = Mathf.Min(132f, w * 0.28f);
            Code = new Rect(x, y, w - 2f * (b + 10f), 52f);
            Enter = new Rect(x + w - 2f * b - 10f, y, b, 52f);
            Create = new Rect(x + w - b, y, b, 52f);
        }

        void ToPixels()
        {
            Daily = Px(Daily);
            Profile = Px(Profile); Settings = Px(Settings); Title = Px(Title); Character = Px(Character); Dress = Px(Dress);
            Play = Px(Play); Code = Px(Code); Enter = Px(Enter); Create = Px(Create); Note = Px(Note);
            CardsLabel = Px(CardsLabel); Plaza = Px(Plaza); Footer = Px(Footer);
            DressCharacter = Px(DressCharacter); DressPanel = Px(DressPanel);
            for (int i = 0; i < CardCount; i++) Cards[i] = Px(Cards[i]);
        }

        Rect Px(Rect r) => new Rect(r.x * S, r.y * S, r.width * S, r.height * S);
    }
}
