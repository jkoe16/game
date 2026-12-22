using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NUnit.Framework;
using PartyWorld.Net;

namespace PartyWorld.Tests
{
    /// <summary>
    /// 느린 연결 하나가 서버를 멈추지 않는지: 받기만 하고 읽지 않는 클라이언트에게 계속 보내도
    /// 보내기 호출은 곧바로 돌아오고(게임 루프가 막히지 않음), 대기열이 넘치면 그 연결만 끊긴다.
    /// </summary>
    public class WsServerTests
    {
        static TcpClient ConnectRaw(int port)
        {
            var tcp = new TcpClient(AddressFamily.InterNetwork) { ReceiveBufferSize = 4096 }; // IPv6 가 꺼진 컴퓨터에서도
            tcp.Connect("127.0.0.1", port);
            string req = "GET / HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                         "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n";
            byte[] b = Encoding.ASCII.GetBytes(req);
            tcp.GetStream().Write(b, 0, b.Length);
            return tcp;
        }

        static int WaitConnected(WsServer s, int ms = 3000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                while (s.Poll(out WsServer.Event e))
                {
                    if (e.Kind == WsServer.EventKind.Connected) return e.PeerId;
                }
                Thread.Sleep(5);
            }
            return -1;
        }

        [Test]
        public void SlowClientDoesNotBlockSenderAndGetsDropped()
        {
            var server = new WsServer();
            server.Start(0);
            TcpClient slow = ConnectRaw(server.Port);
            try
            {
                int peer = WaitConnected(server);
                Assert.Greater(peer, 0, "접속됨");
                var chunk = new byte[16 * 1024];
                var sw = Stopwatch.StartNew();
                long worst = 0;
                bool dropped = false;
                for (int i = 0; i < 2000 && !dropped; i++) // 최대 32MB: 운영체제 버퍼가 커도 대기열 한도(1MB)를 넘긴다
                {
                    long t0 = sw.ElapsedMilliseconds;
                    server.SendBinary(peer, chunk); // 읽지 않는 상대: 예전에는 여기서 소켓 쓰기가 막혔다
                    worst = System.Math.Max(worst, sw.ElapsedMilliseconds - t0);
                    while (server.Poll(out WsServer.Event e))
                    {
                        if (e.Kind == WsServer.EventKind.Disconnected && e.PeerId == peer) dropped = true;
                    }
                }
                Assert.Less(worst, 50, "보내기 호출은 막히지 않는다");
                Assert.IsTrue(dropped || !server.IsOpen(peer), "대기열이 넘치면 느린 연결은 끊긴다");
                Assert.GreaterOrEqual(server.SlowDisconnects, 1);
            }
            finally
            {
                slow.Close();
                server.Dispose();
            }
        }

        [Test]
        public void SharedFrameReachesEveryClient()
        {
            var server = new WsServer();
            server.Start(0);
            TcpClient a = ConnectRaw(server.Port), b = ConnectRaw(server.Port);
            try
            {
                int pa = WaitConnected(server), pb = WaitConnected(server);
                Assert.Greater(pa, 0);
                Assert.Greater(pb, 0);
                byte[] frame = WsServer.TextFrame("hello-all");
                server.SendFrame(pa, frame, false);
                server.SendFrame(pb, frame, false);
                foreach (TcpClient c in new[] { a, b })
                {
                    c.ReceiveTimeout = 3000;
                    var buf = new byte[4096];
                    var got = new StringBuilder();
                    var sw = Stopwatch.StartNew();
                    while (!got.ToString().Contains("hello-all") && sw.ElapsedMilliseconds < 3000)
                    {
                        int n = c.GetStream().Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        got.Append(Encoding.ASCII.GetString(buf, 0, n));
                    }
                    StringAssert.Contains("hello-all", got.ToString(), "같은 프레임을 두 연결 모두 받는다");
                }
            }
            finally
            {
                a.Close();
                b.Close();
                server.Dispose();
            }
        }
    }
}
