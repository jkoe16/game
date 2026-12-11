using System.Collections.Generic;
using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Modes
{
    /// <summary>모드 ID → (규칙, 맵, 기본 포트, 최대 인원). 새 게임 모드는 여기에 한 줄 추가 (Godot mode_registry.gd와 같은 포트).</summary>
    public static class ModeRegistry
    {
        public struct Info
        {
            public string MapId;
            public int Port;
            public int MaxPlayers;
        }

        public static readonly Dictionary<string, Info> Modes = new Dictionary<string, Info>
        {
            { "lobby", new Info { MapId = "lobby_plaza", Port = 7777, MaxPlayers = 24 } },
            { "obstacle_race", new Info { MapId = "race_course", Port = 7781, MaxPlayers = 8 } },
        };

        public static bool Has(string modeId) => Modes.ContainsKey(modeId);

        public static GameMode CreateMode(string modeId)
        {
            switch (modeId)
            {
                case "lobby": return new LobbyMode();
                case "obstacle_race": return new ObstacleRaceMode();
                default: return null;
            }
        }

        /// <summary>맵 만들기 (서버·클라이언트 공통). 모르는 맵이면 null</summary>
        public static GameMap CreateMap(string mapId, Transform parent)
        {
            var go = new GameObject("Map " + mapId);
            if (parent != null) go.transform.SetParent(parent, false);
            GameMap map;
            switch (mapId)
            {
                case "lobby_plaza": map = go.AddComponent<LobbyPlazaMap>(); break;
                case "race_course": map = go.AddComponent<RaceCourseMap>(); break;
                default:
                    Object.Destroy(go);
                    return null;
            }
            map.Build();
            return map;
        }

        /// <summary>같은 PC에서 모든 모드 서버를 띄울 때의 경로표: ":7781" = 지금 접속한 서버와 같은 주소의 다른 포트</summary>
        public static Dictionary<string, string> DefaultRoutes()
        {
            var r = new Dictionary<string, string>();
            foreach (var kv in Modes)
            {
                if (kv.Key != "lobby") r[kv.Key] = ":" + kv.Value.Port;
            }
            return r;
        }
    }
}
