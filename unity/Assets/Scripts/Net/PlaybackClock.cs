using System;

namespace PartyWorld.Net
{
    /// <summary>
    /// 다른 사람을 그리는 시계. 서버 틱을 부드럽게 따라가고, 보간 지연을 인터넷 상태에 맞춘다.
    ///  - 스냅샷이 고르게 오면 100ms 만 늦게 그리고, 들쭉날쭉하면 그만큼(최대 300ms) 더 쌓아 두고 그려 멈칫거리지 않는다.
    ///  - 시각을 한 번에 옮기지 않고 재생 속도를 조금 바꿔 맞춘다 (느리게 90%, 빠르게 104%). 크게 어긋났을 때만 바로 맞춘다.
    /// 순수 계산이라 엔진 없이 검사할 수 있다. 시각(초)은 부르는 쪽이 준다.
    /// </summary>
    public sealed class PlaybackClock
    {
        public const float MaxDelayTicks = 18f;
        const double WindowSec = 4.0;
        const int Samples = 128;
        const double SnapTicks = 30.0, SlowRate = 0.10, FastRate = 0.04;

        readonly double[] _at = new double[Samples];
        readonly double[] _offset = new double[Samples];
        int _count, _head, _lastTick, _gap;
        double _line, _render, _now;
        bool _started;

        /// <summary>지금 서버 틱 추정 (가장 빨리 온 스냅샷 기준)</summary>
        public float ServerTick => (float)(_now * NetConfig.TickRate + _line);
        /// <summary>다른 사람을 그릴 틱</summary>
        public float RenderTick => (float)_render;
        /// <summary>목표 보간 지연 (틱)</summary>
        public float TargetDelay { get; private set; } = NetConfig.InterpDelayTicks;
        /// <summary>최근 스냅샷 도착 흔들림 (틱)</summary>
        public float Jitter { get; private set; }

        public void Reset(int tick, double now)
        {
            _count = _head = 0;
            _gap = 0;
            _lastTick = tick;
            _now = now;
            _line = tick - now * NetConfig.TickRate;
            _render = tick - NetConfig.InterpDelayTicks;
            TargetDelay = NetConfig.InterpDelayTicks;
            Jitter = 0f;
            _started = true;
        }

        /// <summary>오프라인: 시각을 그대로 정한다</summary>
        public void Set(int tick)
        {
            _now = 0;
            _line = tick;
            _render = tick - NetConfig.InterpDelayTicks;
            _started = false;
        }

        /// <summary>스냅샷 도착. everyOther = 먼 사람이 두 번에 한 번만 실리는 붐비는 방</summary>
        public void OnSnapshot(int tick, double now, bool everyOther)
        {
            if (!_started) Reset(tick, now);
            _gap = Math.Max(1, Math.Min(tick - _lastTick, NetConfig.SnapshotEveryNTicksBusy)) * (everyOther ? 2 : 1);
            _lastTick = tick;
            _at[_head] = now;
            _offset[_head] = tick - now * NetConfig.TickRate;
            _head = (_head + 1) % Samples;
            _count = Math.Min(_count + 1, Samples);

            double best = double.MinValue, worst = double.MaxValue;
            for (int i = 0; i < _count; i++)
            {
                if (now - _at[i] > WindowSec) continue;
                best = Math.Max(best, _offset[i]);
                worst = Math.Min(worst, _offset[i]);
            }
            Jitter = (float)(best - worst);
            TargetDelay = Math.Max(NetConfig.InterpDelayTicks, Math.Min(_gap + Jitter + 1f, MaxDelayTicks));
            // 앞선 스냅샷은 바로 믿고, 늦어진 쪽(경로가 바뀜·시계 차이)은 창에서 빠른 것이 사라진 뒤에 따라간다
            _line = Math.Abs(best - _line) > SnapTicks || best > _line ? best : _line + (best - _line) * 0.1;
        }

        /// <summary>매 프레임: 그리는 시각을 앞으로 (절대 뒤로 가지 않는다)</summary>
        public void Advance(double now)
        {
            if (!_started) return;
            double step = Math.Max(0.0, now - _now) * NetConfig.TickRate;
            _now = now;
            double target = now * NetConfig.TickRate + _line - TargetDelay;
            double error = target - (_render + step);
            if (Math.Abs(error) > SnapTicks)
            {
                _render = target;
                return;
            }
            double adjust = Math.Max(-step * SlowRate, Math.Min(error, step * FastRate));
            _render += step + adjust;
        }
    }
}
