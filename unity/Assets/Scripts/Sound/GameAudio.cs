using System;
using System.Collections;
using System.Collections.Generic;
using PartyWorld.Auth;
using PartyWorld.Game;
using PartyWorld.Player;
using UnityEngine;

namespace PartyWorld.Sound
{
    /// <summary>
    /// 소리 재생: 효과음, 배경음악, 크기 설정(저장됨). 내 캐릭터의 상태 변화를 보고 점프·착지·부딪힘 소리를 낸다.
    /// 이동 계산 코드는 서버와 같이 쓰고 예측을 되돌려 다시 계산하기도 하므로, 거기서 직접 소리를 내지 않는다.
    /// 서버·테스트처럼 만들어지지 않은 곳에서는 Play를 불러도 아무 일도 없다.
    /// </summary>
    public class GameAudio : MonoBehaviour
    {
        public const int MaxVolume = 10;
        const float MusicGain = 0.9f; // 배경음악은 효과음보다 작게

        static GameAudio _instance;

        /// <summary>효과음을 낼 때마다 (테스트 확인용)</summary>
        public static event Action<Sfx> Played;

        readonly Dictionary<Sfx, AudioClip> _clips = new Dictionary<Sfx, AudioClip>();
        readonly Dictionary<Sfx, float> _lastPlayed = new Dictionary<Sfx, float>();
        AudioSource _sfx, _plaza, _race;

        GameClient _client;
        PlayerBody _body;
        bool _wasOnFloor;
        float _lastVy, _fallVy, _lastStun, _lastBoost, _walked;
        Vector3 _lastPos;
        Dictionary<string, object> _lastState;
        long _lastScore;
        int _lastPlates;

        public static int MusicVolume { get; private set; } = 5;
        public static int SfxVolume { get; private set; } = 8;

        void Awake()
        {
            _instance = this;
            MusicVolume = Mathf.Clamp(PlayerPrefs.GetInt("volume_music", MusicVolume), 0, MaxVolume);
            SfxVolume = Mathf.Clamp(PlayerPrefs.GetInt("volume_sfx", SfxVolume), 0, MaxVolume);
            // 소리는 모두 화면 전체 소리라 듣는 곳은 하나면 된다 (카메라는 장면마다 새로 만들어진다)
            foreach (AudioListener l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) Destroy(l);
            gameObject.AddComponent<AudioListener>();
            _sfx = Source(false);
            _plaza = Source(true);
            _race = Source(true);
        }

        AudioSource Source(bool loop)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.loop = loop;
            s.volume = loop ? 0f : 1f;
            return s;
        }

        IEnumerator Start()
        {
            foreach (Sfx k in Enum.GetValues(typeof(Sfx))) _clips[k] = Clip(k.ToString(), Synth.Make(k));
            yield return null;
            yield return LoadMusic(_plaza, Synth.Plaza, "Plaza");
            yield return LoadMusic(_race, Synth.Race, "Race");
        }

        static IEnumerator LoadMusic(AudioSource src, Synth.Song song, string name)
        {
            var buf = new float[song.Length];
            foreach (int _ in Synth.Render(song, buf)) yield return null;
            src.clip = Clip(name, buf);
        }

