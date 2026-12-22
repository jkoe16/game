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

        public static readonly Dictionary<string, Info> Modes = BuildModes();

        static Dictionary<string, Info> BuildModes()
        {
            var m = new Dictionary<string, Info>
            {
                { "lobby", new Info { MapId = "lobby_plaza", Port = 7777, MaxPlayers = 24 } },
                { "obstacle_race", new Info { MapId = "race_course", Port = 7781, MaxPlayers = 8 } },
                { "survival", new Info { MapId = "survival_arena", Port = 7782, MaxPlayers = 8 } },
                { "racing", new Info { MapId = "race_track", Port = 7783, MaxPlayers = 8 } },
                { "coop", new Info { MapId = "coop_rooms", Port = 7784, MaxPlayers = 8 } },
                { "party", new Info { MapId = "coin_arena", Port = 7785, MaxPlayers = 8 } },
                { "color_floor", new Info { MapId = "color_grid", Port = 7786, MaxPlayers = 8 } },
                { "memory_tiles", new Info { MapId = "memory_grid", Port = 7787, MaxPlayers = 8 } },
                { "ribbon_tag", new Info { MapId = "tag_garden", Port = 7788, MaxPlayers = 8 } },
                { "team_ball", new Info { MapId = "ball_field", Port = 7789, MaxPlayers = 8 } },
                { "jump_club", new Info { MapId = "jump_stage", Port = 7790, MaxPlayers = 8 } },
                { "hill", new Info { MapId = "hill_island", Port = 7800, MaxPlayers = 8 } },
                { "meteor", new Info { MapId = "meteor_isle", Port = 7801, MaxPlayers = 8 } },
                { "hex_fall", new Info { MapId = "hex_tower", Port = 7808, MaxPlayers = 8 } },
                { "bomb_tag", new Info { MapId = "bomb_garden", Port = 7809, MaxPlayers = 8 } },
                { "trap_race", new Info { MapId = "race_course", Port = 7813, MaxPlayers = 8 } },
            };
            // 쇼 단계: 빌려 온 미니게임의 맵을 쓰고 포트만 따로 (7791~7799, 7802~)
            foreach (ShowPlan.Stage s in ShowPlan.Stages)
            {
                m[s.Id] = new Info { MapId = m[s.BaseMode].MapId, Port = s.Port, MaxPlayers = 8 };
            }
            return m;
        }

        public static bool Has(string modeId) => Modes.ContainsKey(modeId);

        public static GameMode CreateMode(string modeId)
        {
            ShowPlan.Stage stage = ShowPlan.Get(modeId);
            if (stage != null)
            {
                GameMode mode = CreateMode(stage.BaseMode);
                mode.Show = stage;
                return mode;
            }
            switch (modeId)
            {
                case "lobby": return new LobbyMode();
                case "obstacle_race": return new ObstacleRaceMode();
                case "survival": return new SurvivalMode();
                case "racing": return new RacingMode();
                case "coop": return new CoopMode();
                case "party": return new PartyCoinsMode();
                case "color_floor": return new ColorFloorMode();
                case "memory_tiles": return new MemoryTilesMode();
                case "ribbon_tag": return new RibbonTagMode();
                case "team_ball": return new TeamBallMode();
                case "jump_club": return new JumpClubMode();
                case "hill": return new HillMode();
                case "meteor": return new MeteorMode();
                case "hex_fall": return new HexFallMode();
                case "bomb_tag": return new BombTagMode();
                case "trap_race": return new TrapRaceMode();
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
                case "survival_arena": map = go.AddComponent<SurvivalArenaMap>(); break;
                case "race_track": map = go.AddComponent<RaceTrackMap>(); break;
                case "coop_rooms": map = go.AddComponent<CoopRoomsMap>(); break;
                case "coin_arena": map = go.AddComponent<CoinArenaMap>(); break;
                case "color_grid": map = go.AddComponent<ColorGridMap>(); break;
                case "memory_grid": map = go.AddComponent<MemoryGridMap>(); break;
                case "tag_garden": map = go.AddComponent<TagGardenMap>(); break;
                case "ball_field": map = go.AddComponent<BallFieldMap>(); break;
                case "jump_stage": map = go.AddComponent<JumpClubMap>(); break;
                case "hill_island": map = go.AddComponent<HillMap>(); break;
                case "meteor_isle": map = go.AddComponent<MeteorMap>(); break;
                case "hex_tower": map = go.AddComponent<HexFallMap>(); break;
                case "bomb_garden": map = go.AddComponent<BombGardenMap>(); break;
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
