// Unity WebGL 빌드를 같은 와이파이의 휴대폰에서 열어 보기 위한 작은 웹 서버.
// 사용: node unity/Tools/serve-webgl.mjs [포트]   (기본 8080, 폴더는 unity/Builds/WebGL)
// 압축 파일(.gz, .unityweb)은 Content-Encoding: gzip 으로 보내서 브라우저가 바로 푼다.
import { createServer } from "node:http";
import { createReadStream, statSync } from "node:fs";
import { networkInterfaces } from "node:os";
import { extname, join, normalize, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const root = resolve(fileURLToPath(new URL("../Builds/WebGL", import.meta.url)));
const port = Number(process.argv[2] || 8080);

const types = {
  ".html": "text/html; charset=utf-8",
  ".js": "application/javascript",
  ".wasm": "application/wasm",
  ".data": "application/octet-stream",
  ".json": "application/json",
  ".css": "text/css",
  ".png": "image/png",
  ".ico": "image/x-icon",
};

createServer((req, res) => {
  let path = decodeURIComponent(new URL(req.url, "http://x").pathname);
  if (path.endsWith("/")) path += "index.html";
  const file = normalize(join(root, path));
  if (file !== root && !file.startsWith(root + sep)) {
    res.writeHead(403).end();
    return;
  }
  let st;
  try {
    st = statSync(file);
  } catch {
    res.writeHead(404).end("not found");
    return;
  }
  if (!st.isFile()) {
    res.writeHead(404).end("not found");
    return;
  }
  const headers = { "Content-Length": st.size, "Cache-Control": "no-cache" };
  let ext = extname(file);
  // .gz, 그리고 압축 풀기 대비책을 켠 빌드의 .unityweb 은 gzip 으로 압축된 파일
  if (ext === ".gz" || ext === ".unityweb") {
    headers["Content-Encoding"] = "gzip";
    ext = extname(file.slice(0, -ext.length));
  }
  headers["Content-Type"] = types[ext] || "application/octet-stream";
  res.writeHead(200, headers);
  createReadStream(file).pipe(res);
}).listen(port, "0.0.0.0", () => {
  console.log(`serving ${root}`);
  for (const list of Object.values(networkInterfaces())) {
    for (const a of list || []) {
      if (a.family === "IPv4" && !a.internal) console.log(`  http://${a.address}:${port}/`);
    }
  }
});