        static AudioClip Clip(string name, float[] data)
        {
            AudioClip c = AudioClip.Create(name, data.Length, 1, Synth.Rate, false);
            c.SetData(data, 0);
            return c;
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        public static void SetVolume(int music, int sfx)
        {
            MusicVolume = Mathf.Clamp(music, 0, MaxVolume);
            SfxVolume = Mathf.Clamp(sfx, 0, MaxVolume);
            PlayerPrefs.SetInt("volume_music", MusicVolume);
            PlayerPrefs.SetInt("volume_sfx", SfxVolume);
            PlayerPrefs.Save();
        }

        public static void Play(Sfx kind, float volume = 1f)
        {
            GameAudio a = _instance;
            if (a == null || SfxVolume == 0 || !a._clips.TryGetValue(kind, out AudioClip clip)) return;
            float now = Time.realtimeSinceStartup;
            // 서버 보정으로 같은 순간이 두 번 보여도 소리는 한 번만
            if (a._lastPlayed.TryGetValue(kind, out float at) && now - at < 0.12f) return;
            a._lastPlayed[kind] = now;
            Played?.Invoke(kind);
            a._sfx.PlayOneShot(clip, volume * Loudness(SfxVolume));
        }

        /// <summary>0~10 → 실제 크기. 귀는 작은 소리 차이에 민감해서 제곱으로 줄인다.</summary>
        static float Loudness(int step) => step / (float)MaxVolume * (step / (float)MaxVolume);

        /// <summary>서버 알림 글자에 맞는 소리 ("!"로 시작하는 큰 알림만)</summary>
        public static Sfx? ForNotice(string text)
        {
            if (string.IsNullOrEmpty(text) || text[0] != '!') return null;
            if (text.StartsWith("!완주")) return null; // 화면의 "완주!" 표시가 소리를 낸다
            if (text.Contains("맞았다") || text.EndsWith("밀렸다!") || text.EndsWith("튕겼다!") || text.EndsWith("의 충격파!")) return Sfx.Hit;
            if (text.StartsWith("!+")) return Sfx.Coin;
            if (text.StartsWith("!체크포인트") || text.Contains("바퀴") || text.Contains("문 열림")) return Sfx.Checkpoint;
            return Sfx.Notice;
        }

        /// <summary>지금 보는 게임 (메뉴면 null)</summary>
        public void Follow(GameClient client)
        {
            if (client != _client)
            {
                if (!ReferenceEquals(_client, null)) ListenNotices(false);
                _client = client;
                _lastState = null;
                _lastScore = 0;
                _lastPlates = 0;
                if (client != null) ListenNotices(true);
            }
            UpdateMusic();
            if (client == null) return;
            UpdateBody(client.LocalBody);
            if (client.ModeState != null && !ReferenceEquals(client.ModeState, _lastState)) UpdateState(client);
        }

        void ListenNotices(bool on)
        {
            if (on) _client.NoticeShown += OnNotice;
            else _client.NoticeShown -= OnNotice;
        }

        static void OnNotice(string text)
        {
            Sfx? s = ForNotice(text);
            if (s.HasValue) Play(s.Value);
        }

        void UpdateMusic()
        {
            bool playing = _client != null && !string.IsNullOrEmpty(_client.ModeId) && _client.ModeId != "lobby";
            Fade(_plaza, !playing);
            Fade(_race, playing);
            // 레이싱 마지막 바퀴에는 음악이 빨라진다
            float pitch = playing && _client.LastLap ? 1.18f : 1f;
            _race.pitch = Mathf.MoveTowards(_race.pitch, pitch, Time.unscaledDeltaTime * 0.3f);
        }

        static void Fade(AudioSource src, bool on)
        {
            if (src.clip == null) return;
            float target = on ? Loudness(MusicVolume) * MusicGain : 0f;
            src.volume = Mathf.MoveTowards(src.volume, target, Time.unscaledDeltaTime * 0.6f);
            if (target > 0f && !src.isPlaying) src.Play();
            else if (target <= 0f && src.volume <= 0f && src.isPlaying) src.Stop();
        }

        void UpdateBody(PlayerBody b)
        {
            if (b == null) return;
            Vector3 pos = b.transform.position;
            if (b != _body)
            {
                _body = b;
                _wasOnFloor = true;
                _lastVy = _fallVy = _lastStun = _lastBoost = _walked = 0f;
                _lastPos = pos;
            }
            float vy = b.Velocity.y;
            if (b.StunTime > 0.3f && _lastStun <= 0f) Play(Sfx.Hit);
            // 화면이 느리면 뛰는 순간의 속도를 놓치므로, 바닥에서 떨어져 위로 가고 있으면 뛴 것으로 본다
            else if (!b.OnFloor && b.StunTime <= 0f && (_wasOnFloor ? vy > 1f : vy - _lastVy > 6f)) Play(vy > 10.5f ? Sfx.Spring : Sfx.Jump);
            if (b.OnFloor && !_wasOnFloor && _fallVy < -5f) Play(Sfx.Land, Mathf.Clamp(-_fallVy / 14f, 0.35f, 1f));
            if (b.BoostTime > _lastBoost + 0.5f) Play(Sfx.Boost);

            float moved = new Vector2(pos.x - _lastPos.x, pos.z - _lastPos.z).magnitude;
            if (b.OnFloor && b.StunTime <= 0f && moved < 3f) _walked += moved;
            if (_walked > 1.8f)
            {
                _walked = 0f;
                Play(Sfx.Step, 0.6f);
            }
            _fallVy = b.OnFloor ? 0f : Mathf.Min(vy, _wasOnFloor ? 0f : _fallVy);
            _wasOnFloor = b.OnFloor;
            _lastVy = vy;
            _lastStun = b.StunTime;
            _lastBoost = b.BoostTime;
            _lastPos = pos;
        }

        /// <summary>모드 상태가 새로 왔을 때: 내 점수가 오르면 코인 소리, 협동 발판이 더 밟히면 발판 소리</summary>
        void UpdateState(GameClient c)
        {
            Dictionary<string, object> st = c.ModeState;
            bool first = _lastState == null;
            _lastState = st;
            Dictionary<string, object> me = MiniJson.Obj(MiniJson.Obj(st, "players"), c.MyId.ToString());
            long score = MiniJson.Long(me, "score");
            if (!first && score > _lastScore && MiniJson.Str(st, "mode") == "party") Play(Sfx.Coin);
            _lastScore = score;
            int plates = 0;
            Dictionary<string, object> extra = MiniJson.Obj(st, "extra");
            if (extra != null && extra.TryGetValue("occupied", out object o) && o is List<object> occ)
            {
                foreach (object v in occ) if (v is bool on && on) plates++;
            }
            if (!first && plates > _lastPlates) Play(Sfx.Plate);
            _lastPlates = plates;
        }
    }
}
