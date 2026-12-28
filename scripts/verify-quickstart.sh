#!/usr/bin/env bash
set -euo pipefail

# 可重複執行的 Quickstart 驗證腳本
# 隔離原則：只操作 -p "$COMPOSE_PROJECT_NAME" 起的容器與暫存目錄，不影響本機其他容器與埠號

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CURRENT_STEP="初始化"
WORK_DIR=""
API_PID=""
COMPOSE_STARTED=0

export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-tpl-3}"
export SQL_PORT="${SQL_PORT:-13133}"
export REDIS_PORT="${REDIS_PORT:-13179}"
export REDIS_ADMIN_PORT="${REDIS_ADMIN_PORT:-13180}"
export SEQ_PORT="${SEQ_PORT:-13141}"
export API_PORT="${API_PORT:-13127}"

cleanup() {
    local exit_code=$?
    if [[ -n "${API_PID}" ]] && kill -0 "${API_PID}" 2>/dev/null; then
        echo "[CLEANUP] 停止 API 行程 (PID=${API_PID})"
        kill "${API_PID}" 2>/dev/null || true
        wait "${API_PID}" 2>/dev/null || true
    fi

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
trap cleanup EXIT

step() {
    CURRENT_STEP="$1"
    echo "[STEP] ${CURRENT_STEP}"
}

step "1/7 建立暫存目錄並 clone 目前 commit"
WORK_DIR="$(mktemp -d /tmp/verify-quickstart.XXXXXX)"
CURRENT_COMMIT="$(git -C "${REPO_ROOT}" rev-parse HEAD)"
git clone --quiet "${REPO_ROOT}" "${WORK_DIR}"
git -C "${WORK_DIR}" checkout --quiet "${CURRENT_COMMIT}"
cd "${WORK_DIR}/dotnet-project-template"

step "2/7 準備本機設定檔 env/local.env"
if [[ ! -f "env/local.env.example" ]]; then
    echo "找不到 env/local.env.example" >&2
    exit 1
fi
cp env/local.env.example env/local.env
sed -i "s/localhost,1433/localhost,${SQL_PORT}/g; s/Server=localhost;/Server=localhost,${SQL_PORT};/g; s/localhost:6379/localhost:${REDIS_PORT}/g; s/:9527/:${API_PORT}/g" env/local.env

step "3/7 使用 docker compose 啟動相依服務"
COMPOSE_STARTED=1
docker compose -p "${COMPOSE_PROJECT_NAME}" up -d --wait

step "4/7 套用 EF Core Migration 建表"
dotnet ef database update --project src/be/JobBank1111.Job.DB --startup-project src/be/JobBank1111.Job.WebAPI

step "5/7 編譯並啟動 API"
dotnet build src/be/JobBank1111.Job.Management.sln --nologo
dotnet run --project src/be/JobBank1111.Job.WebAPI --no-build -- --local --urls "http://127.0.0.1:${API_PORT}" >"${WORK_DIR}/api.log" 2>&1 &
API_PID=$!

step "6/7 驗證健康檢查 (/health/live 與 /health/ready)"
READY=0
for _ in $(seq 1 30); do
    if curl -fsS "http://127.0.0.1:${API_PORT}/health/live" >/dev/null 2>&1 \
        && curl -fsS "http://127.0.0.1:${API_PORT}/health/ready" >/dev/null 2>&1; then
        READY=1
        break
    fi
    if ! kill -0 "${API_PID}" 2>/dev/null; then
        cat "${WORK_DIR}/api.log" >&2 || true
        echo "API 行程提早結束" >&2
        exit 1
    fi
    sleep 1
done

if [[ "${READY}" -ne 1 ]]; then
    cat "${WORK_DIR}/api.log" >&2 || true
    echo "健康檢查逾時未就緒" >&2
    exit 1
fi

step "7/7 驗證新增會員與查詢會員"
TEST_EMAIL="quickstart-$(date +%s%N)@example.com"
HTTP_CODE="$(curl -sS -o "${WORK_DIR}/post_resp.txt" -w "%{http_code}" \
    -X POST "http://127.0.0.1:${API_PORT}/api/v2/members" \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"${TEST_EMAIL}\",\"name\":\"Quickstart User\",\"age\":25}")"

if [[ "${HTTP_CODE}" != "204" ]]; then
    cat "${WORK_DIR}/post_resp.txt" >&2 || true
    echo "新增會員失敗，HTTP=${HTTP_CODE}" >&2
    exit 1
fi

GET_BODY="$(curl -fsS "http://127.0.0.1:${API_PORT}/api/v2/members:offset" \
    -H "x-page-size: 10" \
    -H "x-page-index: 0")"

if [[ "${GET_BODY}" != *"${TEST_EMAIL}"* ]]; then
    echo "查詢會員未包含剛新增的 Email (${TEST_EMAIL}): ${GET_BODY}" >&2
    exit 1
fi

echo "[PASS] Quickstart 驗證成功"
