using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>
    /// 빌드 버전 (git 커밋 앞 7자리, Godot BuildInfo 이식). 업데이트가 실제로 반영됐는지 화면에서 확인하는 용도.
    /// 빌드 도구(ProjectTools)가 빌드 직전에 Resources/build_version.txt 를 만든다. 없으면 "dev".
    /// </summary>
    public static class BuildInfo
    {
        static string _version;

        public static string Version
        {
            get
            {
                if (_version != null) return _version;
                var t = Resources.Load<TextAsset>("build_version");
                _version = t != null && t.text.Trim() != "" ? t.text.Trim() : "dev";
                return _version;
            }
        }
    }
}
