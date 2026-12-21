# 3D PARTY WORLD — 새 Windows PC 개발 환경 설치 (Unity)
#
# 사용법 (프로젝트 폴더에서 PowerShell):
#   powershell -ExecutionPolicy Bypass -File tools\setup_windows.ps1
#   powershell -ExecutionPolicy Bypass -File tools\setup_windows.ps1 -SkipModules   # WebGL·Linux 서버 빌드 안 할 때
#
# 하는 일
#   1. Unity Hub 설치 (winget)
#   2. 프로젝트 버전의 Unity 에디터 설치 (unity/ProjectSettings/ProjectVersion.txt 에서 읽음)
#      + 모듈: WebGL, Linux(Mono), Linux 전용 서버
#   3. Node.js / gh / git 설치 여부 안내
# 이미 설치된 항목은 건너뛴다.
# 직접 해야 하는 일: Unity Hub 로그인과 라이선스(Personal) 활성화, gh auth login,
#                    npx firebase-tools login (웹 배포할 때)
param([switch]$SkipModules)
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
$VersionFile = Join-Path $Root "unity\ProjectSettings\ProjectVersion.txt"
$m = Select-String -Path $VersionFile -Pattern 'm_EditorVersionWithRevision:\s*(\S+)\s*\((\w+)\)'
if (-not $m) { throw "Unity 버전을 읽지 못함: $VersionFile" }
$Version = $m.Matches[0].Groups[1].Value
$Changeset = $m.Matches[0].Groups[2].Value
$Modules = @("webgl", "linux-mono", "linux-server")

function Update-PathEnv {
    $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User")
}
# Unity CLI 는 안내문(데이터 수집 고지 등)을 stderr 로 쓴다. Windows PowerShell 5.1 + "Stop" 에서는
# 그것이 NativeCommandError 로 스크립트를 멈추므로, 호출하는 동안만 "Continue" 로 두고 종료 코드로 판단한다.
function Invoke-Unity {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { & unity @args 2>&1 | ForEach-Object { if ($_ -is [System.Management.Automation.ErrorRecord]) { Write-Host $_.ToString() } else { $_ } } }
    finally { $ErrorActionPreference = $prev }
}
function Install-Winget([string]$Id) {
    # 예전에 지운 흔적만 남아 있어도 winget 은 "이미 설치됨" 으로 보므로 --force
    winget install --id $Id -e --source winget --accept-package-agreements --accept-source-agreements --silent --force
    Update-PathEnv
}

# 1. Unity Hub (에디터 관리·라이선스) + Unity CLI (명령줄 설치)
#    Unity Hub 는 MSIX 앱이라 Program Files 가 아니라 앱 목록에 설치된다.
#    Hub 의 '-- --headless install' 은 없어졌고 독립 실행 Unity CLI(unity.exe)가 대신한다.
Update-PathEnv
if (Get-AppxPackage -Name "UnityTechnologies.UnityHub" -ErrorAction SilentlyContinue) {
    Write-Host "[1/3] Unity Hub 이미 있음"
} else {
    Write-Host "[1/3] Unity Hub 설치 (winget)..."
    Install-Winget "Unity.UnityHub"
}
if (-not (Get-Command unity -ErrorAction SilentlyContinue)) {
    Write-Host "      Unity CLI 설치 (winget)..."
    Install-Winget "Unity.CLI"
    if (-not (Get-Command unity -ErrorAction SilentlyContinue)) { throw "Unity CLI 설치 실패. https://docs.unity3d.com/hub/unity-cli 참고" }
}

# 2. Unity 에디터 + 모듈
$cliCommon = @("--no-banner", "--non-interactive", "--accept-eula")
# 'unity editors' 는 받을 수 있는 버전도 함께 보여 준다. 4번째 칸(설치 경로)이 있어야 설치된 것
$installed = @(Invoke-Unity editors --format tsv --no-header --no-banner --non-interactive 6>$null | Where-Object {
    $c = $_ -split "`t"; $c[0] -eq $Version -and $c.Count -gt 3 -and $c[3]
}).Count -gt 0
if ($installed) {
    Write-Host "[2/3] Unity $Version 이미 있음"
    if (-not $SkipModules) {
        # 빠진 모듈만 더한다 (이미 있으면 건너뜀)
        Invoke-Unity install-modules --editor-version $Version -m $Modules @cliCommon
    }
} else {
    Write-Host "[2/3] Unity $Version 설치 (약 5GB, 시간이 걸립니다)..."
    $installArgs = @($Version, "--changeset", $Changeset, "--set-default") + $cliCommon
    if (-not $SkipModules) { $installArgs += @("-m") + $Modules }
    Invoke-Unity install @installArgs
    if ($LASTEXITCODE -ne 0) { throw "Unity $Version 설치 실패 (unity install 종료 코드 $LASTEXITCODE)" }
}
# 출력: "key<TAB>value" 다음 줄 "path<TAB>C:\Program Files\Unity\Hub\Editor"
$EditorExe = ""
$pathLine = Invoke-Unity install-path --format tsv --no-banner --non-interactive 6>$null | Where-Object { $_ -like "path`t*" } | Select-Object -First 1
if ($pathLine) { $EditorExe = Join-Path ($pathLine -split "`t")[1].Trim() "$Version\Editor\Unity.exe" }

# 3. 도구 안내
Write-Host "[3/3] 도구 확인"
foreach ($t in @(@("git", "https://git-scm.com"), @("node", "https://nodejs.org (게이트웨이·테스트·Firebase 배포용)"), @("gh", "https://cli.github.com (선택)"))) {
    if (Get-Command $t[0] -ErrorAction SilentlyContinue) { Write-Host "  OK  $($t[0])" } else { Write-Host "  없음 $($t[0]) -> $($t[1])" }
}

Write-Host ""
Write-Host "완료. Unity 에디터: $EditorExe"
Write-Host "남은 일 (직접):"
Write-Host "  1. Unity Hub 를 열고 로그인 → Personal 라이선스 활성화"
Write-Host "  2. Unity Hub → Projects → Add → $Root\unity 폴더 선택 (처음 열 때 임포트에 몇 분 걸림)"
Write-Host "  3. gh auth login  /  npx firebase-tools login (웹 배포할 때)"
