using System.Reflection;

namespace PartyWorld.UI
{
    /// <summary>
    /// 웹 빌드의 WebGLInput 설정. Unity 6.7 에서는 WebGL 모듈이 스크립트 컴파일에 직접 연결되지 않아
    /// 실행 중에 이름으로 찾아 쓴다 (Assets/link.xml 이 빌드에서 지워지지 않게 지킨다).
    /// </summary>
    public static class WebInput
    {
        static System.Type _type;
        static bool _looked;

        static System.Type Type
        {
            get
            {
                if (_looked) return _type;
                _looked = true;
                _type = System.Type.GetType("UnityEngine.WebGLInput, UnityEngine.WebGLModule");
                if (_type == null)
                {
                    foreach (Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        foreach (System.Type t in SafeTypes(a))
                        {
                            if (t.Name == "WebGLInput") return _type = t;
                        }
                    }
                }
                return _type;
            }
        }

        static System.Type[] SafeTypes(Assembly a)
        {
            if (!a.GetName().Name.Contains("WebGL")) return System.Type.EmptyTypes;
            try { return a.GetTypes(); }
            catch { return System.Type.EmptyTypes; }
        }

        static void Set(string name, bool value)
        {
            PropertyInfo p = Type?.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
            if (p != null && p.CanWrite) p.SetValue(null, value);
            else UnityEngine.Debug.LogWarning("[WebInput] WebGLInput." + name + " 없음");
        }

        /// <summary>브라우저가 Esc로 마우스를 풀면 게임도 풀린 것으로 본다</summary>
        public static bool StickyCursorLock { set => Set("stickyCursorLock", value); }

        /// <summary>글자 입력칸이 열려 있으면 false: 키보드 입력을 브라우저 입력칸에 넘긴다</summary>
        public static bool CaptureAllKeyboardInput { set => Set("captureAllKeyboardInput", value); }
    }
}