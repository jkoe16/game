using System;
using System.Threading.Tasks;
using PartyWorld.Auth;
using UnityEngine;

namespace PartyWorld.Net
{
    /// <summary>
    /// 클라우드 서버 깨우기: 무료 호스팅은 한동안 아무도 없으면 꺼지고, 다시 켜지는 데 1분쯤 걸린다.
    /// 메뉴가 뜨자마자 상태 확인 주소를 불러 미리 깨우고, 접속 전에 준비됐는지 기다린다.
    /// </summary>
    public class ServerWake
    {
        public enum State { Idle, Waking, Ready, Failed }

        /// <summary>이 시간 동안 답이 없으면 포기한다 (초)</summary>
        public const float GiveUpSec = 150f;
        const float RetrySec = 2f;
        /// <summary>확인한 지 이만큼 지났으면 다시 확인한다. 서버는 15분쯤 조용하면 꺼진다 (초)</summary>
        const float FreshSec = 600f;

        readonly Func<string, Task<HttpResult>> _get;
        readonly Func<float, Task> _wait;
        readonly Func<float> _now;
        Task<bool> _running;
        float _startedAt, _readyAt;

        public State Status { get; private set; } = State.Idle;
        public float WaitedSec => Status == State.Waking ? _now() - _startedAt : 0f;

        public ServerWake(Func<string, Task<HttpResult>> get = null, Func<float, Task> wait = null, Func<float> now = null)
        {
            _get = get ?? (url => Http.Get(url));
            _wait = wait ?? WaitSeconds;
            _now = now ?? (() => Time.realtimeSinceStartup);
        }

        // 웹에는 스레드가 없어 Task.Delay를 쓸 수 없다
        static async Task WaitSeconds(float sec) => await Awaitable.WaitForSecondsAsync(sec);

        /// <summary>클라우드 서버(wss)만 깨운다. 내 PC·같은 와이파이 서버는 바로 접속하면 된다.</summary>
        public static bool IsCloud(string wsUrl) => Uri.TryCreate(wsUrl, UriKind.Absolute, out Uri u) && u.Scheme == "wss";

        /// <summary>준비될 때까지 기다린다. false = 시간 안에 답이 없음. 여러 번 불러도 확인은 하나만 돈다.</summary>
        public Task<bool> Ensure(string wsUrl)
        {
            if (!IsCloud(wsUrl)) return Task.FromResult(true);
            if (Status == State.Ready && _now() - _readyAt < FreshSec) return Task.FromResult(true);
            if (_running != null && !_running.IsCompleted) return _running;
            return _running = Wake(GatewayApi.HttpBase(wsUrl) + "/healthz");
        }

        async Task<bool> Wake(string url)
        {
            Status = State.Waking;
            _startedAt = _now();
            while (true)
            {
                HttpResult r = await _get(url);
                if (r.Ok)
                {
                    _readyAt = _now();
                    Status = State.Ready;
                    return true;
                }
                if (_now() - _startedAt >= GiveUpSec) break;
                await _wait(RetrySec);
            }
            Status = State.Failed;
            return false;
        }

        /// <summary>메뉴 아래에 보여 줄 한 줄 ("" = 보여 줄 것 없음)</summary>
        public string Label()
        {
            switch (Status)
            {
                // 이미 켜져 있으면 금방 답이 오므로 잠깐은 "확인"이라고만 한다
                case State.Waking: return WaitedSec < 3f ? "서버 확인 중…" : $"서버 켜는 중… {WaitedSec:0}초 (1분쯤 걸려요)";
                case State.Ready: return "서버 준비 완료";
                case State.Failed: return "서버가 응답하지 않아요";
                default: return "";
            }
        }
    }
}
