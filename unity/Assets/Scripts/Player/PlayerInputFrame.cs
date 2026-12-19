using UnityEngine;

namespace PartyWorld.Player
{
    /// <summary>
    /// 한 물리 틱 동안의 플레이어 입력 (Godot PlayerInput 이식).
    /// 이동값은 -127..127 정수로 양자화해서 클라이언트 예측과 서버 시뮬레이션이 완전히 같은 값을 쓴다.
    /// 좌표: Unity 월드 기준 x = 오른쪽, z = 앞쪽(+Z). Godot은 앞쪽이 -Z라서 네트워크 단계에서 z 부호를 바꿔야 한다.
    /// </summary>
    public struct PlayerInputFrame
    {
        public const int FlagJump = 1;
        public const int FlagInteract = 2;
        public const int FlagUse = 4;
        public const int FlagDive = 8;
        public const int ValidFlags = FlagJump | FlagInteract | FlagUse | FlagDive;
        public const int Quant = 127;

        public int Seq;
        public int MoveX;
        public int MoveZ;
        public bool Jump;
        public bool Interact;
        /// <summary>들고 있는 아이템 쓰기</summary>
        public bool Use;
        /// <summary>앞으로 몸 던지기 (다이브)</summary>
        public bool Dive;

        public void SetMove(Vector2 v)
        {
            Vector2 m = Vector2.ClampMagnitude(v, 1f);
            MoveX = Mathf.Clamp(Mathf.RoundToInt(m.x * Quant), -Quant, Quant);
            MoveZ = Mathf.Clamp(Mathf.RoundToInt(m.y * Quant), -Quant, Quant);
        }

        /// <summary>항상 길이 1 이하로 제한된 이동 벡터 (위조된 값도 여기서 제한됨). x = 월드 X, y = 월드 Z.</summary>
        public Vector2 GetMove()
        {
            return Vector2.ClampMagnitude(new Vector2((float)MoveX / Quant, (float)MoveZ / Quant), 1f);
        }

        public int GetFlags()
        {
            int f = 0;
            if (Jump) f |= FlagJump;
            if (Interact) f |= FlagInteract;
            if (Use) f |= FlagUse;
            if (Dive) f |= FlagDive;
            return f;
        }
    }
}
