namespace PartyWorld.Game
{
    /// <summary>
    /// 초대 링크(?room=코드)로 들어왔을 때 그 방에 한 번 바로 들어가기.
    /// 로그인·프로필 저장은 "바쁨" 상태 안에서 끝나므로, 메뉴에 도착했다는 표시만 남기고
    /// 실제 입장은 바쁨이 풀린 다음 프레임에 한다 (바쁜 동안 부르면 입장 요청이 그냥 버려졌다).
    /// </summary>
    public sealed class InviteJoin
    {
        bool _pending, _ready;

        public InviteJoin(string code) { _pending = !string.IsNullOrEmpty(code); }

        /// <summary>아직 이 초대로 들어가지 않았나 (게스트 버튼 문구에 씀)</summary>
        public bool Pending => _pending;

        /// <summary>로그인이나 첫 프로필 저장이 끝나 메뉴에 도착했다</summary>
        public void ReachedMenu() { if (_pending) _ready = true; }

        /// <summary>지금 들어가야 하면 true를 한 번만 돌려준다</summary>
        public bool TakeJoin(bool busy)
        {
            if (!_ready || busy) return false;
            _ready = _pending = false;
            return true;
        }
    }
}
