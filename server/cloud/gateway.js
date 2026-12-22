#!/usr/bin/env node
// 3D PARTY WORLD 클라우드 게이트웨이 (의존성 없음, Node.js 18+)
//
// 한 개의 공개 포트(PORT, 기본 8080)로 WebSocket 접속을 받아 경로별로 내부 Godot 서버에 넘긴다.
//   wss://주소/                  → 공개 광장 (로비)
//   wss://주소/obstacle_race     → 공개 미니게임 (survival, racing, coop, party, color_floor, memory_tiles, ribbon_tag, team_ball 도 같음)
//   wss://주소/r/K7QP            → 방 K7QP 전용 광장
//   wss://주소/r/K7QP/racing     → 방 K7QP 전용 미니게임
//   wss://주소/p/2               → 공개 광장 2번 (빠른 매칭이 1번 광장이 꽉 차면 안내, /p/2/racing 도 같음)
//   wss://주소/show_race         → 쇼 1라운드 (공개). 통과한 사람은 /s/코드/show_color … (라운드마다 무작위) 로 그 쇼만의 서버에 간다
//   wss://주소/s/AB3CD/show_final → 쇼 방 AB3CD 의 결승 (2라운드부터만 있음, 탈락하면 공개 광장)
// HTTP API (메뉴가 접속 전에 사용, CORS 허용)
//   GET /api/room/K7QP   → { ok, code, exists, players, max_players, full, can_create }
//   GET /api/quickmatch  → { ok, path, players, max_players }  자리가 남은 공개 광장 경로 ("/" 또는 "/p/2" ...)
// 서버(방 × 모드)는 누가 접속할 때 켜지고, IDLE_SEC 동안 아무도 없으면 꺼진다 (무료 호스팅의 작은 메모리용).
// TLS(wss)는 호스팅 서비스(Render, Fly.io 등)가 앞단에서 처리한다.
//
// 환경 변수
//   PORT        공개 포트 (기본 8080)
//   GODOT_BIN   Godot 실행 파일 (Godot 판)
//   UNITY_SERVER_BIN Unity 판 서버 실행 파일 (예: PartyWorldServer.x86_64). 있으면 GODOT_BIN 대신 이것을 켠다
//   GAME_DIR    프로젝트 폴더 (기본 .)
//   AUTH_MODE   firebase | dev (기본: config/firebase.cfg 있으면 firebase)
//   MAX_SERVERS 동시에 켤 수 있는 게임 서버 수. 기본: Unity 판 4 (경기 중 하나에 약 100MB → Render 무료 512MB 안), Godot 판 8 (하나 약 50MB)
//   IDLE_SEC    빈 서버를 끄기까지 기다리는 시간 (기본 60)
//   PORT_BASE   내부 포트 시작 번호 (기본 20000)
//   MINIGAME_ARGS 미니게임 서버 추가 인자 (테스트용, 예: "--min-players=1 --round-sec=8")
//   LOBBY_MAX   광장 정원 (기본 24 = mode_registry.gd 의 lobby max_players). 빠른 매칭이 꽉 찼는지 판단할 때 사용
//   MAX_PUBLIC_LOBBIES 공개 광장 최대 개수 (기본 4)
"use strict";
const http = require("http");
const net = require("net");
const { spawn } = require("child_process");

const PORT = parseInt(process.env.PORT || "8080", 10);
const MAX_SERVERS = parseInt(process.env.MAX_SERVERS || (process.env.UNITY_SERVER_BIN ? "4" : "8"), 10);
const IDLE_SEC = parseFloat(process.env.IDLE_SEC || "60");
const PORT_BASE = parseInt(process.env.PORT_BASE || "20000", 10);
const START_TIMEOUT_MS = 30000;
// unity/Assets/Scripts/Modes/ModeRegistry.cs 의 모드 ID와 같아야 한다
// 쇼 단계 (ShowPlan.cs 와 같아야 한다): 모드 ID → 라운드 번호. 통과한 사람은 다음 라운드의 무작위 단계로, 탈락하면 광장으로
const SHOW_ROUNDS = 5;
const SHOW_STAGES = {
  show_race: 0, show_racing: 0, show_party: 0,
  show_ribbon: 1, show_hill: 1, show_meteor: 1,
  show_survival: 2, show_color: 2, show_jump: 2, show_hex: 2,
  show_memory: 3, show_ball: 3, show_bomb: 3,
  show_final: 4, show_final_color: 4, show_final_jump: 4, show_final_meteor: 4, show_final_hex: 4,
};
const MINIGAMES = ["obstacle_race", "survival", "racing", "coop", "party", "color_floor", "memory_tiles", "ribbon_tag", "team_ball", "jump_club", "hill", "meteor", "hex_fall", "bomb_tag", "trap_race"];
const MODES = ["lobby", ...MINIGAMES, ...Object.keys(SHOW_STAGES)];
const ROOM_RE = /^[A-Z0-9]{4,8}$/;
const LOBBY_MAX = parseInt(process.env.LOBBY_MAX || "24", 10);
const MAX_PUBLIC_LOBBIES = Math.max(1, parseInt(process.env.MAX_PUBLIC_LOBBIES || "4", 10));

