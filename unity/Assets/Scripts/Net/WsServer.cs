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

        sealed class Conn
        {
            public int Id;
            public TcpClient Client;
            public Stream Stream;
            public readonly object SendLock = new object();
            public volatile bool Open;
        }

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

        public void SendText(int peerId, string text) => Send(peerId, 0x1, Encoding.UTF8.GetBytes(text));

        public void SendBinary(int peerId, byte[] data) => Send(peerId, 0x2, data);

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
                _conns[c.Id] = c;
                _events.Enqueue(new Event { Kind = EventKind.Connected, PeerId = c.Id });

                var message = new MemoryStream();
                int messageOp = 0;
                var header = new byte[14];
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
                    var mask = new byte[4];
                    ReadExact(c.Stream, mask, 0, 4);
                    var payload = new byte[len];
                    ReadExact(c.Stream, payload, 0, (int)len);
                    for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];

                    switch (op)
                    {
                        case 0x8: // close
                            throw new EndOfStreamException();
                        case 0x9: // ping → pong
                            SendFrame(c, 0xA, payload);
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

        void Close(Conn c, bool sendClose)
        {
            bool wasOpen = c.Open;
            if (sendClose && wasOpen)
            {
                try { SendFrame(c, 0x8, Array.Empty<byte>()); } catch (Exception) { }
            }
            c.Open = false;
            try { c.Client.Close(); } catch (Exception) { }
            if (_conns.TryRemove(c.Id, out _) && wasOpen)
            {
                _events.Enqueue(new Event { Kind = EventKind.Disconnected, PeerId = c.Id });
            }
        }

        void Send(int peerId, int op, byte[] data)
        {
            if (!_conns.TryGetValue(peerId, out Conn c) || !c.Open) return;
            try
            {
                SendFrame(c, op, data);
            }
            catch (Exception)
            {
                Close(c, false);
            }
        }

        static void SendFrame(Conn c, int op, byte[] data)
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
            lock (c.SendLock)
            {
                c.Stream.Write(frame, 0, frame.Length);
            }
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
