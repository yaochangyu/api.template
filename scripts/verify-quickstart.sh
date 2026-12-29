#!/usr/bin/env bash
set -euo pipefail

# 可重複執行的 Quickstart 驗證腳本
# 隔離原則：只操作 -p "$COMPOSE_PROJECT_NAME" 起的容器與暫存目錄，不影響本機其他容器與埠號

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CURRENT_STEP="初始化"
WORK_DIR=""
API_PID=""
COMPOSE_STARTED=0

export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-tpl-verify-$$}"
export SQL_PORT="${SQL_PORT:-13133}"
export REDIS_PORT="${REDIS_PORT:-13179}"
export REDIS_ADMIN_PORT="${REDIS_ADMIN_PORT:-13180}"
export SEQ_PORT="${SEQ_PORT:-13141}"
export API_PORT="${API_PORT:-13127}"

# 以環境變數覆寫連線字串與網址（不依賴 sed 改檔）
export SYS_DATABASE_CONNECTION_STRING="Server=localhost,${SQL_PORT};Database=Member;User Id=SA;Password=pass@w0rd1~;TrustServerCertificate=True"
export SYS_REDIS_URL="localhost:${REDIS_PORT}"
export SYS_SEQ_URL="http://localhost:${SEQ_PORT}"
export ASPNETCORE_URLS="http://127.0.0.1:${API_PORT}"

if [[ -n "$(docker ps -aq --filter "label=com.docker.compose.project=${COMPOSE_PROJECT_NAME}")" ]]; then
    echo "本機已存在 compose 專案 ${COMPOSE_PROJECT_NAME} 的容器，中止以避免誤刪他人容器" >&2
    exit 1
fi

stop_api_process_group() {
    if [[ -n "${API_PID}" ]] && kill -0 "${API_PID}" 2>/dev/null; then
        echo "[CLEANUP] 停止 API 行程群組 (PGID=${API_PID})"
        kill -TERM -- "-${API_PID}" 2>/dev/null || kill -TERM "${API_PID}" 2>/dev/null || true
        for _ in $(seq 1 10); do
            if ! kill -0 "${API_PID}" 2>/dev/null; then
                break
            fi
            sleep 0.5
        done
        if kill -0 "${API_PID}" 2>/dev/null; then
            kill -KILL -- "-${API_PID}" 2>/dev/null || kill -KILL "${API_PID}" 2>/dev/null || true
        fi
        wait "${API_PID}" 2>/dev/null || true
    fi
    API_PID=""
}

cleanup() {
    local exit_code=$?
    stop_api_process_group

    if [[ "${COMPOSE_STARTED}" -eq 1 ]] && [[ -n "${WORK_DIR}" ]] && [[ -d "${WORK_DIR}/dotnet-project-template" ]]; then
        echo "[CLEANUP] 移除 compose 專案 ${COMPOSE_PROJECT_NAME} 的容器與網路"
        (
            cd "${WORK_DIR}/dotnet-project-template"
            docker compose -p "${COMPOSE_PROJECT_NAME}" down -v --remove-orphans >/dev/null 2>&1 || true
        )
    fi

    if [[ -n "${WORK_DIR}" ]] && [[ -d "${WORK_DIR}" ]]; then
        echo "[CLEANUP] 移除暫存目錄 ${WORK_DIR}"
        rm -rf "${WORK_DIR}"
    fi

    if [[ "${exit_code}" -ne 0 ]]; then
        echo "[FAIL] 失敗步驟: ${CURRENT_STEP} (exit=${exit_code})" >&2
    fi
    exit "${exit_code}"
}

trap 'exit 130' INT
trap 'exit 143' TERM
trap cleanup EXIT

step() {
    CURRENT_STEP="$1"
    echo "[STEP] ${CURRENT_STEP}"
}