// room 키: "" = 공개 광장 1, "#2" = 공개 광장 2, "K7QP" = 친구 방, "~AB3CD" = 공개 쇼 한 판 (2라운드부터 그 쇼만의 서버)
function roomPrefix(room) {
  if (!room) return "";
  if (room[0] === "#") return `/p/${room.slice(1)}`;
  if (room[0] === "~") return `/s/${room.slice(1)}`;
  return `/r/${room}`;
}

function roomTag(room) {
  return !room ? "public" : room[0] === "#" ? `public${room.slice(1)}` : room[0] === "~" ? `show${room.slice(1)}` : room;
}

/**
 * 쇼 단계 서버가 통과자를 보낼 다음 단계 경로 틀. "{next}" 는 서버가 다음 라운드에서 무작위로 고른 단계 ID 로 채운다.
 * 공개 1라운드는 쇼마다 새 방("{code}"도 서버가 채움)으로, 친구 방·쇼 방은 같은 방의 다음 단계로. 결승이면 "none".
 */
function showNextRoute(room, mode) {
  if (SHOW_STAGES[mode] >= SHOW_ROUNDS - 1) return "none";
  if (!room || room[0] === "#") return "/s/{code}/{next}";
  return `${roomPrefix(room)}/{next}`;
}

/** 경로 → { room, mode } 또는 null.  room "" = 공개 */
function parsePath(url) {
  const parts = (url || "/").split("?")[0].split("/").filter(Boolean);
  let room = "";
  if (parts[0] === "r") {
    if (!parts[1]) return null;
    room = parts[1].toUpperCase();
    if (!ROOM_RE.test(room)) return null;
    parts.splice(0, 2);
  } else if (parts[0] === "s") {
    // 쇼 방: 2라운드부터의 쇼 단계만 (광장·일반 미니게임은 없음)
    const code = (parts[1] || "").toUpperCase();
    if (!ROOM_RE.test(code) || parts.length !== 3 || !(SHOW_STAGES[parts[2]] >= 1)) return null;
    room = `~${code}`;
    parts.splice(0, 2);
  } else if (parts[0] === "p") {
    const n = parseInt(parts[1], 10);
    if (!/^[0-9]+$/.test(parts[1] || "") || n < 2 || n > MAX_PUBLIC_LOBBIES) return null;
    room = `#${n}`;
    parts.splice(0, 2);
  }
  if (parts.length > 1) return null;
  const mode = parts[0] || "lobby";
  return MODES.includes(mode) ? { room, mode } : null;
}

// ------------------------------------------------------------ Godot 서버 관리 (필요할 때 켜고 비면 끔)
const servers = new Map(); // key "ROOM/mode" → { room, mode, port, child, ready: Promise, conns, idleTimer, started }
let stopping = false;

function allocPort() {
  const used = new Set([...servers.values()].map((s) => s.port));
  for (let p = PORT_BASE; p < PORT_BASE + 1000; p++) if (!used.has(p)) return p;
  return -1;
}

function waitForPort(port, child) {
  return new Promise((resolve, reject) => {
    const t0 = Date.now();
    const tryOnce = () => {
      if (child.exitCode !== null) return reject(new Error("server exited during start"));
      const s = net.connect(port, "127.0.0.1", () => { s.destroy(); resolve(); });
      s.on("error", () => {
        s.destroy();
        if (Date.now() - t0 > START_TIMEOUT_MS) reject(new Error("start timeout"));
        else setTimeout(tryOnce, 150);
      });
    };
    tryOnce();
  });
}

const UNITY = !!process.env.UNITY_SERVER_BIN;
const SERVER_BIN = process.env.UNITY_SERVER_BIN || process.env.GODOT_BIN;

