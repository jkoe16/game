# 3D PARTY WORLD 온라인 서버 — Unity 판 (게이트웨이 + Unity 전용 서버)
#
# Unity 서버 실행 파일은 저장소에 넣지 않는다 (약 100MB, unity/Builds 는 .gitignore).
# 대신 Linux 서버 빌드를 tar.gz 로 묶어 GitHub Release 에 올리고, 이미지를 만들 때 내려받는다.
#   1. Unity 메뉴 PartyWorld → Build Linux Server  (unity/Builds/LinuxServer)
#   2. tar -czf party-server-linux.tar.gz -C unity/Builds/LinuxServer --exclude='*_BackUpThisFolder_ButDontShipItWithYourGame' .
#   3. GitHub Release 에 올리고 그 다운로드 주소를 SERVER_TARBALL_URL 로 준다
#
# 빌드:  docker build -f unity/Dockerfile --build-arg SERVER_TARBALL_URL=<주소> -t party-server-unity .
# 실행:  docker run -p 8080:8080 party-server-unity      → ws://localhost:8080/
FROM node:22-bookworm-slim

# 기본값은 시험판 Release. Render 환경변수 SERVER_TARBALL_URL 이 있으면 그것을 쓴다
ARG SERVER_TARBALL_URL=https://github.com/jkoe16/game/releases/download/unity-server-911498d/party-server-linux.tar.gz
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl \
 && url="$(printf '%s' "$SERVER_TARBALL_URL" | tr -d ' "\r\n')" \
 && echo "서버 묶음 내려받기: $url" \
 && curl -fSL --retry 20 --retry-delay 15 --retry-all-errors -o /tmp/server.tgz "$url" \
 && mkdir -p /server && tar -xzf /tmp/server.tgz -C /server --no-same-owner \
 && test -f /server/PartyWorldServer.x86_64 && chmod +x /server/PartyWorldServer.x86_64 \
 && rm /tmp/server.tgz \
 && apt-get purge -y curl && apt-get autoremove -y && rm -rf /var/lib/apt/lists/*

WORKDIR /game
COPY server/cloud/gateway.js server/cloud/gateway.js

ENV PORT=8080 UNITY_SERVER_BIN=/server/PartyWorldServer.x86_64
EXPOSE 8080
CMD ["node", "server/cloud/gateway.js"]
