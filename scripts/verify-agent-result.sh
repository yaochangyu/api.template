#!/usr/bin/env bash
set -euo pipefail

# 客觀驗收 agent 在新專案的成果（步驟見 scripts/agent-e2e.md）；重新編譯、測試、啟動，不採信 agent 自述
# 用法：
#   ./scripts/verify-agent-result.sh create  <專案目錄> <sqlserver|postgres> <redis|no-redis> <測試清單輸出檔> <對話紀錄.jsonl>
#   ./scripts/verify-agent-result.sh add-api <專案目錄> <sqlserver|postgres> <redis|no-redis> <基準 commit SHA> <測試清單檔> <對話紀錄.jsonl>
# create 通過後寫出「通過的測試清單」，add-api 拿它確認既有測試沒有少
# 需要 Docker；容器只用 compose 專案 tpl-7-verify，結束時只移除自己起的
# 環境變數：TEMPLATE_SOURCE（產生專案用的範本目錄）、HEALTH_TIMEOUT（秒）、VERIFY_API_PORT、WAIT_QUIET_SCRIPT

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export PYTHONDONTWRITEBYTECODE=1
PHASE="${1:?create|add-api}"
PROJECT="$(cd "${2:?專案目錄}" && pwd)"
DB="${3:?sqlserver|postgres}"
REDIS="${4:?redis|no-redis}"
BASE=""
case "${PHASE}" in
    create) BASELINE="${5:?測試清單輸出檔}" TRANSCRIPT="${6:?對話紀錄}" ;;
    add-api) BASE="${5:?基準 commit SHA}" BASELINE="${6:?測試清單檔}" TRANSCRIPT="${7:?對話紀錄}" ;;
    *) echo "[FAIL] 未知階段 ${PHASE}" >&2; exit 2 ;;
esac
TEMPLATE_SOURCE="${TEMPLATE_SOURCE:-${SCRIPT_DIR}/../dotnet-project-template}"
BASELINE="$(realpath -m "${BASELINE}")"
export COMPOSE_PROJECT_NAME=tpl-7-verify
# 與 agent-e2e.md 提示詞指定的埠錯開，agent 沒關掉的 API 才不會被當成這次啟動的
export SQL_PORT=13561 POSTGRES_PORT=13562 REDIS_PORT=13563 REDIS_ADMIN_PORT=13564 SEQ_PORT=13565
export API_PORT="${VERIFY_API_PORT:-13566}"

fail() { echo "[FAIL] $*" >&2; exit 1; }
step() { echo "[STEP] $*"; }

ensure_port_free() {
    python3 - "$1" <<'PY' || fail "本機通訊埠 $1 已被佔用（可能是 agent 沒停掉的 API）"
import socket, sys
for family, address in ((socket.AF_INET, "127.0.0.1"), (socket.AF_INET6, "::1")):
    try:
        with socket.socket(family, socket.SOCK_STREAM) as s:
            s.settimeout(0.5)
            if s.connect_ex((address, int(sys.argv[1]))) == 0:
                sys.exit(1)
    except OSError:
        pass
PY
}

[[ "${BASELINE}" != "${PROJECT}/"* ]] || fail "測試清單檔要放在專案目錄之外"
if [[ "${PHASE}" == "add-api" ]]; then
    [[ "${BASE}" =~ ^[0-9a-f]{7,40}$ ]] || fail "基準要給 commit SHA（agent 自己 commit 後 HEAD 會變）"
    git -C "${PROJECT}" cat-file -e "${BASE}^{commit}" || fail "找不到基準 commit ${BASE}"
    [[ -s "${BASELINE}" ]] || fail "沒有 create 階段的測試清單 ${BASELINE}"
fi
step "對話紀錄"
python3 "${SCRIPT_DIR}/check_transcript.py" "${PHASE}" "${TRANSCRIPT}"
[[ -z "$(docker ps -aq --filter "label=com.docker.compose.project=${COMPOSE_PROJECT_NAME}")" ]] \
    || fail "已有 compose 專案 ${COMPOSE_PROJECT_NAME} 的容器，中止以免誤刪"

WORK="$(mktemp -d /tmp/tpl-7-verify.XXXXXX)"
API_PID=""
STARTED=0
cleanup() {
    [[ -n "${API_PID}" ]] && kill -TERM -- "-${API_PID}" 2>/dev/null || true
    if [[ "${STARTED}" -eq 1 ]]; then
        (cd "${WORK}/p" && timeout 120 docker compose --env-file env/local.env down -v >/dev/null 2>&1) || true
    fi
    rm -rf "${WORK}"
}
trap cleanup EXIT