function startServer(room, mode) {
  const key = `${room}/${mode}`;
  const port = allocPort();
  const prefix = roomPrefix(room);
  // Unity 서버는 -logFile - 로 로그를 표준 출력에 낸다 (인자 이름은 Godot 판과 같음)
  const args = UNITY
    ? ["-batchmode", "-nographics", "-logFile", "-", "--server", `--mode=${mode}`, `--port=${port}`]
    : ["--headless", "--path", process.env.GAME_DIR || ".", "--", "--server", "--transport=ws", `--mode=${mode}`, `--port=${port}`];
  if (mode === "lobby") args.push("--routes=gateway", `--route-prefix=${prefix}`);
  // 쇼 방에는 광장이 없다 → 탈락하면 공개 광장으로
  else args.push(`--lobby=${room[0] === "~" ? "" : prefix}/lobby`);
  if (mode in SHOW_STAGES) args.push(`--show-next=${showNextRoute(room, mode)}`);
  if (process.env.AUTH_MODE) args.push(`--auth=${process.env.AUTH_MODE}`);
  if (mode !== "lobby" && process.env.MINIGAME_ARGS) args.push(...process.env.MINIGAME_ARGS.split(/\s+/).filter(Boolean));
  // .js (테스트용 가짜 서버)는 Node로 실행한다 (Windows는 .js 파일을 바로 실행하지 못한다)
  const child = SERVER_BIN.endsWith(".js")
    ? spawn(process.execPath, [SERVER_BIN, ...args], { stdio: ["ignore", "pipe", "pipe"] })
    : spawn(SERVER_BIN, args, { stdio: ["ignore", "pipe", "pipe"] });
  const entry = { room, mode, port, child, conns: 0, idleTimer: null, started: new Date().toISOString() };
  servers.set(key, entry);
  const tag = `[${roomTag(room)}/${mode}] `;
  const log = (d) => d.toString().split(/\r?\n/).filter(Boolean).forEach((l) => console.log(tag + l));
  child.stdout.on("data", log);
  child.stderr.on("data", log);
  child.on("exit", (code) => {
    if (servers.get(key) === entry) servers.delete(key);
    if (!stopping) console.log(`${tag}stopped (${code})`);
  });
  console.log(`${tag}starting on port ${port} (${servers.size}/${MAX_SERVERS})`);
  entry.ready = waitForPort(port, child);
  entry.ready.catch((e) => {
    console.log(`${tag}${e.message}`);
    child.kill("SIGKILL");
  });
  return entry;
}

/** 빈 서버를 잠시 기다렸다가 끈다. 다른 서버가 필요해서 자리가 없으면 오래 빈 서버부터 끈다 */
function scheduleIdle(entry) {
  clearTimeout(entry.idleTimer);
  entry.idleSince = Date.now();
  entry.idleTimer = setTimeout(() => {
    if (entry.conns === 0) {
      console.log(`[${roomTag(entry.room)}/${entry.mode}] idle ${IDLE_SEC}s → stop`);
      entry.child.kill("SIGTERM");
    }
  }, IDLE_SEC * 1000);
}

function freeIdleSlot() {
  const idle = [...servers.values()].filter((s) => s.conns === 0).sort((a, b) => (a.idleSince || 0) - (b.idleSince || 0));
  if (!idle.length) return false;
  const s = idle[0];
  clearTimeout(s.idleTimer);
  servers.delete(`${s.room}/${s.mode}`);
  s.child.kill("SIGTERM");
  return true;
}

/** 새 서버를 켤 자리가 있는지 (빈 서버를 끄면 생기는 자리 포함) */
function hasSlot() {
  return servers.size < MAX_SERVERS || [...servers.values()].some((s) => s.conns === 0);
}

/** 방 상태: 그 방의 서버(광장·미니게임)가 하나라도 켜져 있으면 있는 방 */
function roomInfo(room) {
  let exists = false, players = 0, lobbyPlayers = 0;
  for (const s of servers.values()) {
    if (s.room !== room) continue;
    exists = true;
    players += s.conns;
    if (s.mode === "lobby") lobbyPlayers = s.conns;
  }
  return { exists, players, lobbyPlayers, full: lobbyPlayers >= LOBBY_MAX };
}

/** 빠른 매칭: 자리가 남은 공개 광장 중 번호가 가장 작은 곳 (사람이 모이도록). 모두 꽉 차면 사람이 가장 적은 곳 */
function quickMatch() {
  let best = null;
  for (let n = 1; n <= MAX_PUBLIC_LOBBIES; n++) {
    const room = n === 1 ? "" : `#${n}`;
    const lobby = servers.get(`${room}/lobby`);
    const players = lobby ? lobby.conns : 0;
    if (players < LOBBY_MAX && (lobby || n === 1 || hasSlot())) return { room, players };
    if (lobby && (!best || players < best.players)) best = { room, players };
  }
  return best || { room: "", players: 0 };
}

function getServer(room, mode) {
  const key = `${room}/${mode}`;
  const existing = servers.get(key);
  if (existing) return existing;
  if (servers.size >= MAX_SERVERS && !freeIdleSlot()) return null;
  const e = startServer(room, mode);
  scheduleIdle(e); // 아무도 안 붙으면 결국 꺼지도록
  return e;
}

