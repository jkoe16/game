using UnityEngine;

namespace PartyWorld.Auth
{
    /// <summary>
    /// Firebase 공개 설정 (Resources/firebase.json). 저장소의 config/firebase.cfg 에서 편집기 도구가 만든다
    /// (PartyWorld/Sync Firebase Config, 빌드 때 자동). 웹 API 키는 공개 식별자라 게임에 들어가도 된다.
    /// 비밀 값(서비스 계정 키)은 절대 여기에 넣지 않는다 — 서버만 파일/환경변수로 읽는다.
    /// </summary>
    [System.Serializable]
    public class FirebaseConfig
    {
        public string apiKey = "";
        public string projectId = "";

        public string AuthBaseUrl = "https://identitytoolkit.googleapis.com/v1";
        public string TokenBaseUrl = "https://securetoken.googleapis.com/v1";
        public string FirestoreBaseUrl = "https://firestore.googleapis.com/v1";
        public string JwksUrl = "https://www.googleapis.com/service_accounts/v1/jwk/securetoken@system.gserviceaccount.com";

        public bool IsReady => !string.IsNullOrEmpty(apiKey) && !string.IsNullOrEmpty(projectId);
        public string AuthDomain => projectId + ".firebaseapp.com";

        static FirebaseConfig _default;

        public static FirebaseConfig Default
        {
            get
            {
                if (_default != null) return _default;
                var asset = Resources.Load<TextAsset>("firebase");
                _default = asset != null ? JsonUtility.FromJson<FirebaseConfig>(asset.text) ?? new FirebaseConfig() : new FirebaseConfig();
                return _default;
            }
        }
    }
}
