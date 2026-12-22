using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.TestTools;

namespace PartyWorld.Ci
{
    /// <summary>
    /// Unity 편집기(라이선스) 없이 시험을 돌린다: 리눅스 서버 빌드가 켜질 때 끼어들어 Assets/Tests 의 시험을 차례로 실행한다.
    /// 물리·코루틴·WebSocket 은 진짜 Unity 플레이어의 것이다.
    /// 인자: --ci-shard=0/3 (나눠 돌리기) --ci-filter=이름일부 --ci-results=파일
    /// Explicit 과 Live(실제 서버를 쓰는 것) 시험은 편집기에서처럼 건너뛴다.
    /// </summary>
    public class CiTestRunner : MonoBehaviour
    {
        const float DefaultTimeoutSec = 180f; // Unity Test Framework 의 기본값과 같다

        /// <summary>화면 없이는 게임이 캐릭터 모습·셰이더를 만들지 않아서(GameMap.Headless) 확인할 수 없는 시험. 편집기에서는 그대로 돈다</summary>
        static readonly string[] NeedsScreen =
        {
            "CharacterPolishPlayTests.CharacterUsesToonMapDoesNot", // 셰이더 값
            "GameAudioPlayTests.MovementMakesSounds", // 마지막 비명은 캐릭터 모습이 낸다
        };

        class Case
        {
            public Type Fixture;
            public MethodInfo Method;
            public object[] Args;
            public string Name;
            public float Timeout;
        }

        readonly List<string> _failures = new List<string>();
        readonly List<string> _logErrors = new List<string>();
        int _passed, _ignored;
        Exception _error;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void Boot()
        {
            // 첫 장면의 게임 시작점은 필요 없다. 시험은 저마다 필요한 것을 만든다
            foreach (GameObject go in FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (go.transform.parent == null) DestroyImmediate(go);
            // 시험의 뒷정리(뿌리 오브젝트 모두 지우기)에 걸리지 않게 숨긴다
            var runner = new GameObject("CiTestRunner") { hideFlags = HideFlags.HideAndDontSave };
            runner.AddComponent<CiTestRunner>();
        }

        static string Arg(string name, string fallback)
        {
            foreach (string a in Environment.GetCommandLineArgs())
                if (a.StartsWith(name + "=", StringComparison.Ordinal)) return a.Substring(name.Length + 1);
            return fallback;
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            string[] shard = Arg("--ci-shard", "0/1").Split('/');
            int index = int.Parse(shard[0]), count = int.Parse(shard[1]);
            string filter = Arg("--ci-filter", "");
            List<Case> all = Collect().Where(c => filter == "" || c.Name.Contains(filter)).ToList();
            List<Case> mine = all.Where((c, i) => i % count == index).ToList();
            Print($"시험 {mine.Count}개 (전체 {all.Count}개, 조각 {index + 1}/{count})");
            foreach (Case c in mine)
            {
                if (Array.IndexOf(NeedsScreen, c.Name) < 0) yield return Run(c);
                else
                {
                    _ignored++;
                    Print($"건너뜀 {c.Name}: 화면이 있어야 확인할 수 있음 (편집기에서 돌려 주세요)");
                }
            }
            Application.logMessageReceived -= OnLog;
            string summary = $"통과 {_passed} · 실패 {_failures.Count} · 건너뜀 {_ignored}";
            Print("끝: " + summary);
            string file = Arg("--ci-results", "");
            if (file != "") System.IO.File.WriteAllText(file, $"{_passed} {_failures.Count} {_ignored}\n{string.Join("\n", _failures)}\n");
            Application.Quit(_failures.Count > 0 || mine.Count == 0 ? 1 : 0);
        }

        static void Print(string text) => Console.WriteLine("[CI] " + text);

        void OnLog(string text, string stack, LogType type)
        {
            // 편집기의 시험 실행기처럼, 예상하지 못한 오류 로그가 나오면 그 시험은 실패다
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) _logErrors.Add(text + "\n" + stack);
        }

        // ------------------------------------------------------------------ 시험 찾기

        static bool Skipped(MemberInfo m) =>
            m.IsDefined(typeof(ExplicitAttribute), true) || m.IsDefined(typeof(IgnoreAttribute), true)
            || m.GetCustomAttributes(typeof(CategoryAttribute), true).Cast<CategoryAttribute>().Any(c => c.Name == "Live");