// ------------------------------------------------------------ HTTP + WebSocket 프록시
function sendJson(res, code, obj) {
  res.writeHead(code, { "content-type": "application/json", "access-control-allow-origin": "*", "cache-control": "no-store" });
  res.end(JSON.stringify(obj));
}

const server = http.createServer((req, res) => {
  const path = (req.url || "/").split("?")[0];
  const roomMatch = path.match(/^\/api\/room\/([^/]+)$/);
  if (roomMatch) {
    const code = decodeURIComponent(roomMatch[1]).toUpperCase();
    if (!ROOM_RE.test(code)) return sendJson(res, 400, { ok: false, error: "bad_code" });
    const info = roomInfo(code);
    return sendJson(res, 200, { ok: true, code, exists: info.exists, players: info.players, max_players: LOBBY_MAX,
      full: info.full, can_create: info.exists || hasSlot() });
  }
  if (path === "/api/quickmatch") {
    const m = quickMatch();
    return sendJson(res, 200, { ok: true, path: roomPrefix(m.room) || "/", players: m.players, max_players: LOBBY_MAX });
  }
  if (path === "/healthz" || path === "/") {
    const list = [...servers.values()].map((s) => ({ room: s.room ? s.room.replace("#", "public") : "public", mode: s.mode, players: s.conns, started: s.started }));
    res.writeHead(200, { "content-type": "application/json", "access-control-allow-origin": "*" });
    const version = (process.env.RENDER_GIT_COMMIT || process.env.GIT_COMMIT || "dev").slice(0, 7);
    res.end(JSON.stringify({ ok: true, game: "3D PARTY WORLD", version, servers: list, max_servers: MAX_SERVERS }));
    return;
  }
  res.writeHead(404);
  res.end("not found");
});

server.on("upgrade", async (req, client, head) => {
  client.on("error", () => client.destroy());
  const r = parsePath(req.url);
  if (!r || !SERVER_BIN) {
    client.end("HTTP/1.1 404 Not Found\r\n\r\n");
    return;
  }
  const entry = getServer(r.room, r.mode);
  if (!entry) {
    client.end("HTTP/1.1 503 Service Unavailable\r\nRetry-After: 10\r\n\r\n");
    return;
  }
  // 서버가 켜지는 동안(수 초) 연결을 붙잡아 둔다
  entry.conns++;
  clearTimeout(entry.idleTimer);
  let counted = true;
  const release = () => {
    if (!counted) return;
    counted = false;
    entry.conns--;
    if (entry.conns === 0 && servers.get(`${r.room}/${r.mode}`) === entry) scheduleIdle(entry);
  };
  client.on("close", release);
  try {
    await entry.ready;
  } catch {
    release();
    if (!client.destroyed) client.end("HTTP/1.1 503 Service Unavailable\r\n\r\n");
    return;
  }
  if (client.destroyed) return release();
  const upstream = net.connect(entry.port, "127.0.0.1", () => {
    // 원래 요청을 경로만 "/"로 바꿔 그대로 전달 (Godot WebSocket 서버는 경로를 보지 않음)
    let raw = `GET / HTTP/1.1\r\n`;
    for (let i = 0; i < req.rawHeaders.length; i += 2) raw += `${req.rawHeaders[i]}: ${req.rawHeaders[i + 1]}\r\n`;
    upstream.write(raw + "\r\n");
    if (head && head.length) upstream.write(head);
    upstream.pipe(client);
    client.pipe(upstream);
  });
  upstream.setNoDelay(true);
  client.setNoDelay(true);
  const close = () => { upstream.destroy(); client.destroy(); release(); };
  upstream.on("error", () => {
    if (!client.destroyed) client.end("HTTP/1.1 503 Service Unavailable\r\n\r\n");
    close();
  });
  upstream.on("close", close);
  client.on("close", close);
  // 한쪽이 연결을 끝내면(FIN) 바로 양쪽을 정리한다. WebSocket 은 반쯤 열린 연결을 쓰지 않는다.
  // (기다리면 뒤쪽 서버가 닫아 줄 때까지 접속 인원이 줄지 않아 빈 서버가 꺼지지 않는다)
  upstream.on("end", close);
  client.on("end", close);
});

server.listen(PORT, () => console.log(`GATEWAY_READY port=${PORT} max_servers=${MAX_SERVERS} idle=${IDLE_SEC}s`));
const shutdown = () => {
  stopping = true;
  for (const s of servers.values()) s.child.kill("SIGTERM");
  setTimeout(() => process.exit(0), 300);
};
process.on("SIGTERM", shutdown);
process.on("SIGINT", shutdown);
