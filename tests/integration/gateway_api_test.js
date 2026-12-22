#!/usr/bin/env node
// 게이트웨이 방 조회·빠른 매칭 API 테스트 (Godot 불필요, Node.js 18+)
// 실행: node tests/integration/gateway_api_test.js
"use strict";
const http = require("http");
const net = require("net");
const path = require("path");
const { spawn } = require("child_process");

const ROOT = path.resolve(__dirname, "../..");
const PORT = 18090;
let pass = 0, fail = 0;
function check(cond, label, detail = "") {
  if (cond) { pass++; console.log("  PASS  " + label); }
  else { fail++; console.log("  FAIL  " + label + (detail ? "  -- " + detail : "")); }
}

function get(p) {
  return new Promise((resolve, reject) => {
    http.get({ host: "127.0.0.1", port: PORT, path: p }, (res) => {
      let body = "";
      res.on("data", (d) => (body += d));
      res.on("end", () => {
        try { resolve({ status: res.statusCode, cors: res.headers["access-control-allow-origin"], json: JSON.parse(body) }); }
        catch (e) { resolve({ status: res.statusCode, json: null }); }
      });
    }).on("error", reject);
  });
}

/** WebSocket 업그레이드 요청만 보내고 연결을 붙잡아 둔다 (게이트웨이가 사람 1명으로 셈) */
function hold(p) {
  return new Promise((resolve) => {
    const s = net.connect(PORT, "127.0.0.1", () => {
      s.write(`GET ${p} HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n` +
        `Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n`);
      setTimeout(() => resolve(s), 50);
    });
    s.on("error", () => {});
  });
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** 업그레이드 요청을 보내고 게이트웨이가 바로 돌려준 첫 줄 (받아들였으면 짧은 시간 안에 아무 답이 없다 → "") */
function upgradeAnswer(p) {
  return new Promise((resolve) => {
    let got = "";
    const s = net.connect(PORT, "127.0.0.1", () => {
      s.write(`GET ${p} HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n` +
        `Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n`);
    });
    s.on("data", (d) => (got += d));
    s.on("error", () => {});
    setTimeout(() => { s.destroy(); resolve(got.split("\r\n")[0]); }, 300);
  });
}

async function main() {
  const gw = spawn(process.execPath, [path.join(ROOT, "server/cloud/gateway.js")], {
    env: { ...process.env, PORT: String(PORT), PORT_BASE: "28000", GODOT_BIN: path.join(__dirname, "fake_godot.js"),
      GAME_DIR: ROOT, LOBBY_MAX: "3", MAX_SERVERS: "3", MAX_PUBLIC_LOBBIES: "3", IDLE_SEC: "30" },
    stdio: ["ignore", "pipe", "pipe"],
  });
  let log = "";
  gw.stdout.on("data", (d) => (log += d));
  gw.stderr.on("data", (d) => (log += d));
  for (let i = 0; i < 50 && !log.includes("GATEWAY_READY"); i++) await sleep(100);
  const socks = [];
  try {
    let r = await get("/api/room/ABCD");
    check(r.status === 200 && r.json.ok && r.json.exists === false && r.json.can_create === true, "unknown room → exists:false, can_create", JSON.stringify(r.json));
    check(r.cors === "*", "API allows browser (CORS)");
    r = await get("/api/room/x!");
    check(r.status === 400 && r.json.error === "bad_code", "invalid code → 400 bad_code", JSON.stringify(r.json));

    socks.push(await hold("/r/ABCD"));
    await sleep(300);
    r = await get("/api/room/abcd");
    check(r.json.exists === true && r.json.players === 1 && r.json.full === false, "room appears once someone joins (case-insensitive)", JSON.stringify(r.json));

    r = await get("/api/quickmatch");
    check(r.json.path === "/" && r.json.max_players === 3, "quick match → main public plaza first", JSON.stringify(r.json));
    for (let i = 0; i < 3; i++) socks.push(await hold("/"));
    await sleep(300);
    r = await get("/api/quickmatch");
    check(r.json.path === "/p/2" && r.json.players === 0, "public plaza full → quick match opens plaza 2", JSON.stringify(r.json));
    socks.push(await hold("/p/2"));
    await sleep(300);
    r = await get("/api/quickmatch");
    check(r.json.path === "/p/2" && r.json.players === 1, "next player joins plaza 2 (fills before opening more)", JSON.stringify(r.json));
    check(/\[public2\/lobby\] starting/.test(log), "plaza 2 runs its own server");

    // 서버 3개(ABCD, 공개1, 공개2) 모두 사람이 있음 → 새 방을 만들 자리 없음
    r = await get("/api/room/NEWR");
    check(r.json.exists === false && r.json.can_create === false, "no free server slot → can_create:false", JSON.stringify(r.json));
    r = await get("/api/room/ABCD");
    check(r.json.can_create === true, "existing room can still be joined when slots are full", JSON.stringify(r.json));

    r = await get("/healthz");
    check(r.json.ok && r.json.servers.some((s) => s.room === "public2"), "healthz lists plaza 2", JSON.stringify(r.json.servers));

    // ---- 쇼: 모두 나가서 서버가 비면 (빈 서버는 새 서버에 자리를 내준다)
    socks.splice(0).forEach((s) => s.destroy());
    await sleep(300);
    r = await get("/healthz");
    check(r.json.servers.every((s) => s.players === 0), "players leaving are released at once (empty servers can stop)", JSON.stringify(r.json.servers));
    socks.push(await hold("/show_race"));
    await sleep(300);
    check(/\[public\/show_race\] ARGS .*--lobby=\/lobby.*--show-next=\/s\/\{code\}\/\{next\}/.test(log),
      "public show round 1 → winners go to a new show room, losers to the public plaza");
    socks.push(await hold("/s/ab3cd/show_color"));
    await sleep(300);
    check(/\[showAB3CD\/show_color\] ARGS .*--mode=show_color.*--lobby=\/lobby.*--show-next=\/s\/AB3CD\/\{next\}/.test(log),
      "show room round 2 → next round in the same show room, losers to the public plaza");
    socks.push(await hold("/r/ABCD/show_final_color"));
    await sleep(300);
    check(/\[ABCD\/show_final_color\] ARGS .*--lobby=\/r\/ABCD\/lobby.*--show-next=none/.test(log),
      "friend room final → everyone back to the friend room plaza");
    check(/404/.test(await upgradeAnswer("/s/AB3CD/show_race")), "show rooms have no round 1");
    check(/404/.test(await upgradeAnswer("/s/AB3CD/lobby")), "show rooms have no plaza");
    check(/404/.test(await upgradeAnswer("/s/AB3CD/team_ball")), "show rooms have no plain minigames");
    socks.splice(0).forEach((s) => s.destroy());
    await sleep(300);
    socks.push(await hold("/team_ball"));
    await sleep(300);
    check(/\[public\/team_ball\] ARGS .*--mode=team_ball/.test(log), "new minigame (team ball) runs on its own public server");
  } finally {
    socks.forEach((s) => s.destroy());
    gw.kill("SIGTERM");
  }
  // Render 무료(512MB)에 맞춘 기본값: Unity 서버는 하나가 약 100MB 라 4개까지
  const unity = spawn(process.execPath, [path.join(ROOT, "server/cloud/gateway.js")], {
    env: { ...process.env, PORT: String(PORT + 1), MAX_SERVERS: "", UNITY_SERVER_BIN: path.join(__dirname, "fake_godot.js") },
    stdio: ["ignore", "pipe", "inherit"],
  });
  let ready = "";
  unity.stdout.on("data", (d) => (ready += d));
  for (let i = 0; i < 50 && !ready.includes("GATEWAY_READY"); i++) await sleep(100);
  unity.kill("SIGTERM");
  check(/max_servers=4 /.test(ready), "Unity servers default to 4 at once", ready);
  console.log(`GATEWAY_API_RESULT passed=${pass} failed=${fail}`);
  if (fail) { console.log(log.split("\n").slice(-30).join("\n")); process.exit(1); }
}
main().catch((e) => { console.error(e); process.exit(1); });
