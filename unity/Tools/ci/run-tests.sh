#!/usr/bin/env bash
# Unity 편집기·라이선스 없이 unity/Assets/Tests 를 돌린다 (GitHub Actions 와 내 리눅스에서 같음).
#   1. unity/Dockerfile 이 배포하는 리눅스 서버 빌드를 내려받는다 (진짜 Unity 플레이어 + 엔진 DLL)
#   2. 지금 저장소의 게임 코드와 시험 코드를 그 DLL 로 컴파일한다 (웹 빌드 전용 코드도 문법 확인)
#   3. 복사본에 새 DLL 을 넣고 화면 없이 켜서 시험을 실행한다
# 편집기 전용 코드(Assets/Editor), 셰이더·씬·그림 변경, 화면 모양은 확인하지 못한다.
#
# 사용:  unity/Tools/ci/run-tests.sh [이름 일부]        예) run-tests.sh TogetherTests
# 환경 변수: CI_WORK 작업 폴더 (기본 /tmp/partyworld-ci) · SHARDS 동시에 돌릴 조각 수 (기본 3)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
work="${CI_WORK:-/tmp/partyworld-ci}"
shards="${SHARDS:-3}"
filter="${1:-}"
mkdir -p "$work"

url="$(sed -n 's/^ARG SERVER_TARBALL_URL=//p' "$here/../../Dockerfile" | tr -d '\r')"
player="$work/player-$(basename "$(dirname "$url")")"
if [ ! -f "$player/PartyWorldServer.x86_64" ]; then
  echo "Unity 플레이어 내려받기: $url"
  curl -fsSL --retry 5 --retry-all-errors -o "$work/server.tgz" "$url"
  mkdir -p "$player.part"
  tar -xzf "$work/server.tgz" -C "$player.part" --no-same-owner
  chmod +x "$player.part/PartyWorldServer.x86_64"
  mv "$player.part" "$player"
fi

build() { dotnet build "$here/$1" -c Release --nologo -v quiet "-clp:ErrorsOnly;NoSummary" -p:CiOut="$work/build" -p:Managed="$player/PartyWorldServer_Data/Managed" "${@:2}"; }
echo "컴파일: 게임 (리눅스)"
build PartyWorld.csproj "-p:PlatformSymbols=UNITY_STANDALONE%3BUNITY_STANDALONE_LINUX"
echo "컴파일: 게임 (웹 전용 코드)"
build PartyWorld.csproj -p:PlatformSymbols=UNITY_WEBGL -p:Variant=.WebGL
echo "컴파일: 시험"
build PartyWorld.Tests.csproj

test_player="$work/test-player"
rm -rf "$test_player" "$work"/result-*.txt
cp -r "$player" "$test_player"
bin="$work/build/bin"
python3 "$here/install-runner.py" "$test_player/PartyWorldServer_Data" "$bin/PartyWorld/PartyWorld.dll" "$bin/PartyWorld.Tests/PartyWorld.Tests.dll" "$bin/PartyWorld.Tests/nunit.framework.dll"

pids=()
for ((i = 0; i < shards; i++)); do
  "$test_player/PartyWorldServer.x86_64" -batchmode -nographics -logFile "$work/player-$i.log" \
    "--ci-shard=$i/$shards" "--ci-filter=$filter" "--ci-results=$work/result-$i.txt" > "$work/out-$i.txt" 2>&1 &
  pids+=($!)
done
failed=0
for ((i = 0; i < shards; i++)); do
  code=0
  wait "${pids[$i]}" || code=$?
  grep -a '^\[CI\]' "$work/out-$i.txt" "$work/player-$i.log" -h | grep -v '^\[CI\] 통과' || true
  if [ ! -f "$work/result-$i.txt" ]; then
    echo "::error::시험 조각 $((i + 1))이 결과 없이 끝났어요 (코드 $code)"
    tail -n 60 "$work/player-$i.log" || true
    failed=1
  elif [ "$code" -ne 0 ] || [ "$(awk 'NR==1{print $2}' "$work/result-$i.txt")" != 0 ]; then
    echo "::error::실패한 시험이 있어요 (조각 $((i + 1)))"
    tail -n +2 "$work/result-$i.txt"
    failed=1
  fi
done
cat "$work"/result-*.txt 2>/dev/null | awk 'NF==3 && $0 ~ /^[0-9]+ [0-9]+ [0-9]+$/ {p+=$1; f+=$2; s+=$3} END {printf "모두: 통과 %d · 실패 %d · 건너뜀 %d\n", p, f, s}'
exit $failed