extract_marked_block() {
    local file="$1"
    local marker="$2"
    awk -v start="<!-- ${marker}:start -->" -v end="<!-- ${marker}:end -->" '
        $0 ~ start { in_block=1; found=1; next }
        $0 ~ end   { in_block=0; next }
        in_block && $0 !~ /^[[:space:]]*```/ {
            sub(/^[[:space:]]+/, "")
            print
        }
        END { if (!found) exit 2 }
    ' "${file}"
}

ensure_port_free() {
    local port="$1"
    if (echo >"/dev/tcp/127.0.0.1/${port}") >/dev/null 2>&1; then
        echo "API 埠 127.0.0.1:${port} 已被佔用，中止執行以避免連到他人服務" >&2
        exit 1
    fi
}

verify_compose_health() {
    for svc in mssql redis; do
        local cid health
        cid="$(docker compose -p "${COMPOSE_PROJECT_NAME}" ps -q "${svc}")"
        if [[ -z "${cid}" ]]; then
            echo "找不到 compose 服務 ${svc} 的容器" >&2
            exit 1
        fi
        health="$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "${cid}")"
        if [[ "${health}" != "healthy" ]]; then
            echo "服務 ${svc} 缺少健康檢查或未就緒 (health=${health})" >&2
            exit 1
        fi
    done
}

wait_for_api_ready() {
    local log_file="$1"
    local ready=0
    local ready_body=""
    local ready_timeout="${QUICKSTART_READY_TIMEOUT:-240}"
    for _ in $(seq 1 "${ready_timeout}"); do
        if curl -fsS "http://127.0.0.1:${API_PORT}/health/live" >/dev/null 2>&1 \
            && ready_body="$(curl -fsS "http://127.0.0.1:${API_PORT}/health/ready" 2>/dev/null)"; then
            if [[ "${ready_body}" == *'"status":"Healthy"'* ]] \
                && [[ "${ready_body}" == *'"sqlserver"'* ]] \
                && [[ "${ready_body}" == *'"redis"'* ]]; then
                ready=1
                break
            fi
        fi
        if ! kill -0 "${API_PID}" 2>/dev/null; then
            cat "${log_file}" >&2 || true
            echo "Quickstart 啟動行程提早結束" >&2
            exit 1
        fi
        sleep 1
    done

    if [[ "${ready}" -ne 1 ]]; then
        cat "${log_file}" >&2 || true
        echo "健康檢查逾時未就緒或回應格式不符合預期" >&2
        exit 1
    fi
}

create_member() {
    local email="$1"
    local name="$2"
    local out_file="$3"
    local http_code
    http_code="$(curl -sS -o "${out_file}" -w "%{http_code}" \
        -X POST "http://127.0.0.1:${API_PORT}/api/v2/members" \
        -H "Content-Type: application/json" \
        -d "{\"email\":\"${email}\",\"name\":\"${name}\",\"age\":25}")"

    if [[ "${http_code}" != "204" ]]; then
        cat "${out_file}" >&2 || true
        echo "新增會員失敗 (${email})，HTTP=${http_code}" >&2
        exit 1
    fi
}

assert_member_exists() {
    local email="$1"
    local body
    body="$(curl -fsS "http://127.0.0.1:${API_PORT}/api/v2/members:offset" \
        -H "x-page-size: 20" \
        -H "x-page-index: 0")"

    if [[ "${body}" != *"${email}"* ]]; then
        echo "查詢會員未包含預期 Email (${email}): ${body}" >&2
        exit 1
    fi
}

step "1/6 建立暫存目錄並 clone 目前 commit"
WORK_DIR="$(mktemp -d /tmp/verify-quickstart.XXXXXX)"
CURRENT_COMMIT="$(git -C "${REPO_ROOT}" rev-parse HEAD)"
git clone --quiet "${REPO_ROOT}" "${WORK_DIR}"
git -C "${WORK_DIR}" checkout --quiet "${CURRENT_COMMIT}"
cd "${WORK_DIR}/dotnet-project-template"

step "2/6 檢查 env/local.env 不在版控且已被 .gitignore 排除"
if [[ -n "$(git -C "${WORK_DIR}" ls-files dotnet-project-template/env/local.env)" ]]; then
    echo "env/local.env 不應在版控內" >&2
    exit 1
fi
if ! git -C "${WORK_DIR}" check-ignore -q dotnet-project-template/env/local.env; then
    echo "env/local.env 應被 .gitignore 排除" >&2
    exit 1
fi

step "3/6 擷取並比對中英文 README 的快速開始指令區塊"
EN_CMD="$(extract_marked_block "${WORK_DIR}/README.md" "quickstart:commands")" || {
    echo "README.md 缺少 <!-- quickstart:commands:start/end --> 標記區塊" >&2
    exit 1
}
ZH_CMD="$(extract_marked_block "${WORK_DIR}/README.zh-TW.md" "quickstart:commands")" || {
    echo "README.zh-TW.md 缺少 <!-- quickstart:commands:start/end --> 標記區塊" >&2
    exit 1
}
if [[ -z "${EN_CMD}" ]] || [[ "${EN_CMD}" != "${ZH_CMD}" ]]; then
    echo "README.md 與 README.zh-TW.md 的 quickstart:commands 區塊內容為空或不一致" >&2
    exit 1
fi

EN_NOTASK="$(extract_marked_block "${WORK_DIR}/README.md" "quickstart:no-task")" || {
    echo "README.md 缺少 <!-- quickstart:no-task:start/end --> 標記區塊" >&2
    exit 1
}
ZH_NOTASK="$(extract_marked_block "${WORK_DIR}/README.zh-TW.md" "quickstart:no-task")" || {
    echo "README.zh-TW.md 缺少 <!-- quickstart:no-task:start/end --> 標記區塊" >&2
    exit 1
}
if [[ -z "${EN_NOTASK}" ]] || [[ "${EN_NOTASK}" != "${ZH_NOTASK}" ]]; then
    echo "README.md 與 README.zh-TW.md 的 quickstart:no-task 區塊內容為空或不一致" >&2
    exit 1
fi
if [[ "${EN_CMD}" == *'`'* ]] || [[ "${EN_NOTASK}" == *'`'* ]]; then
    echo "擷取出的 quickstart 指令仍包含反引號，請檢查 README 程式碼區塊格式" >&2
    exit 1
fi

RUN_SCRIPT="${WORK_DIR}/run-quickstart.sh"
QUICKSTART_PATH_MODE="${QUICKSTART_PATH_MODE:-auto}"
REQUIRE_TASK="${REQUIRE_TASK:-0}"

case "${QUICKSTART_PATH_MODE}" in
    task)
        if ! command -v task >/dev/null 2>&1; then
            echo "[FAIL] QUICKSTART_PATH_MODE=task 需要安裝 task，但找不到 task 指令" >&2
            exit 1
        fi
        echo "[INFO] 偵測到 task ($(command -v task))，執行 README quickstart:commands 區塊 (task dev)"
        printf '%s\n' '#!/usr/bin/env bash' 'set -euo pipefail' "${EN_CMD}" >"${RUN_SCRIPT}"
        ;;
    no-task)
        echo "[INFO] 依指定模式執行 README quickstart:no-task 區塊"
        printf '%s\n' '#!/usr/bin/env bash' 'set -euo pipefail' "${EN_NOTASK}" >"${RUN_SCRIPT}"
        ;;
    auto)
        if command -v task >/dev/null 2>&1; then
            echo "[INFO] 偵測到 task ($(command -v task))，執行 README quickstart:commands 區塊 (task dev)"
            printf '%s\n' '#!/usr/bin/env bash' 'set -euo pipefail' "${EN_CMD}" >"${RUN_SCRIPT}"
        else
            if [[ "${REQUIRE_TASK}" == "1" ]]; then
                echo "[FAIL] REQUIRE_TASK=1 但找不到 task 指令" >&2
                exit 1
            fi
            echo "[WARN] 未驗證 task dev：本機未安裝 task，本次只驗 README quickstart:no-task 等效指令"
            printf '%s\n' '#!/usr/bin/env bash' 'set -euo pipefail' "${EN_NOTASK}" >"${RUN_SCRIPT}"
        fi
        ;;
    *)
        echo "[FAIL] 未知 QUICKSTART_PATH_MODE=${QUICKSTART_PATH_MODE}（可用：auto | task | no-task）" >&2
        exit 2
        ;;
esac
chmod +x "${RUN_SCRIPT}"

step "4/6 第一輪執行 README 快速開始指令並驗證健康檢查與會員 CRUD"
ensure_port_free "${API_PORT}"
COMPOSE_STARTED=1
setsid bash "${RUN_SCRIPT}" >"${WORK_DIR}/api-r1.log" 2>&1 &
API_PID=$!

wait_for_api_ready "${WORK_DIR}/api-r1.log"
verify_compose_health

TEST_EMAIL_1="quickstart-r1-$(date +%s%N)@example.com"
create_member "${TEST_EMAIL_1}" "Quickstart R1" "${WORK_DIR}/post-r1.txt"
assert_member_exists "${TEST_EMAIL_1}"
stop_api_process_group

step "5/6 第二輪於同目錄保留容器與資料重跑，驗證冪等性與資料保留"
setsid bash "${RUN_SCRIPT}" >"${WORK_DIR}/api-r2.log" 2>&1 &
API_PID=$!

wait_for_api_ready "${WORK_DIR}/api-r2.log"
verify_compose_health

assert_member_exists "${TEST_EMAIL_1}"
TEST_EMAIL_2="quickstart-r2-$(date +%s%N)@example.com"
create_member "${TEST_EMAIL_2}" "Quickstart R2" "${WORK_DIR}/post-r2.txt"
assert_member_exists "${TEST_EMAIL_1}"
assert_member_exists "${TEST_EMAIL_2}"

step "6/6 驗證完成"
echo "[PASS] Quickstart 驗證成功（兩輪執行皆通過）"