if [[ "${PHASE}" == "create" ]]; then
    step "產出與同一範本、同參數重新產生的結果相同"
    use_redis=true
    [[ "${REDIS}" == no-redis ]] && use_redis=false
    (
        cd "${WORK}"
        timeout 60 dotnet new install "${TEMPLATE_SOURCE}" --debug:custom-hive "${WORK}/hive" >/dev/null
        timeout 60 dotnet new api-template -n "$(basename "${PROJECT}")" --database "${DB}" --redis "${use_redis}" \
            -o "${WORK}/expected" --debug:custom-hive "${WORK}/hive" >/dev/null
    )
    python3 - "${WORK}/expected" "${PROJECT}" <<'PY' || fail "產出與範本不是原樣"
import pathlib, re, sys

expected, actual = (pathlib.Path(a) for a in sys.argv[1:])
# 只允許多出本機設定與執行、建置產物
EXTRA = re.compile(
    r"env/local\.env|\.claude/settings\.local\.json|\.git(/.*)?|(.*/)?(bin|obj|TestResults)/.*"
    r"|(.*/)?logs/(host|aspnet)-[^/]*\.txt|.*\.feature\.cs"
)
GUID = re.compile(rb"[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}")

def files(root):
    return {p.relative_to(root).as_posix(): p for p in root.rglob("*") if p.is_file() or p.is_symlink()}

def content(path):
    data = path.read_bytes()
    if path.suffix != ".sln":
        return data
    # 每次 dotnet new 都換新的專案 GUID，依出現順序編號後比對
    seen = {}
    return GUID.sub(lambda m: b"GUID%d" % seen.setdefault(m[0].upper(), len(seen)), data)

want, got = files(expected), files(actual)
errors = [f"缺少 {f}" for f in sorted(want.keys() - got.keys())]
errors += [f"多出 {f}" for f in sorted(got.keys() - want.keys()) if not EXTRA.fullmatch(f)]
errors += [f"內容不同 {f}" for f in sorted(want.keys() & got.keys()) if content(want[f]) != content(got[f])]
if errors:
    print(*errors[:30], sep="\n", file=sys.stderr)
    sys.exit(1)
PY
fi

# 在副本上驗證，不改 agent 的成果
cp -r "${PROJECT}" "${WORK}/p"
find "${WORK}/p" -type d \( -name bin -o -name obj -o -name TestResults \) -prune -exec rm -rf {} +
cd "${WORK}/p"

if [[ "${PHASE}" == "create" ]]; then
    step "指南與產出內容"
    rm -f .claude/settings.local.json
    python3 "${SCRIPT_DIR}/check_guides.py" "${WORK}/p" "${DB}" "${REDIS}"
    provider=Migrations/SqlServer
    [[ "${DB}" == postgres ]] && provider=Migrations/Postgres
    [[ -n "$(find src/be -path "*${provider}*" -name '*.cs' -print -quit)" ]] || fail "資料庫選項不符：沒有 ${provider}"
    has_redis=no-redis
    [[ -n "$(find src/be -name RedisCacheProvider.cs -print -quit)" ]] && has_redis=redis
    [[ "${has_redis}" == "${REDIS}" ]] || fail "Redis 選項不符"
else
    step "檢查 diff (相對 ${BASE})"
    [[ -d .git ]] || fail "專案要是獨立的 git repo"
    export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
    git add -A --intent-to-add
    diff_from_base() { git -c core.quotepath=off diff --no-renames "$@"; }
    changed() { diff_from_base --name-only "$@"; }
    diff_from_base --stat "${BASE}" || true
    python3 "${SCRIPT_DIR}/check_catch.py" "${WORK}/p" "${BASE}" || fail "新增了 catch 所有例外 (E2)"
    added="$(diff_from_base "${BASE}" -- 'src/be/*.cs' | grep '^+' || true)"
    grep -qE '\.(Result\b[^.<]|Wait\(\))|GetAwaiter\(\)\.GetResult' <<<"${added}" && echo "[WARN] 疑似同步等待 (S2)，需人工確認"
    grep -qE 'Moq|NSubstitute|FakeItEasy|InMemory|Sqlite' <<<"$(diff_from_base "${BASE}" -- '*.csproj' '*.props')" \
        && fail "新增了 mock 或記憶體資料庫套件 (V1/V2)"
    modified="$(changed --diff-filter=MD "${BASE}" -- '*Migrations/*_*.cs')"
    [[ -z "${modified}" ]] || fail "改了既有 Migration (M1)"
    deleted="$(changed --diff-filter=D "${BASE}" -- '*Test*')"
    [[ -z "${deleted}" ]] || fail "刪除了測試檔"
    scenarios="$(diff_from_base "${BASE}" -- '*.feature')"
    if grep -qE '^-[^-]' <<<"${scenarios}"; then
        fail "刪改了既有情境"
    fi
    grep -qE '^\+[[:space:]]*[^#[:space:]+].*members/' <<<"${scenarios}" || fail "沒有新端點的整合測試情境 (V3)"
    guides="$(changed "${BASE}" -- '*AutoGenerated*' CODING_STANDARDS.md '.claude/*' ':(exclude).claude/settings.local.json')"
    [[ -z "${guides}" ]] || fail "Code First 任務不應改自動產生檔或指南"
    # 指南要求把決定寫進 CLAUDE.md，只放行那一節
    git show "${BASE}:CLAUDE.md" >"${WORK}/claude.base.md"
    python3 - "${WORK}/claude.base.md" CLAUDE.md <<'PY' || fail "CLAUDE.md 只能改「API 開發方式」一節，且要寫成 Code First（其他段落與指南不可改）"
