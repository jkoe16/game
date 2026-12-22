using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 캐릭터 모습: 위치·방향을 따라가고, 모델과 애니메이션은 CharacterRig (Godot CharacterVisual 이식)가 그린다.
    ///  - 내 캐릭터: Body를 따라 직전 틱과 이번 틱 사이 위치로 그린다 (60Hz 물리에서도 부드럽게).
    ///  - 다른 플레이어: RemotePlayer가 TargetPosition/TargetYaw/TargetVelocity/TargetGrounded를 넣어 준다.
    /// 도는 것은 여기서 한 번만 부드럽게 한다. 감정표현 동작은 CharacterRig 가, 글자는 머리 위 라벨이 보여 준다.
    /// </summary>
    public class PlayerVisual : MonoBehaviour
    {
        const float TurnRate = 18f;
        const float EmoteSeconds = 1.6f; // 머리 위 감정표현 글자를 보여 주는 시간

        public PlayerBody Body;
        public Vector3 TargetPosition;
        public float TargetYaw;
        public Vector3 TargetVelocity;
        public bool TargetGrounded = true;
        public float TargetStun;
        /// <summary>남의 다이브 상태 (스냅샷)</summary>
        public float TargetDive;
        /// <summary>서버 보정 직후 모습에만 남겨 두는 오프셋 (빠르게 0으로 줄어든다)</summary>
        public Vector3 SmoothOffset;

        Transform _model;
        CharacterRig _rig;

        /// <summary>모든 캐릭터의 머리 배율 (대소동 규칙 대왕 머리: 2). GameClient 가 모드 상태를 받을 때 정한다</summary>
        public static float HeadScale = 1f;
        float _yaw;
        float _emoteTime;
        bool _emoteShown;
        TextMesh _emoteLabel;
        Transform _nameTag;
        float _tagHeight = 2.2f;
        HeadProp _prop;

        public static PlayerVisual Create(PlayerBody body, Color color, string nickname = null, int hat = 0)
        {
            var root = new GameObject(nickname != null ? "Visual " + nickname : "PlayerVisual");
            var v = root.AddComponent<PlayerVisual>();
            v.Body = body;
            if (body != null)
            {
                v.TargetPosition = body.transform.position;
                v._yaw = body.FacingYaw;
            }
            if (GameMap.Headless) return v;

            v._model = new GameObject("Model").transform;
            v._model.SetParent(root.transform, false);

            v._rig = CharacterRig.Build(v._model, color, hat);

            // 내 이름은 화면 가운데를 가리므로 띄우지 않는다
            if (!string.IsNullOrEmpty(nickname) && body == null)
            {
                var tag = new GameObject("NameTag");
                tag.transform.SetParent(root.transform, false);
                tag.transform.localPosition = new Vector3(0f, 2.2f, 0f);
                GameMap.MakeText(tag, nickname, 0.32f, Color.white);
                tag.AddComponent<Billboard>();
                v._nameTag = tag.transform;
            }
            var emote = new GameObject("EmoteLabel");
            emote.transform.SetParent(root.transform, false);
            emote.transform.localPosition = new Vector3(0f, body == null ? 2.65f : 2.2f, 0f);
            v._emoteLabel = GameMap.MakeText(emote, "", 0.4f, new Color(1f, 0.9f, 0.4f));
            emote.AddComponent<Billboard>();
            return v;
        }

        /// <summary>닉네임에서 정해지는 몸 색 (사람마다 다르게, 항상 같은 색)</summary>
        public static Color ColorFor(string key)
        {
            int h = 17;
            foreach (char ch in key ?? "") h = h * 31 + ch;
            float hue = ((h & 0x7fffffff) % 360) / 360f;
            return Color.HSVToRGB(hue, 0.55f, 0.95f);
        }

        /// <summary>머리 위 표시: 폭탄(터질 때까지 남은 초, 없으면 음수), 1등 왕관, 리본·팀 표시(HeadProp.Mark…)</summary>
        public void SetHeadProp(float bombSeconds, bool crown, int mark = HeadProp.MarkNone)
        {
            if (_model == null || (_prop == null && bombSeconds < 0f && !crown && mark == HeadProp.MarkNone)) return;
            if (_prop == null)
            {
                _prop = new GameObject("HeadProp").AddComponent<HeadProp>();
                _prop.transform.SetParent(transform, false);
                _prop.transform.localPosition = new Vector3(0f, 1.95f, 0f);
            }
            _prop.Show(bombSeconds, crown, mark);
            _tagHeight = bombSeconds >= 0f ? 3.3f : crown || mark != HeadProp.MarkNone ? 2.6f : 2.2f;
        }

        public void PlayShove()
        {
            if (_rig != null) _rig.PlayShove();
        }

        /// <summary>타격감: 맞은 순간 동작만 아주 잠깐 멈춘다 (위치·판정은 그대로)</summary>
        public void HitStop()
        {
            if (_rig != null) _rig.HitStop();
        }

        /// <summary>머리 위 이름표 바꾸기</summary>
        public void SetName(string text)
        {
            if (_nameTag != null) _nameTag.GetComponent<TextMesh>().text = text;
        }

        const float SaySeconds = 3f;

        /// <summary>머리 위에 말을 띄운다</summary>
        public void Say(string text) => ShowWords(text, SaySeconds);

        void ShowWords(string text, float seconds)
        {
            if (_emoteLabel == null) return;
            _emoteTime = EmoteSeconds - seconds; // 감정표현 글자와 같은 자리·같은 시계를 쓴다
            _emoteShown = true;
            _emoteLabel.text = text;
        }

        const float YellSpeed = -9f, YellHeight = -1.5f;
        bool _yelled;

        /// <summary>코스 밖으로 떨어질 때 한 번 비명을 지른다</summary>
        void UpdateYell(Vector3 pos, Vector3 vel, bool grounded)
        {
            if (_rig == null) return;
            if (grounded || vel.y >= 0f || pos.y > YellHeight + 1f) _yelled = false;
            if (_yelled || grounded || vel.y > YellSpeed || pos.y > YellHeight) return;
            _yelled = true;
            ShowWords("으아아아!", 1.2f);
            Sound.GameAudio.Play(Sound.Sfx.Yelp, Nearness(pos));
        }

        bool _wasGrounded = true;
        float _fallSpeed;
        float _trail;

        /// <summary>착지 먼지와 속도 UP 자취</summary>
        void UpdateDust(Vector3 pos, Vector3 vel, bool grounded, float dt)
        {
            if (_rig == null) return;
            if (grounded && !_wasGrounded && _fallSpeed < -5f) Game.Fx.Dust(pos, 7);
            _fallSpeed = grounded ? 0f : Mathf.Min(_fallSpeed, vel.y);
            _wasGrounded = grounded;
            _trail += dt;
            if (_trail < 0.09f || !grounded || new Vector2(vel.x, vel.z).magnitude < MovementMath.WalkSpeed * 1.2f) return;
            _trail = 0f;
            Game.Fx.Dust(pos, 2);
        }

        float _lastDive;

        /// <summary>다이브 연출: 던질 때 휙, 배로 착지하면 철퍽</summary>
        void UpdateDive(Vector3 pos, float dive)
        {
            if (_rig == null) return;
            _rig.SetDiving(dive != 0f);
            if (dive > 0f && _lastDive <= 0f) Sound.GameAudio.Play(Sound.Sfx.Shove, 0.8f * Nearness(pos));
            if (dive < 0f && _lastDive > 0f)
            {
                _rig.OnLanded();
                Sound.GameAudio.Play(Sound.Sfx.Splat, Nearness(pos));
            }
            _lastDive = dive;
        }

        bool _wasStunned, _knockGrounded = true;
        float _yelpIn = -1f, _knockDust;

        /// <summary>넘어짐 연출: 시작에 찌그러짐 + 퍽(남) + 0.05초 뒤 비명, 날아가는 동안 먼지, 넘어진 채 착지하면 철퍽</summary>
        void UpdateKnock(Vector3 pos, bool stunned, bool grounded, float dt)
        {
            if (_rig == null) return;
            float near = Nearness(pos);
            if (stunned && !_wasStunned)
            {
                _rig.OnKnocked();
                if (Body == null) Sound.GameAudio.Play(Sound.Sfx.Hit, 0.7f * near); // 내 것은 GameAudio 가 이미 낸다
                _yelpIn = 0.05f;
            }
            if (_yelpIn >= 0f && (_yelpIn -= dt) < 0f) Sound.GameAudio.Play(Sound.Sfx.Yelp, 0.8f * near);
            if (stunned && grounded && !_knockGrounded)
            {
                _rig.OnLanded();
                Sound.GameAudio.Play(Sound.Sfx.Splat, near);
            }
            if (stunned && !grounded && (_knockDust += dt) >= 0.08f)
            {
                _knockDust = 0f;
                Game.Fx.Dust(pos, 2);
            }
            _wasStunned = stunned;
            _knockGrounded = grounded;
        }

        /// <summary>화면(카메라)에서 가까울수록 1, 25m 넘게 멀면 조용히</summary>
        static float Nearness(Vector3 at)
        {
            Camera cam = Camera.main;
            return cam == null ? 1f : Mathf.Clamp01(1.2f - Vector3.Distance(at, cam.transform.position) / 25f);
        }

        /// <summary>결과 화면에서 이긴 사람: 응원 포즈 + 웃는 얼굴</summary>
        public void SetWinning(bool on)
        {
            if (_rig != null) _rig.SetWinning(on);
        }

        public void PlayEmote(int id)
        {
            if (id < 0 || id >= Net.NetConfig.Emotes.Length) return;
            ShowWords(Net.NetConfig.EmoteLabels[id], EmoteSeconds);
            if (_rig != null) _rig.PlayEmote(Net.NetConfig.Emotes[id]);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            Vector3 pos;
            float targetYaw;
            if (Body != null)
            {
                SmoothOffset = Vector3.Lerp(SmoothOffset, Vector3.zero, 1f - Mathf.Exp(-28f * dt));
                if (SmoothOffset.sqrMagnitude < 0.000025f) SmoothOffset = Vector3.zero;
                pos = Body.InterpolatedPosition() + SmoothOffset;
                targetYaw = Body.FacingYaw;
                if (_rig != null)
                {
                    _rig.UpdateMotion(Body.Velocity, Body.OnFloor, dt);
                    _rig.SetStunned(Body.StunTime > 0f);
                }
            }
            else
            {
                pos = TargetPosition;
                targetYaw = TargetYaw;
                if (_rig != null)
                {
                    _rig.UpdateMotion(TargetVelocity, TargetGrounded, dt);
                    _rig.SetStunned(TargetStun > 0f);
                }
            }
            if (_rig != null) _rig.SetHeadScale(HeadScale);
            if (_nameTag != null) _nameTag.localPosition = new Vector3(0f, _tagHeight + (HeadScale - 1f) * 0.8f, 0f);
            bool stunned = Body != null ? Body.StunTime > 0f : TargetStun > 0f;
            UpdateDive(pos, Body != null ? Body.DiveTime : TargetDive);
            UpdateKnock(pos, stunned, Body != null ? Body.OnFloor : TargetGrounded, dt);
            transform.position = pos;
            UpdateYell(pos, Body != null ? Body.Velocity : TargetVelocity, Body != null ? Body.OnFloor : TargetGrounded);
            UpdateDust(pos, Body != null ? Body.Velocity : TargetVelocity, Body != null ? Body.OnFloor : TargetGrounded, dt);
            _yaw = Mathf.LerpAngle(_yaw, targetYaw, 1f - Mathf.Exp(-TurnRate * dt));
            if (_model != null) _model.rotation = Quaternion.Euler(0f, _yaw, 0f);
            UpdateEmoteLabel(dt);
        }

        void UpdateEmoteLabel(float dt)
        {
            if (!_emoteShown) return;
            _emoteTime += dt;
            if (_emoteTime < EmoteSeconds) return;
            _emoteShown = false;
            if (_emoteLabel != null) _emoteLabel.text = "";
        }
    }
}
