namespace PartyWorld.Net
{
    /// <summary>
    /// 퀵메시지: 정해진 문장만 보낸다 (글자를 직접 쓰는 채팅은 없다 — 어린이도 안전하게).
    /// 서버에는 번호만 오간다. 새 문장은 뒤에만 추가한다.
    /// </summary>
    public static class QuickChat
    {
        public static readonly string[] Messages = { "안녕!", "같이 하자!", "잘했어!", "미안!", "도와줘!", "한 판 더!", "나를 따라와!", "ㅋㅋㅋ" };

        /// <summary>한 사람이 다시 보낼 수 있을 때까지 (ms)</summary>
        public const int CooldownMs = 1500;

        public static bool IsValid(int id) => id >= 0 && id < Messages.Length;
    }

    /// <summary>신고 까닭 (번호로 보낸다. 뒤에만 추가)</summary>
    public static class ReportReasons
    {
        public static readonly string[] Names = { "나쁜 닉네임", "일부러 방해", "부정행위 의심" };

        /// <summary>한 번 접속해서 보낼 수 있는 신고 수</summary>
        public const int MaxPerSession = 5;

        public static bool IsValid(int id) => id >= 0 && id < Names.Length;
    }
}
