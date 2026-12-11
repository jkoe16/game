// 브라우저 WebSocket 다리 (BrowserWsClient). 받은 메시지는 소켓마다 큐에 쌓고, C#이 매 프레임 꺼내 간다.
// 큐 항목 type: 0 텍스트, 1 바이너리, 2 열림, 3 닫힘
mergeInto(LibraryManager.library, {
  $PwWs: { sockets: [] },

  PwWsConnect__deps: ["$PwWs"],
  PwWsConnect: function (urlPtr) {
    var url = UTF8ToString(urlPtr);
    var entry = { ws: null, queue: [] };
    var id = PwWs.sockets.length;
    PwWs.sockets.push(entry);
    try {
      var ws = new WebSocket(url);
      ws.binaryType = "arraybuffer";
      entry.ws = ws;
      ws.onopen = function () { entry.queue.push({ type: 2, data: new Uint8Array(0) }); };
      ws.onmessage = function (ev) {
        if (typeof ev.data === "string") {
          entry.queue.push({ type: 0, data: new TextEncoder().encode(ev.data) });
        } else {
          entry.queue.push({ type: 1, data: new Uint8Array(ev.data) });
        }
      };
      ws.onclose = function () { entry.queue.push({ type: 3, data: new Uint8Array(0) }); };
      ws.onerror = function () { };
    } catch (e) {
      entry.queue.push({ type: 3, data: new Uint8Array(0) });
    }
    return id;
  },

  PwWsState__deps: ["$PwWs"],
  PwWsState: function (id) {
    var e = PwWs.sockets[id];
    return e && e.ws ? e.ws.readyState : 3;
  },

  PwWsPeekType__deps: ["$PwWs"],
  PwWsPeekType: function (id) {
    var e = PwWs.sockets[id];
    return e && e.queue.length > 0 ? e.queue[0].type : -1;
  },

  PwWsPeekSize__deps: ["$PwWs"],
  PwWsPeekSize: function (id) {
    var e = PwWs.sockets[id];
    return e && e.queue.length > 0 ? e.queue[0].data.length : 0;
  },

  PwWsRead__deps: ["$PwWs"],
  PwWsRead: function (id, bufPtr, length) {
    var e = PwWs.sockets[id];
    if (!e || e.queue.length === 0) return;
    var item = e.queue.shift();
    HEAPU8.set(item.data.subarray(0, length), bufPtr);
  },

  PwWsSend__deps: ["$PwWs"],
  PwWsSend: function (id, dataPtr, length, isText) {
    var e = PwWs.sockets[id];
    if (!e || !e.ws || e.ws.readyState !== 1) return;
    var bytes = HEAPU8.slice(dataPtr, dataPtr + length);
    if (isText) {
      e.ws.send(new TextDecoder().decode(bytes));
    } else {
      e.ws.send(bytes.buffer);
    }
  },

  PwWsClose__deps: ["$PwWs"],
  PwWsClose: function (id) {
    var e = PwWs.sockets[id];
    if (e && e.ws) {
      try { e.ws.close(); } catch (err) { }
    }
  },
});