        static IEnumerable<Case> Collect()
        {
            foreach (Type t in typeof(CiTestRunner).Assembly.GetTypes().Where(t => !t.IsAbstract && !Skipped(t)).OrderBy(t => t.FullName, StringComparer.Ordinal))
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public).OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                var cases = m.GetCustomAttributes(typeof(TestCaseAttribute), true).Cast<TestCaseAttribute>().ToList();
                if (cases.Count == 0 && !m.IsDefined(typeof(TestAttribute), true) && !m.IsDefined(typeof(UnityTestAttribute), true) || Skipped(m)) continue;
                CustomAttributeData limit = m.CustomAttributes.FirstOrDefault(a => a.AttributeType == typeof(TimeoutAttribute));
                float timeout = limit != null ? (int)limit.ConstructorArguments[0].Value / 1000f : DefaultTimeoutSec;
                IEnumerable<object[]> sets = cases.Count > 0 ? cases.Select(c => Converted(c.Arguments, m.GetParameters())) : Combinations(m);
                foreach (object[] args in sets)
                    yield return new Case { Fixture = t, Method = m, Args = args, Timeout = timeout, Name = $"{t.Name}.{m.Name}" + (args.Length > 0 ? $"({string.Join(", ", args)})" : "") };
            }
        }

        static object[] Converted(object[] args, ParameterInfo[] ps) =>
            args.Select((a, i) => a is IConvertible && !ps[i].ParameterType.IsEnum ? Convert.ChangeType(a, ps[i].ParameterType) : a).ToArray();

        /// <summary>[Values] 가 붙은 인자들의 모든 조합</summary>
        static IEnumerable<object[]> Combinations(MethodInfo m)
        {
            IEnumerable<object[]> sets = new[] { new object[0] };
            foreach (ParameterInfo p in m.GetParameters())
            {
                var source = (IParameterDataSource)p.GetCustomAttributes(false).First(a => a is IParameterDataSource);
                object[] values = source.GetData(new NUnit.Framework.Internal.ParameterWrapper(new NUnit.Framework.Internal.MethodWrapper(m.DeclaringType, m), p)).Cast<object>().ToArray();
                sets = sets.SelectMany(s => values.Select(v => s.Append(v).ToArray())).ToList();
            }
            return sets;
        }

        // ------------------------------------------------------------------ 하나 돌리기

        IEnumerator Run(Case c)
        {
            float began = Time.realtimeSinceStartup;
            _error = null;
            _logErrors.Clear();
            object fixture = Activator.CreateInstance(c.Fixture);
            foreach (MethodInfo m in Marked(c.Fixture, typeof(SetUpAttribute), typeof(UnitySetUpAttribute)))
                if (_error == null) yield return Guard(fixture, m, null, c.Timeout);
            if (_error == null) yield return Guard(fixture, c.Method, c.Args, c.Timeout);
            Exception error = _error;
            foreach (MethodInfo m in Marked(c.Fixture, typeof(UnityTearDownAttribute), typeof(TearDownAttribute)))
            {
                _error = null;
                yield return Guard(fixture, m, null, c.Timeout);
                error = error ?? _error;
            }
            string took = $"({Time.realtimeSinceStartup - began:0.0}초)";
            if (error is IgnoreException)
            {
                _ignored++;
                Print($"건너뜀 {c.Name}: {error.Message}");
            }
            else if (error != null && !(error is SuccessException) || _logErrors.Count > 0)
            {
                string why = error != null && !(error is SuccessException) ? error is AssertionException ? error.Message.Trim() + "\n" + error.StackTrace : error.ToString() : "오류 로그: " + _logErrors[0].Trim();
                _failures.Add(c.Name + "\n" + why);
                Print($"실패 {c.Name} {took}\n{why}");
            }
            else
            {
                _passed++;
                Print($"통과 {c.Name} {took}");
            }
        }

        static IEnumerable<MethodInfo> Marked(Type t, params Type[] marks) =>
            marks.SelectMany(a => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.IsDefined(a, true)));

        /// <summary>메서드 하나를 끝까지 돌린다. 코루틴 안에서 난 예외도 잡고, 너무 오래 걸리면 실패로 끝낸다</summary>
        IEnumerator Guard(object fixture, MethodInfo m, object[] args, float timeout)
        {
            object result;
            try
            {
                result = m.Invoke(fixture, args);
            }
            catch (Exception ex)
            {
                _error = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                yield break;
            }
            float end = Time.realtimeSinceStartup + timeout;
            if (result is Task task)
            {
                while (!task.IsCompleted && Time.realtimeSinceStartup < end) yield return null;
                if (!task.IsCompleted) _error = new TimeoutException($"{timeout}초 안에 끝나지 않음");
                else if (task.IsFaulted) _error = task.Exception.InnerException;
                yield break;
            }
            if (!(result is IEnumerator root)) yield break;
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                bool more;
                try
                {
                    more = stack.Peek().MoveNext();
                }
                catch (Exception ex)
                {
                    _error = ex;
                    yield break;
                }
                if (Time.realtimeSinceStartup > end)
                {
                    _error = new TimeoutException($"{timeout}초 안에 끝나지 않음");
                    yield break;
                }
                if (!more) stack.Pop();
                else if (stack.Peek().Current is IEnumerator inner && !(inner is CustomYieldInstruction)) stack.Push(inner);
                else yield return stack.Peek().Current;
            }
        }
    }
}
