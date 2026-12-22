using System;
using UnityEngine;

namespace PartyWorld.Net
{
    /// <summary>플레이어 소개 (입장 알림·환영 메시지의 참가자 목록)</summary>
    [Serializable]
    public class PlayerInfo
    {
        public int peer_id;
        public string nickname;
        public string platform;
        public int color;
        public int hat;
        /// <summary>레벨 (0 = 모름: 로그인 없는 서버나 예전 서버)</summary>
        public int level;
        /// <summary>칭호 번호 (Auth.Titles, 0 = 없음)</summary>
        public int title;
        public Vector3 pos;
    }

    /// <summary>
    /// 신뢰성 메시지 (JSON 텍스트 프레임). Godot RPC 하나가 t 값 하나에 대응한다.
    ///  클라이언트 → 서버: hello, emote, leave, start(방장: 미니게임 지금 시작), say(퀵메시지 번호 = emote), cheer, again(한 판 더),
    ///    rule(방장 규칙 = text), friend(peer_id), unfriend(text = 친구 표시), report(peer_id, 까닭 = emote), social(text = "friends" | "rank")
    ///  서버 → 클라이언트: welcome, reject, joined, left, emote, notice, shove(target = 맞은 사람 번호들 "3,5"), say, friend_ask(peer_id),
    ///    friends·rank(text = JSON)
    /// 쓰지 않는 필드는 기본값으로 남는다.
    /// </summary>
    [Serializable]
    public class ControlMessage
    {
        public string t;

        // hello
        public int protocol;
        public string nickname;
        public string token;
        public string platform;
        public int color;
        public int hat;
        /// <summary>고른 칭호 (서버가 기록으로 자격을 확인한다)</summary>
        public int title;
        /// <summary>방장이 고른 규칙 (방장일 때만 쓰인다)</summary>
        public string rule;

        // welcome
        public int peer_id;
        public string map_id;
        public string mode_id;
        public int tick;
        public PlayerInfo[] players;
        public string session;
        /// <summary>서버 빌드 버전 (화면 표시용, 없으면 예전 서버)</summary>
        public string server_version;

        // reject / notice
        public string reason;
        public string text;

        // transfer: 다른 서버로 옮겨 가기 (route = ":7781" 처럼 같은 주소 다른 포트, 또는 ws://… 전체 주소)
        public string route;
        public string target;

        // 방장 (친구 방): transfer에서 "너는 방장, 함께 옮겨 가는 인원" → 다음 서버의 hello에 그대로 실어 보낸다
        public bool host;
        public int party_size;

        // 재접속: welcome의 session(세션 토큰), resumed(자리 이어받음) / hello의 resume(이전 세션 토큰)
        public bool resumed;
        public string resume;

        // emote (서버→클라이언트는 peer_id도 채움), joined
        public int emote = -1;
        public PlayerInfo player;

        public string ToJson() => JsonUtility.ToJson(this);

        /// <summary>형식이 틀리면 null</summary>
        public static ControlMessage FromJson(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Length > 64 * 1024) return null;
            try
            {
                var m = JsonUtility.FromJson<ControlMessage>(json);
                return m != null && !string.IsNullOrEmpty(m.t) ? m : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