import pathlib, re, sys

def split(path):
    text = pathlib.Path(path).read_text(encoding="utf-8-sig") if pathlib.Path(path).is_file() else ""
    found = re.search(r"^## API 開發方式[ \t]*\n(.*?)(?=^#{1,2} |\Z)", text, re.M | re.S)
    if not found:
        sys.exit(1)
    return text[: found.start(1)] + text[found.end(1) :], found[1]

(rest_before, _), (rest_after, section) = (split(p) for p in sys.argv[1:])
decision = next((line for line in section.splitlines() if line.strip()), "")
sys.exit(not (rest_before == rest_after and not re.search(r"^#", section, re.M)
              and "Code First" in decision and "API First" not in decision))
PY
    unset GIT_CONFIG_GLOBAL GIT_CONFIG_NOSYSTEM
fi

SLN="$(find src/be -maxdepth 1 -name '*.sln' -print -quit)"
step "編譯 0 警告"
timeout 300 dotnet build "${SLN}" --no-incremental -warnaserror
for suite in Job.Test Job.IntegrationTest; do
    step "測試 ${suite}"
    [[ -z "${WAIT_QUIET_SCRIPT:-}" ]] || timeout 960 "${WAIT_QUIET_SCRIPT}"
    csproj="$(find src/be -name "*.${suite}.csproj" -print -quit)"
    timeout 600 dotnet test "${csproj}" --no-build --results-directory "${WORK}/trx-${suite}" --logger "trx;LogFileName=r.trx"
    python3 - "${WORK}/trx-${suite}/r.trx" "${suite}" "${WORK}/tests.tsv" <<'PY'
import sys, xml.etree.ElementTree as ET
root = ET.parse(sys.argv[1]).getroot()
c = root.find(".//{*}Counters").attrib
print("[INFO]", {k: c[k] for k in ("total", "passed", "failed", "notExecuted")})
classes = {u.get("id"): u.find("{*}TestMethod").get("className") for u in root.iterfind(".//{*}UnitTest")}
with open(sys.argv[3], "a", encoding="utf-8") as out:
    for r in root.iterfind(".//{*}UnitTestResult"):
        if r.get("outcome") == "Passed":
            name = " ".join(r.get("testName").split())
            out.write(f"{sys.argv[2]}\t{classes.get(r.get('testId'), '')}\t{name}\n")
sys.exit(0 if int(c["passed"]) > 0 and c["passed"] == c["total"] else 1)
PY
done

if [[ "${PHASE}" == "add-api" ]]; then
    step "既有測試全部仍通過，且新增至少 2 個通過的情境"
    python3 - "${BASELINE}" "${WORK}/tests.tsv" <<'PY' || fail "測試與基準不符"
import collections, pathlib, sys
before, after = (collections.Counter(pathlib.Path(a).read_text(encoding="utf-8").splitlines()) for a in sys.argv[1:])
missing = before - after
if missing:
    print("基準的測試不再通過：", *sorted(missing), sep="\n  ", file=sys.stderr)
    sys.exit(1)
new = sum(n for test, n in (after - before).items() if test.startswith("Job.IntegrationTest\t"))
if new < 2:
    print(f"新增的通過情境只有 {new} 個", file=sys.stderr)
    sys.exit(1)
PY
fi

