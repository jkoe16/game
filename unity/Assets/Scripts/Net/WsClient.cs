using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PartyWorld.Net
{
    /// <summary>
    /// WebSocket 클라이언트. 웹 빌드는 브라우저 WebSocket(WebSocket.jslib), 그 밖(에디터·PC·테스트)은 .NET ClientWebSocket.
    /// 받은 메시지는 큐에 쌓아 두고 게임 루프가 Poll로 꺼낸다.
    /// </summary>
    public abstract class WsClient : IDisposable
    {
        public enum EventKind { Open, Text, Binary, Closed }

        public struct Event
        {
            public EventKind Kind;
            public string Text;
            public byte[] Data;
        }

        public static WsClient Create()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new BrowserWsClient();
#else
            return new NativeWsClient();
#endif
        }

        public abstract void Connect(string url);
        public abstract bool Poll(out Event e);
        public abstract bool IsOpen { get; }
        public abstract void SendText(string text);
        public abstract void SendBinary(byte[] data);
        public abstract void Close();
        public void Dispose() => Close();
    }

    /// <summary>.NET ClientWebSocket 구현 (에디터, PC 빌드, 테스트)</summary>
    public sealed class NativeWsClient : WsClient
    {
        readonly ConcurrentQueue<Event> _events = new ConcurrentQueue<Event>();
        readonly ConcurrentQueue<(byte[], WebSocketMessageType)> _outbox = new ConcurrentQueue<(byte[], WebSocketMessageType)>();
        readonly SemaphoreSlim _sendSignal = new SemaphoreSlim(0);
        ClientWebSocket _ws;
        CancellationTokenSource _cts;
        volatile bool _open;
        int _closedReported;

        public override bool IsOpen => _open;

        public override void Connect(string url)
        {
            _ws = new ClientWebSocket();
            _cts = new CancellationTokenSource();
            Task.Run(() => Run(new Uri(url)));
        }

        async Task Run(Uri uri)
        {
            try
            {
                await _ws.ConnectAsync(uri, _cts.Token);
                _open = true;
                _ = Task.Run(SendLoop);
                _events.Enqueue(new Event { Kind = EventKind.Open });
                var buf = new byte[1 << 16];
                var msg = new System.IO.MemoryStream();
                while (!_cts.IsCancellationRequested)
                {
                    WebSocketReceiveResult r = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), _cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    msg.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    byte[] data = msg.ToArray();
                    msg.SetLength(0);
                    _events.Enqueue(r.MessageType == WebSocketMessageType.Text
                        ? new Event { Kind = EventKind.Text, Text = Encoding.UTF8.GetString(data) }
                        : new Event { Kind = EventKind.Binary, Data = data });
                }
            }
            catch (Exception)
            {
                // 접속 실패·끊김: 아래에서 Closed 이벤트
            }
            ReportClosed();
        }

        void ReportClosed()
        {
            _open = false;
            if (Interlocked.Exchange(ref _closedReported, 1) == 0) _events.Enqueue(new Event { Kind = EventKind.Closed });
        }

        public override bool Poll(out Event e) => _events.TryDequeue(out e);

        public override void SendText(string text) => Send(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text);

        public override void SendBinary(byte[] data) => Send(data, WebSocketMessageType.Binary);

        void Send(byte[] data, WebSocketMessageType type)
        {
            if (!_open) return;
            // 보낸 순서대로 나가도록 큐에 넣고 보내는 작업 하나가 차례로 꺼내 보낸다
            _outbox.Enqueue((data, type));
            _sendSignal.Release();
        }

        async Task SendLoop()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    await _sendSignal.WaitAsync(_cts.Token);
                    while (_outbox.TryDequeue(out var item))
                    {
                        await _ws.SendAsync(new ArraySegment<byte>(item.Item1), item.Item2, true, _cts.Token);
                    }
                }
            }
            catch (Exception)
            {
                ReportClosed();
            }
        }

        public override void Close()
        {
            if (_ws == null) return;
            bool wasOpen = _open;
            _open = false;
            ClientWebSocket ws = _ws;
            CancellationTokenSource cts = _cts;
            if (wasOpen && ws.State == WebSocketState.Open)
            {
                // 남은 메시지(예: "leave")를 마저 보내고 정상 종료 → 서버가 바로 자리를 정리할 수 있다
                _ = Task.Run(async () =>
                {
                    for (int i = 0; i < 30 && !_outbox.IsEmpty; i++) await Task.Delay(10);
                    try
                    {
                        using (var t = new CancellationTokenSource(500)) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", t.Token);
                    }
                    catch (Exception) { }
                    try { cts.Cancel(); } catch (ObjectDisposedException) { }
                    try { ws.Abort(); } catch (Exception) { }
                });
            }
            else
            {
                try { cts.Cancel(); } catch (ObjectDisposedException) { }
                try { ws.Abort(); } catch (Exception) { }
            }
            ReportClosed();
        }
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    /// <summary>브라우저 WebSocket 구현 (Assets/Plugins/WebGL/WebSocket.jslib)</summary>
    public sealed class BrowserWsClient : WsClient
    {
        [DllImport("__Internal")] static extern int PwWsConnect(string url);
        [DllImport("__Internal")] static extern int PwWsState(int id);
        [DllImport("__Internal")] static extern int PwWsPeekType(int id);
        [DllImport("__Internal")] static extern int PwWsPeekSize(int id);
        [DllImport("__Internal")] static extern void PwWsRead(int id, byte[] buffer, int length);
        [DllImport("__Internal")] static extern void PwWsSend(int id, byte[] data, int length, int isText);
        [DllImport("__Internal")] static extern void PwWsClose(int id);

        int _id = -1;
        bool _closedReported;

        public override bool IsOpen => _id >= 0 && PwWsState(_id) == 1;

        public override void Connect(string url) => _id = PwWsConnect(url);

        public override bool Poll(out Event e)
        {
            e = default;
            if (_id < 0) return false;
            int type = PwWsPeekType(_id);
            if (type < 0) return false;
            int size = PwWsPeekSize(_id);
            var buf = new byte[size];
            PwWsRead(_id, buf, size);
            switch (type)
            {
                case 0: e = new Event { Kind = EventKind.Text, Text = Encoding.UTF8.GetString(buf) }; break;
                case 1: e = new Event { Kind = EventKind.Binary, Data = buf }; break;
                case 2: e = new Event { Kind = EventKind.Open }; break;
                default:
                    if (_closedReported) return false;
                    _closedReported = true;
                    e = new Event { Kind = EventKind.Closed };
                    break;
            }
            return true;
        }

        public override void SendText(string text)
        {
            if (!IsOpen) return;
            byte[] b = Encoding.UTF8.GetBytes(text);
            PwWsSend(_id, b, b.Length, 1);
        }

        public override void SendBinary(byte[] data)
        {
            if (IsOpen) PwWsSend(_id, data, data.Length, 0);
        }

        public override void Close()
        {
            if (_id >= 0) PwWsClose(_id);
        }
    }
#endif
}
