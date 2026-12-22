namespace PartyWorld.Net
{
    /// <summary>네트워크 공용 상수 (Godot NetConfig 이식). 서버와 클라이언트가 반드시 같은 값을 써야 한다.</summary>
    public static class NetConfig
    {
        /// <summary>
        /// Unity 판 프로토콜. Godot 판(3)과는 메시지 형식이 달라 서로 접속할 수 없으므로 100번대를 쓴다.
        /// 101: 스냅샷이 0인 값을 싣지 않는 형식으로 바뀜, 광장에 쇼 포털(충돌 기둥)이 생김
        /// 103: 스냅샷 위치·속도 16비트(1/256 m), 방향 16비트 (NetCodec.SnapshotCodec)
        /// </summary>
        public const int ProtocolVersion = 103;
        public const int DefaultPort = 7777;
        /// <summary>클라우드 게이트웨이 (Render, Unity 판 서비스). https 웹 페이지(Firebase Hosting)는 여기에 접속한다</summary>
        public const string CloudUrl = "wss://threed-party-world-unity.onrender.com/";
        public const int DefaultMaxPlayers = 24; // 광장 정원 (Godot mode_registry lobby max_players)
        /// <summary>정원 초과 접속자에게 room_full 거절 메시지를 보내기 위한 여유 연결 수</summary>
        public const int ExtraConnectionSlots = 4;

        public const int TickRate = 60;
        public const int SnapshotEveryNTicks = 2;   // 30 Hz
        /// <summary>사람이 이보다 많으면 스냅샷을 20Hz로 (스냅샷 크기·받는 사람이 둘 다 늘어 보내는 양이 인원²)</summary>
        public const int BusyRoomPlayers = 12;
        public const int SnapshotEveryNTicksBusy = 3; // 20 Hz (보간 지연 6틱 안에 스냅샷 2개가 들어온다)
        /// <summary>
        /// 관심 영역: 사람이 많은 방(BusyRoomPlayers 초과)에서 이 거리(m)보다 먼 사람은 스냅샷 두 번에 한 번만 싣는다 (10Hz).
        /// 간격 6틱 = 보간 지연 6틱이라 끊겨 보이지 않는다. 광장 반지름 28 m
        /// </summary>
        public const float FarPlayerDistance = 20f;
        /// <summary>mode_state는 바뀌어도 이 틱 간격보다 자주 보내지 않는다 (20Hz)</summary>
        public const int StateMinIntervalTicks = 3;
        /// <summary>패킷마다 서버가 아직 확인하지 않은 입력을 최대 16개까지 함께 보냄</summary>
        public const int InputRedundancy = 16;
        /// <summary>웹(WebSocket=TCP)은 입력이 0.1~0.3초씩 몰려 도착한다 → 넉넉하게 (0.5초분)</summary>
        public const int MaxInputQueue = 30;
        /// <summary>입력 시간 예산 상한 (틱). 약 0.33초 입력이 없을 때만 외삽 시작</summary>
        public const float InputCreditMax = 20f;
        /// <summary>입력이 끊긴 플레이어를 직전 이동으로 외삽하는 최대 틱 수 (0.5초)</summary>
        public const int MaxExtrapolateTicks = 30;
        public const int MaxInputsPerTick = 4;
        public const int MaxSeqJump = 600;
        public const int MaxInputPacketsPerSec = 90;
        public const int FloodKickPacketsPerSec = 240;
        public const int MaxViolations = 30;
        public const int HelloTimeoutMs = 5000;
        public const int EmoteCooldownMs = 1200;
        /// <summary>원격 플레이어 보간 지연의 기본값 100ms (인터넷이 들쭉날쭉하면 PlaybackClock 이 늘린다)</summary>
        public const int InterpDelayTicks = 6;
        /// <summary>서버: 이 시간 동안 입력이 없으면 끊긴 것으로 본다</summary>
        public const int InputSilenceMs = 10000;
        /// <summary>끊긴 플레이어 자리를 남겨 두는 시간 (이 안에 같은 세션 토큰으로 오면 이어받음)</summary>
        public const int ReconnectGraceMs = 30000;
        /// <summary>클라이언트: 스냅샷이 이 시간 동안 없으면 끊긴 것으로 본다</summary>
        public const int SnapshotSilenceMs = 4000;

        public const int NicknameMin = 2;
        public const int NicknameMax = 16;
        public const int TokenMax = 4096;

        /// <summary>감정표현 (Godot Appearance.EMOTES와 같은 순서)</summary>
        public static readonly string[] Emotes = { "wave", "dance", "victory", "defeat" };
        public static readonly string[] EmoteLabels = { "인사", "춤", "만세", "시무룩" };

        /// <summary>바이너리 메시지 종류 (첫 바이트). 나머지 메시지는 JSON 텍스트.</summary>
        public const byte MsgInput = 1;
        public const byte MsgSnapshot = 2;
    }
}
