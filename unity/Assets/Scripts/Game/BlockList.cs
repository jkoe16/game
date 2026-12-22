using System.Collections.Generic;
using UnityEngine;

namespace PartyWorld.Game
{
    /// <summary>내가 차단한 사람 (이 기기에 닉네임으로 저장): 감정표현·퀵메시지·친구 신청이 안 보이고 이름이 가려진다</summary>
    public static class BlockList
    {
        const string Key = "blocked_names";
        const int Max = 100;
        static List<string> _names;

        static List<string> Names
        {
            get
            {
                if (_names != null) return _names;
                _names = new List<string>();
                foreach (string s in PlayerPrefs.GetString(Key, "").Split('\n')) if (s != "") _names.Add(s);
                return _names;
            }
        }

        public static bool Has(string nickname) => !string.IsNullOrEmpty(nickname) && Names.Contains(nickname);

        public static void Set(string nickname, bool blocked)
        {
            if (string.IsNullOrEmpty(nickname) || Has(nickname) == blocked) return;
            if (blocked)
            {
                Names.Add(nickname);
                if (Names.Count > Max) Names.RemoveAt(0);
            }
            else Names.Remove(nickname);
            PlayerPrefs.SetString(Key, string.Join("\n", Names));
            PlayerPrefs.Save();
        }
    }
}