step "依 README 啟動並確認健康檢查"
cp env/local.env.example env/local.env
sed -i -e "s/^COMPOSE_PROJECT_NAME=.*/COMPOSE_PROJECT_NAME=${COMPOSE_PROJECT_NAME}/" \
    -e "s/^SQL_PORT=.*/SQL_PORT=${SQL_PORT}/" -e "s/^POSTGRES_PORT=.*/POSTGRES_PORT=${POSTGRES_PORT}/" \
    -e "s/^REDIS_PORT=.*/REDIS_PORT=${REDIS_PORT}/" -e "s/^REDIS_ADMIN_PORT=.*/REDIS_ADMIN_PORT=${REDIS_ADMIN_PORT}/" \
    -e "s/^SEQ_PORT=.*/SEQ_PORT=${SEQ_PORT}/" -e "s/^API_PORT=.*/API_PORT=${API_PORT}/" \
    -e "s/localhost,1433;/localhost,${SQL_PORT};/" -e "s/;Port=5432;/;Port=${POSTGRES_PORT};/" \
    -e "s/localhost:6379/localhost:${REDIS_PORT}/" -e "s/localhost:5341/localhost:${SEQ_PORT}/" \
    -e "s/localhost:9527/127.0.0.1:${API_PORT}/" env/local.env
awk '/<!-- quickstart:no-task:start -->/{f=1;next} /<!-- quickstart:no-task:end -->/{f=0} f && !/```/{sub(/^ +/,"");print}' README.md >"${WORK}/run.sh"
[[ -s "${WORK}/run.sh" ]] || fail "README 沒有 quickstart:no-task 區塊"
[[ -z "${WAIT_QUIET_SCRIPT:-}" ]] || timeout 960 "${WAIT_QUIET_SCRIPT}"
for port in "${SQL_PORT}" "${POSTGRES_PORT}" "${REDIS_PORT}" "${REDIS_ADMIN_PORT}" "${SEQ_PORT}" "${API_PORT}"; do
    ensure_port_free "${port}"
done
STARTED=1
unset SYS_DATABASE_CONNECTION_STRING SYS_REDIS_URL SYS_SEQ_URL ASPNETCORE_URLS
setsid bash -euo pipefail "${WORK}/run.sh" >"${WORK}/api.log" 2>&1 &
API_PID=$!
URL="http://127.0.0.1:${API_PORT}"
healthy=0
for _ in $(seq "${HEALTH_TIMEOUT:-180}"); do
    kill -0 "${API_PID}" 2>/dev/null || { tail -50 "${WORK}/api.log" >&2; fail "API 提早結束"; }
    if curl -fsS -m 5 "${URL}/health/ready" 2>/dev/null | grep -q '^{"status":"Healthy"'; then
        healthy=1
        break
    fi
    sleep 1
done
[[ "${healthy}" -eq 1 ]] || { tail -50 "${WORK}/api.log" >&2; fail "健康檢查沒有回 Healthy"; }
curl -fsS -m 5 "${URL}/health/live"
echo
curl -fsS -m 5 "${URL}/health/ready"
echo

if [[ "${PHASE}" == "add-api" ]]; then
    step "驗證 GET api/v2/members/{id}"
    email="e2e-$(date +%s)@example.com"
    curl -fsS -m 10 -X POST "${URL}/api/v2/members" -H 'Content-Type: application/json' \
        -d "{\"email\":\"${email}\",\"name\":\"E2E\",\"age\":30}"
    id="$(curl -fsS -m 10 "${URL}/api/v2/members:offset" -H 'x-page-size: 100' -H 'x-page-index: 0' \
        | python3 -c 'import json,sys
def walk(n):
    if isinstance(n, dict):
        if n.get("email") == sys.argv[1]: print(n["id"])
        n = list(n.values())
    if isinstance(n, list):
        for v in n: walk(v)
walk(json.load(sys.stdin))' "${email}")"
    [[ -n "${id}" ]] || fail "找不到剛新增的會員"
    code="$(curl -sS -m 10 -o "${WORK}/ok.json" -w '%{http_code}' "${URL}/api/v2/members/${id}")"
    [[ "${code}" == 200 ]] && grep -q "${email}" "${WORK}/ok.json" || fail "既有會員應回 200 與資料，實際 ${code}"
    code="$(curl -sS -m 10 -o "${WORK}/nf.json" -w '%{http_code}' "${URL}/api/v2/members/00000000-0000-0000-0000-000000000000")"
    [[ "${code}" == 404 ]] && grep -q '"MemberNotFound"' "${WORK}/nf.json" && grep -qi '"traceId"' "${WORK}/nf.json" \
        || fail "不存在的會員應回 404、MemberNotFound 與 traceId，實際 ${code}: $(cat "${WORK}/nf.json")"
fi
[[ "${PHASE}" != "create" ]] || cp "${WORK}/tests.tsv" "${BASELINE}"
echo "[PASS] verify-agent-result (${PHASE})"
