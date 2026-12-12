using PartyWorld.Maps;
using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 캐릭터 모습 (Godot CharacterVisual 대신 쓰는 임시 도형 캐릭터).
    ///  - 내 캐릭터: Body를 따라 직전 틱과 이번 틱 사이 위치로 그린다 (60Hz 물리에서도 부드럽게).
    ///  - 다른 플레이어: RemotePlayer가 TargetPosition/TargetYaw를 넣어 준다.
    /// 도는 것은 여기서 한 번만 부드럽게 한다. 감정표현은 1.2초짜리 간단한 몸짓으로 보여 준다.
    /// </summary>
    public class PlayerVisual : MonoBehaviour
    {
        const float TurnRate = 18f;
        const float EmoteSeconds = 1.2f;

        public PlayerBody Body;
        public Vector3 TargetPosition;
        public float TargetYaw;
        /// <summary>서버 보정 직후 모습에만 남겨 두는 오프셋 (빠르게 0으로 줄어든다)</summary>
        public Vector3 SmoothOffset;

        Transform _model;
        float _yaw;
        int _emote = -1;
        float _emoteTime;
        TextMesh _emoteLabel;

        public static PlayerVisual Create(PlayerBody body, Color color, string nickname = null)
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

            var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.Destroy(capsule.GetComponent<Collider>());
            capsule.transform.SetParent(v._model, false);
            capsule.transform.localPosition = new Vector3(0f, PlayerBody.CapsuleHeight * 0.5f, 0f);
            capsule.transform.localScale = new Vector3(PlayerBody.CapsuleRadius * 2f, PlayerBody.CapsuleHeight * 0.5f, PlayerBody.CapsuleRadius * 2f);
            capsule.GetComponent<Renderer>().sharedMaterial = GameMap.NewLit(color);

            // 앞쪽 표시 (눈 대신): 어느 쪽을 보는지 알 수 있게
            var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(nose.GetComponent<Collider>());
            nose.transform.SetParent(v._model, false);
            nose.transform.localPosition = new Vector3(0f, 1.25f, PlayerBody.CapsuleRadius);
            nose.transform.localScale = new Vector3(0.35f, 0.15f, 0.2f);
            nose.GetComponent<Renderer>().sharedMaterial = GameMap.NewLit(Color.white);

            if (!string.IsNullOrEmpty(nickname))
            {
                var tag = new GameObject("NameTag");
                tag.transform.SetParent(root.transform, false);
                tag.transform.localPosition = new Vector3(0f, 2.2f, 0f);
                GameMap.MakeText(tag, nickname, 0.32f, Color.white);
                tag.AddComponent<Billboard>();
            }
            var emote = new GameObject("EmoteLabel");
            emote.transform.SetParent(root.transform, false);
            emote.transform.localPosition = new Vector3(0f, 2.65f, 0f);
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

        public void PlayEmote(int id)
        {
            if (id < 0 || id >= Net.NetConfig.Emotes.Length) return;
            _emote = id;
            _emoteTime = 0f;
            if (_emoteLabel != null) _emoteLabel.text = Net.NetConfig.EmoteLabels[id];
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
            }
            else
            {
                pos = TargetPosition;
                targetYaw = TargetYaw;
            }
            transform.position = pos;
            _yaw = Mathf.LerpAngle(_yaw, targetYaw, 1f - Mathf.Exp(-TurnRate * dt));
            if (_model != null) _model.rotation = Quaternion.Euler(0f, _yaw, 0f);
            AnimateEmote(dt);
        }

        void AnimateEmote(float dt)
        {
            if (_model == null) return;
            if (_emote < 0)
            {
                _model.localPosition = Vector3.zero;
                _model.localScale = Vector3.one;
                return;
            }
            _emoteTime += dt;
            float t = _emoteTime / EmoteSeconds;
            if (t >= 1f)
            {
                _emote = -1;
                if (_emoteLabel != null) _emoteLabel.text = "";
                return;
            }
            float wave = Mathf.Sin(t * Mathf.PI * 6f);
            switch (_emote)
            {
                case 0: // 인사: 좌우로 흔들
                    _model.rotation = Quaternion.Euler(0f, _yaw, wave * 12f);
                    break;
                case 1: // 춤: 빙글
                    _model.rotation = Quaternion.Euler(0f, _yaw + t * 720f, 0f);
                    _model.localPosition = new Vector3(0f, Mathf.Abs(wave) * 0.15f, 0f);
                    break;
                case 2: // 만세: 깡충
                    _model.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(t * Mathf.PI * 3f)) * 0.6f, 0f);
                    break;
                default: // 시무룩: 납작
                    _model.localScale = new Vector3(1.08f, Mathf.Lerp(1f, 0.75f, Mathf.Sin(t * Mathf.PI)), 1.08f);
                    break;
            }
        }
    }
}
