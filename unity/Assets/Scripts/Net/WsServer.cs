using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PartyWorld.Net
{
    /// <summary>
    /// 의존성 없는 작은 WebSocket 서버 (RFC 6455, TcpListener 위). 리눅스 전용 서버 빌드와 에디터에서 같은 코드로 돈다.
    /// 받기는 연결마다 스레드 하나, 결과는 큐에 쌓아 두고 게임 루프(메인 스레드)가 Poll로 꺼내 간다.
    /// 보내기도 연결마다 스레드 하나: 게임 루프는 보낼 프레임을 대기열에 넣기만 하고 소켓에 직접 쓰지 않는다
    /// → 느린 연결(약한 와이파이·휴대폰) 하나가 서버 틱 전체를 멈추게 하지 않는다.
    /// 대기열이 밀리면 오래된 스냅샷(최신 것만 의미 있음)은 건너뛰고, 그래도 계속 쌓이면 그 연결만 끊는다(재접속으로 자리 이어받음).
    /// 앞단 게이트웨이(gateway.js)가 TLS와 경로 라우팅을 맡으므로 여기서는 평문 ws만 다룬다.
    /// </summary>
    public sealed class WsServer : IDisposable
    {
        public enum EventKind { Connected, Text, Binary, Disconnected }

        public struct Event
        {
            public EventKind Kind;
            public int PeerId;
            public string Text;
            public byte[] Data;
        }

        const int MaxMessageBytes = 1 << 18;
        const string Guid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        /// <summary>보낼 대기열이 이만큼 밀려 있으면 버려도 되는 프레임(스냅샷)은 건너뛴다 (약 1초분)</summary>
        const int SkipDroppableAboveBytes = 48 * 1024;
        /// <summary>보낼 대기열이 이만큼 쌓이면 너무 느린 연결로 보고 끊는다</summary>
        const int MaxQueuedBytes = 1024 * 1024;
        /// <summary>소켓 쓰기가 이 시간 넘게 막히면 끊는다 (보내기 스레드가 영원히 묶이지 않게)</summary>
        const int SendTimeoutMs = 5000;

        struct Frame
        {
            public byte[] Bytes;
            public bool Droppable;
        }

        sealed class Conn
        {
            public int Id;
            public TcpClient Client;
            public Stream Stream;
            public volatile bool Open;
            /// <summary>닫는 중: 보내기 스레드가 남은 프레임(닫기 프레임 포함)을 보낸 뒤 소켓을 닫는다</summary>
            public volatile bool Closing;
            public readonly ConcurrentQueue<Frame> Outbox = new ConcurrentQueue<Frame>();
            public readonly AutoResetEvent Wake = new AutoResetEvent(false);
            public int QueuedBytes;
            public int SkippedFrames;
            public Thread Writer;
        }

        /// <summary>점검용: 밀려서 건너뛴 스냅샷 수 / 너무 느려 끊은 연결 수</summary>
        public int SkippedFrames;
        public int SlowDisconnects;

        readonly ConcurrentQueue<Event> _events = new ConcurrentQueue<Event>();
        readonly ConcurrentDictionary<int, Conn> _conns = new ConcurrentDictionary<int, Conn>();
        TcpListener _listener;
        Thread _acceptThread;
        volatile bool _running;
        int _nextId = 1; // 1은 Godot에서 서버 번호였으므로 클라이언트는 2부터

        public int Port { get; private set; }
        public int MaxConnections = 64;

        public void Start(int port)
        {
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "WsServer.Accept" };
            _acceptThread.Start();
        }

        public bool Poll(out Event e) => _events.TryDequeue(out e);

        public bool IsOpen(int peerId) => _conns.TryGetValue(peerId, out Conn c) && c.Open;

        public void SendText(int peerId, string text) => SendFrame(peerId, TextFrame(text), false);

        public void SendBinary(int peerId, byte[] data) => SendFrame(peerId, BuildFrame(0x2, data), false);

        /// <summary>여러 명에게 같은 메시지를 보낼 때: 프레임을 한 번만 만들어 SendFrame으로 나눠 준다</summary>
        public static byte[] TextFrame(string text) => BuildFrame(0x1, Encoding.UTF8.GetBytes(text));

        public static byte[] BinaryFrame(byte[] data) => BuildFrame(0x2, data);

        /// <summary>
        /// 미리 만든 프레임을 보낸다 (대기열에 넣기만 하므로 막히지 않음). 같은 배열을 여러 연결에 넘겨도 된다 (읽기만 함).
        /// droppable = 대기열이 밀렸을 때 건너뛰어도 되는 것 (위치 스냅샷처럼 다음 것이 곧 오는 것)
        /// </summary>
        public void SendFrame(int peerId, byte[] frame, bool droppable)
        {
            if (_conns.TryGetValue(peerId, out Conn c) && c.Open && !c.Closing) Enqueue(c, frame, droppable);
        }

        public void Disconnect(int peerId)
        {
            if (_conns.TryGetValue(peerId, out Conn c)) Close(c, true);
        }

        public void Dispose()
        {
            _running = false;
            try { _listener?.Stop(); } catch (SocketException) { }
            foreach (Conn c in _conns.Values) Close(c, true);
        }

        void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (Exception)
                {
                    if (!_running) return;
                    continue;
                }
                if (_conns.Count >= MaxConnections)
                {
                    client.Close();
                    continue;
                }
                client.NoDelay = true; // 입력·스냅샷은 작고 자주 → 모아 보내지 않음
                client.SendTimeout = SendTimeoutMs;
                client.SendBufferSize = 128 * 1024;
                var conn = new Conn { Id = Interlocked.Increment(ref _nextId), Client = client };
                new Thread(() => ReadLoop(conn)) { IsBackground = true, Name = "WsServer.Conn" + conn.Id }.Start();
            }
        }

        void ReadLoop(Conn c)
        {
            try
            {
                c.Stream = c.Client.GetStream();
                c.Client.ReceiveTimeout = 0;
                if (!Handshake(c.Stream)) throw new IOException("bad handshake");
                c.Open = true;
                c.Writer = new Thread(() => WriteLoop(c)) { IsBackground = true, Name = "WsServer.Send" + c.Id };
                c.Writer.Start();
                _conns[c.Id] = c;
                _events.Enqueue(new Event { Kind = EventKind.Connected, PeerId = c.Id });

                var message = new MemoryStream();
                int messageOp = 0;
                var header = new byte[14];
                var mask = new byte[4];
                while (_running && c.Open)
                {
                    ReadExact(c.Stream, header, 0, 2);
                    bool fin = (header[0] & 0x80) != 0;
                    int op = header[0] & 0x0F;
                    bool masked = (header[1] & 0x80) != 0;
                    long len = header[1] & 0x7F;
                    if (len == 126)
                    {
                        ReadExact(c.Stream, header, 0, 2);
                        len = (header[0] << 8) | header[1];
                    }
                    else if (len == 127)
                    {
                        ReadExact(c.Stream, header, 0, 8);
                        len = 0;
                        for (int i = 0; i < 8; i++) len = (len << 8) | header[i];
                    }
                    if (!masked || len > MaxMessageBytes) throw new IOException("protocol violation");
                    ReadExact(c.Stream, mask, 0, 4);
                    var payload = new byte[len];
                    ReadExact(c.Stream, payload, 0, (int)len);
                    for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];

                    switch (op)
                    {
                        case 0x8: // close
                            throw new EndOfStreamException();
                        case 0x9: // ping → pong
                            if (c.Open && !c.Closing) Enqueue(c, BuildFrame(0xA, payload), false);
                            continue;
                        case 0xA: // pong
                            continue;
                        case 0x0: // continuation
                            if (messageOp == 0) throw new IOException("unexpected continuation");
                            break;
                        case 0x1:
                        case 0x2:
                            if (messageOp != 0) throw new IOException("interleaved message");
                            messageOp = op;
                            break;
                        default:
                            throw new IOException("unknown opcode");
                    }
                    message.Write(payload, 0, payload.Length);
                    if (message.Length > MaxMessageBytes) throw new IOException("message too large");
                    if (!fin) continue;

                    byte[] data = message.ToArray();
                    message.SetLength(0);
                    if (messageOp == 0x1)
                    {
                        _events.Enqueue(new Event { Kind = EventKind.Text, PeerId = c.Id, Text = Encoding.UTF8.GetString(data) });
                    }
                    else
                    {
                        _events.Enqueue(new Event { Kind = EventKind.Binary, PeerId = c.Id, Data = data });
                    }
                    messageOp = 0;
                }
            }
            catch (Exception)
            {
                // 연결 끊김·형식 위반: 아래에서 정리
            }
            Close(c, false);
        }

        /// <summary>
        /// sendClose = 남은 프레임과 닫기 프레임을 보낸 뒤 닫는다 (거절 메시지가 전달되도록). 소켓을 닫는 일은 보내기 스레드가 한다
        /// → 게임 루프는 여기서 막히지 않는다.
        /// </summary>
        void Close(Conn c, bool sendClose)
        {
            bool wasOpen = c.Open;
            c.Open = false;
            if (sendClose && wasOpen && !c.Closing)
            {
                // 대기열 한도 검사 없이 바로 넣는다 (한도에 걸려 안쪽에서 또 Close가 불리면 끊김 알림이 사라진다)
                byte[] closeFrame = BuildFrame(0x8, Array.Empty<byte>());
                Interlocked.Add(ref c.QueuedBytes, closeFrame.Length);
                c.Outbox.Enqueue(new Frame { Bytes = closeFrame });
            }
            c.Closing = true;
            c.Wake.Set();
            // 보내기 스레드가 없으면(입장 인사 전) 바로, 갑작스러운 끊김이면 기다릴 것 없이 바로 닫는다
            if (c.Writer == null || !sendClose)
            {
                try { c.Client.Close(); } catch (Exception) { }
            }
            if (_conns.TryRemove(c.Id, out _) && wasOpen)
            {
                _events.Enqueue(new Event { Kind = EventKind.Disconnected, PeerId = c.Id });
            }
        }

        void Enqueue(Conn c, byte[] frame, bool droppable)
        {
            int queued = Interlocked.Add(ref c.QueuedBytes, frame.Length);
            if (queued > MaxQueuedBytes)
            {
                // 받는 속도가 보내는 속도를 계속 못 따라옴: 이 연결만 끊는다 (클라이언트가 재접속해 자리를 이어받는다)
                Interlocked.Add(ref c.QueuedBytes, -frame.Length);
                Interlocked.Increment(ref SlowDisconnects);
                Close(c, false);
                return;
            }
            c.Outbox.Enqueue(new Frame { Bytes = frame, Droppable = droppable });
            c.Wake.Set();
        }

        /// <summary>연결마다 하나: 대기열의 프레임을 순서대로 소켓에 쓴다</summary>
        void WriteLoop(Conn c)
        {
            try
            {
                while (true)
                {
                    while (c.Outbox.TryDequeue(out Frame f))
                    {
                        int left = Interlocked.Add(ref c.QueuedBytes, -f.Bytes.Length);
                        // 뒤에 더 새 프레임이 잔뜩 밀려 있으면 오래된 스냅샷은 보내 봐야 소용없다
                        if (f.Droppable && left > SkipDroppableAboveBytes)
                        {
                            c.SkippedFrames++;
                            Interlocked.Increment(ref SkippedFrames);
                            continue;
                        }
                        c.Stream.Write(f.Bytes, 0, f.Bytes.Length);
                    }
                    // 닫는 중이어도 대기열이 빌 때까지는 보낸다 (닫기 직전에 넣은 닫기 프레임을 놓치지 않게)
                    if (c.Closing || !_running)
                    {
                        if (c.Outbox.IsEmpty) break;
                        continue;
                    }
                    c.Wake.WaitOne(500);
                }
            }
            catch (Exception)
            {
                // 쓰기 실패·시간 초과: 아래에서 정리
            }
            try { c.Client.Close(); } catch (Exception) { }
            if (!c.Closing) Close(c, false);
        }

        static byte[] BuildFrame(int op, byte[] data)
        {
            int len = data.Length;
            int headerLen = len < 126 ? 2 : len <= 0xFFFF ? 4 : 10;
            var frame = new byte[headerLen + len];
            frame[0] = (byte)(0x80 | op);
            if (len < 126)
            {
                frame[1] = (byte)len;
            }
            else if (len <= 0xFFFF)
            {
                frame[1] = 126;
                frame[2] = (byte)(len >> 8);
                frame[3] = (byte)len;
            }
            else
            {
                frame[1] = 127;
                for (int i = 0; i < 8; i++) frame[2 + i] = (byte)((long)len >> (56 - 8 * i));
            }
            Buffer.BlockCopy(data, 0, frame, headerLen, len);
            return frame;
        }

        static bool Handshake(Stream s)
        {
            // 요청 헤더를 빈 줄까지 읽는다 (최대 8KB)
            var buf = new List<byte>(1024);
            var one = new byte[1];
            while (buf.Count < 8192)
            {
                if (s.Read(one, 0, 1) != 1) return false;
                buf.Add(one[0]);
                int n = buf.Count;
                if (n >= 4 && buf[n - 4] == '\r' && buf[n - 3] == '\n' && buf[n - 2] == '\r' && buf[n - 1] == '\n') break;
            }
            string request = Encoding.ASCII.GetString(buf.ToArray());
            string key = null;
            foreach (string line in request.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = line.IndexOf(':');
                if (colon > 0 && line.Substring(0, colon).Trim().Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
                {
                    key = line.Substring(colon + 1).Trim();
                }
            }
            if (!request.StartsWith("GET ", StringComparison.Ordinal) || string.IsNullOrEmpty(key)) return false;
            string accept;
            using (SHA1 sha = SHA1.Create())
            {
                accept = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + Guid)));
            }
            string response = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                              "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
            byte[] resp = Encoding.ASCII.GetBytes(response);
            s.Write(resp, 0, resp.Length);
            return true;
        }

        static void ReadExact(Stream s, byte[] buf, int offset, int count)
        {
            while (count > 0)
            {
                int n = s.Read(buf, offset, count);
                if (n <= 0) throw new EndOfStreamException();
                offset += n;
                count -= n;
            }
        }
    }
}
