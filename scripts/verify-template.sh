#!/usr/bin/env bash
set -euo pipefail

# 驗證 dotnet new 範本產出專案（支援 4 種資料庫 × Redis 組合與快速無容器模式）
# 用法：
#   ./scripts/verify-template.sh <sqlserver|postgres> <redis|no-redis> [--fast]
#   ./scripts/verify-template.sh --fast

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TEMPLATE_DIR="${REPO_ROOT}/dotnet-project-template"
WAIT_QUIET_SCRIPT="/tmp/claude-1000/s/721774686960/scratchpad/review-0727/wait-quiet.sh"

MODE="full"
DB_CHOICE=""
REDIS_CHOICE=""

for arg in "$@"; do
    case "${arg}" in
        --fast)
            MODE="fast"
            ;;
        sqlserver|postgres)
            DB_CHOICE="${arg}"
            ;;
        redis|no-redis)
            REDIS_CHOICE="${arg}"
            ;;
        -h|--help)
            cat <<'EOF'
用法:
  ./scripts/verify-template.sh <sqlserver|postgres> <redis|no-redis> [--fast]
  ./scripts/verify-template.sh --fast
EOF
            exit 0
            ;;
        *)
            echo "[FAIL] 未知參數: ${arg}" >&2
            exit 2
            ;;
    esac
done

if [[ "${MODE}" == "full" ]] && { [[ -z "${DB_CHOICE}" ]] || [[ -z "${REDIS_CHOICE}" ]]; }; then
    echo "[FAIL] 完整模式須指定 <sqlserver|postgres> <redis|no-redis>" >&2
    exit 2
fi

WORK_DIR=""
API_PID=""
COMPOSE_STARTED=0
CURRENT_STEP="初始化"
ACTIVE_PROJECT_DIR=""

export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-tpl-6-$$}"
export SQL_PORT="${SQL_PORT:-13433}"
export POSTGRES_PORT="${POSTGRES_PORT:-13432}"
export REDIS_PORT="${REDIS_PORT:-13479}"
export REDIS_ADMIN_PORT="${REDIS_ADMIN_PORT:-13480}"
export SEQ_PORT="${SEQ_PORT:-13441}"
export API_PORT="${API_PORT:-13427}"

if [[ -n "$(docker ps -aq --filter "label=com.docker.compose.project=${COMPOSE_PROJECT_NAME}" 2>/dev/null || true)" ]]; then
    echo "[FAIL] 本機已存在 compose 專案 ${COMPOSE_PROJECT_NAME} 的容器，中止以避免誤刪" >&2
    exit 1
fi

stop_api_process_group() {
    if [[ -n "${API_PID}" ]] && kill -0 "${API_PID}" 2>/dev/null; then
        kill -TERM -- "-${API_PID}" 2>/dev/null || kill -TERM "${API_PID}" 2>/dev/null || true
        for _ in $(seq 1 10); do
            kill -0 "${API_PID}" 2>/dev/null || break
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

    if [[ "${COMPOSE_STARTED}" -eq 1 ]] && [[ -n "${ACTIVE_PROJECT_DIR}" ]] && [[ -d "${ACTIVE_PROJECT_DIR}" ]]; then
        (
            cd "${ACTIVE_PROJECT_DIR}"
            docker compose -p "${COMPOSE_PROJECT_NAME}" down -v --remove-orphans >/dev/null 2>&1 || true
        )
    fi

    if [[ -n "${WORK_DIR}" ]] && [[ -d "${WORK_DIR}" ]]; then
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

run_wait_quiet() {
    if [[ -x "${WAIT_QUIET_SCRIPT}" ]]; then
        timeout 60 "${WAIT_QUIET_SCRIPT}"
    fi
}

install_template_isolated() {
    local hive_dir="$1"
    step "於隔離目錄安裝範本 (${hive_dir})"
    if [[ ! -f "${TEMPLATE_DIR}/.template.config/template.json" ]]; then
        echo "[FAIL] 找不到範本定義檔 ${TEMPLATE_DIR}/.template.config/template.json（範本尚未建立）" >&2
        return 1
    fi
    timeout 60 dotnet new install "${TEMPLATE_DIR}" --debug:custom-hive "${hive_dir}"
}

generate_project() {
    local hive_dir="$1"
    local proj_name="$2"
    local db="$3"
    local redis_mode="$4"
    local out_dir="$5"
    local redis_flag="true"
    if [[ "${redis_mode}" == "no-redis" ]]; then
        redis_flag="false"
    fi

    step "產生專案 ${proj_name} (${db}, ${redis_mode})"
    timeout 60 dotnet new api-template \
        -n "${proj_name}" \
        --database "${db}" \
        --redis "${redis_flag}" \
        -o "${out_dir}" \
        --debug:custom-hive "${hive_dir}"
}

check_no_residue() {
    local out_dir="$1"
    local db="$2"
    local redis_mode="$3"

    step "檢查殘留與排除檔案 (${db}, ${redis_mode})"

    # 1. 不含 JobBank1111 任何變形（檔名與內容）
    if find "${out_dir}" \( -iname '*jobbank1111*' -o -iname '*job1111*' \) | grep -q .; then
        echo "[FAIL] 產出檔名或資料夾仍包含 JobBank1111/Job1111" >&2
        find "${out_dir}" \( -iname '*jobbank1111*' -o -iname '*job1111*' \) >&2
        return 1
    fi
    if rg -i -n "jobbank1111|job1111" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' >/dev/null 2>&1; then
        echo "[FAIL] 產出檔案內容仍包含 JobBank1111/Job1111" >&2
        rg -i -n "jobbank1111|job1111" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' | head -n 20 >&2
        return 1
    fi

    # 2. 不含不該帶的檔案
    for forbidden in ".archive" "health-check" "tree.md" ".scratch" ".template.config" "env/local.env"; do
        if [[ -e "${out_dir}/${forbidden}" ]]; then
            echo "[FAIL] 產出專案不應包含 ${forbidden}" >&2
            return 1
        fi
    done

    # 3. 不含未選資料庫殘留
    if [[ "${db}" == "sqlserver" ]]; then
        if [[ -d "${out_dir}/src/be" ]] && find "${out_dir}" -path '*/Migrations/Postgres*' | grep -q .; then
            echo "[FAIL] sqlserver 組合不應包含 Migrations/Postgres" >&2
            return 1
        fi
        if rg -i -n "Npgsql|Testcontainers\.PostgreSql|UseNpgsql|PostgresException|NpgsqlGenerateScript" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' >/dev/null 2>&1; then
            echo "[FAIL] sqlserver 組合仍含 PostgreSQL 殘留" >&2
            rg -i -n "Npgsql|Testcontainers\.PostgreSql|UseNpgsql|PostgresException|NpgsqlGenerateScript" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' | head -n 20 >&2
            return 1
        fi
        if grep -qE '^\s*postgres:' "${out_dir}/docker-compose.yml" 2>/dev/null; then
            echo "[FAIL] sqlserver 組合 docker-compose.yml 不應包含 postgres 服務" >&2
            return 1
        fi
    else
        if find "${out_dir}" -path '*/Migrations/SqlServer*' | grep -q .; then
            echo "[FAIL] postgres 組合不應包含 Migrations/SqlServer" >&2
            return 1
        fi
        if rg -i -n "EntityFrameworkCore\.SqlServer|Microsoft\.Data\.SqlClient|Testcontainers\.MsSql|UseSqlServer|SqlException|SqlServerGenerateScript" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' >/dev/null 2>&1; then
            echo "[FAIL] postgres 組合仍含 SQL Server 殘留" >&2
            rg -i -n "EntityFrameworkCore\.SqlServer|Microsoft\.Data\.SqlClient|Testcontainers\.MsSql|UseSqlServer|SqlException|SqlServerGenerateScript" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' | head -n 20 >&2
            return 1
        fi
        if grep -qE '^\s*mssql:' "${out_dir}/docker-compose.yml" 2>/dev/null; then
            echo "[FAIL] postgres 組合 docker-compose.yml 不應包含 mssql 服務" >&2
            return 1
        fi
    fi

    # 4. 不含未選 Redis 殘留
    if [[ "${redis_mode}" == "no-redis" ]]; then
        if rg -i -n "StackExchangeRedis|StackExchange\.Redis|Testcontainers\.Redis|RedisCacheProvider|CacheProviderRedisTest|SYS_REDIS_URL" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' >/dev/null 2>&1; then
            echo "[FAIL] no-redis 組合仍含 Redis 殘留" >&2
            rg -i -n "StackExchangeRedis|StackExchange\.Redis|Testcontainers\.Redis|RedisCacheProvider|CacheProviderRedisTest|SYS_REDIS_URL" "${out_dir}" --glob '!**/bin/**' --glob '!**/obj/**' | head -n 20 >&2
            return 1
        fi
        if grep -qE '^\s*(redis|redis-admin):' "${out_dir}/docker-compose.yml" 2>/dev/null; then
            echo "[FAIL] no-redis 組合 docker-compose.yml 不應包含 redis 服務" >&2
            return 1
        fi
    fi
}

build_zero_warnings() {
    local out_dir="$1"
    step "編譯 0 警告 (${out_dir})"
    local sln
    sln="$(find "${out_dir}/src/be" -maxdepth 1 -name '*.sln' | head -n 1)"
    if [[ -z "${sln}" ]]; then
        echo "[FAIL] 找不到 .sln 檔案" >&2
        return 1
    fi
    timeout 180 dotnet build "${sln}" --no-incremental -warnaserror
}

assert_tests_pass_nonempty() {
    local csproj="$1"
    local label="$2"
    local log_file
    log_file="$(mktemp "${WORK_DIR}/test-${label}.XXXXXX.log")"
    timeout 300 dotnet test "${csproj}" --no-build | tee "${log_file}"
    if ! grep -qE "Passed: *[1-9][0-9]*" "${log_file}"; then
        echo "[FAIL] ${label} 測試通過數須大於 0" >&2
        return 1
    fi
    if grep -qE "Failed: *[1-9][0-9]*" "${log_file}"; then
        echo "[FAIL] ${label} 有失敗測試" >&2
        return 1
    fi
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

verify_readme_quickstart() {
    local out_dir="$1"
    local db="$2"
    local redis_mode="$3"
    local db_name_lower="acme_shop_api"

    step "依產出專案 README 啟動並驗證健康檢查與會員 CRUD (${db}, ${redis_mode})"
    ACTIVE_PROJECT_DIR="${out_dir}"

    local readme_file="${out_dir}/README.md"
    if [[ ! -f "${readme_file}" ]]; then
        readme_file="${out_dir}/README.zh-TW.md"
    fi
    if [[ ! -f "${readme_file}" ]]; then
        echo "[FAIL] 產出專案缺少 README.md / README.zh-TW.md" >&2
        return 1
    fi

    local cmd_block
    cmd_block="$(extract_marked_block "${readme_file}" "quickstart:no-task")" || {
        echo "[FAIL] 產出專案 README 缺少 quickstart:no-task 標記區塊" >&2
        return 1
    }

    if [[ "${db}" == "sqlserver" ]]; then
        export SYS_DATABASE_CONNECTION_STRING="Server=localhost,${SQL_PORT};Database=${db_name_lower};User Id=SA;Password=pass@w0rd1~;TrustServerCertificate=True"
    else
        export SYS_DATABASE_CONNECTION_STRING="Host=localhost;Port=${POSTGRES_PORT};Database=${db_name_lower};Username=postgres;Password=postgres"
    fi
    if [[ "${redis_mode}" == "redis" ]]; then
        export SYS_REDIS_URL="localhost:${REDIS_PORT}"
    else
        unset SYS_REDIS_URL || true
    fi
    export SYS_SEQ_URL="http://localhost:${SEQ_PORT}"
    export ASPNETCORE_URLS="http://127.0.0.1:${API_PORT}"

    local run_script="${WORK_DIR}/run-readme.sh"
    printf '%s\n' '#!/usr/bin/env bash' 'set -euo pipefail' "${cmd_block}" >"${run_script}"
    chmod +x "${run_script}"

    run_wait_quiet
    COMPOSE_STARTED=1
    (
        cd "${out_dir}"
        setsid bash "${run_script}" >"${WORK_DIR}/api.log" 2>&1 &
        echo $! >"${WORK_DIR}/api.pid"
    )
    API_PID="$(cat "${WORK_DIR}/api.pid")"

    local ready=0
    local ready_body=""
    for _ in $(seq 1 180); do
        if curl -fsS "http://127.0.0.1:${API_PORT}/health/live" >/dev/null 2>&1 \
            && ready_body="$(curl -fsS "http://127.0.0.1:${API_PORT}/health/ready" 2>/dev/null)"; then
            if [[ "${ready_body}" == *'"status":"Healthy"'* ]]; then
                ready=1
                break
            fi
        fi
        if ! kill -0 "${API_PID}" 2>/dev/null; then
            cat "${WORK_DIR}/api.log" >&2 || true
            echo "[FAIL] API 行程提早結束" >&2
            return 1
        fi
        sleep 1
    done

    if [[ "${ready}" -ne 1 ]]; then
        cat "${WORK_DIR}/api.log" >&2 || true
        echo "[FAIL] /health/ready 逾時未就緒" >&2
        return 1
    fi

    if [[ "${redis_mode}" == "redis" ]] && [[ "${ready_body}" != *'"redis"'* ]]; then
        echo "[FAIL] redis 模式 /health/ready 應包含 redis 檢查: ${ready_body}" >&2
        return 1
    fi
    if [[ "${redis_mode}" == "no-redis" ]] && [[ "${ready_body}" == *'"redis"'* ]]; then
        echo "[FAIL] no-redis 模式 /health/ready 不應包含 redis 檢查: ${ready_body}" >&2
        return 1
    fi

    local email="tpl-verify-$(date +%s%N)@example.com"
    local code
    code="$(curl -sS -o "${WORK_DIR}/post.txt" -w "%{http_code}" \
        -X POST "http://127.0.0.1:${API_PORT}/api/v2/members" \
        -H "Content-Type: application/json" \
        -d "{\"email\":\"${email}\",\"name\":\"VerifyUser\",\"age\":25}")"
    if [[ "${code}" != "204" ]]; then
        cat "${WORK_DIR}/post.txt" >&2 || true
        echo "[FAIL] POST /api/v2/members 回傳 ${code}" >&2
        return 1
    fi

    local list_body
    list_body="$(curl -fsS "http://127.0.0.1:${API_PORT}/api/v2/members:offset" \
        -H "x-page-size: 20" -H "x-page-index: 0")"
    if [[ "${list_body}" != *"${email}"* ]]; then
        echo "[FAIL] 查詢會員未包含 ${email}: ${list_body}" >&2
        return 1
    fi
}

WORK_DIR="$(mktemp -d /tmp/verify-template.XXXXXX)"
HIVE_DIR="${WORK_DIR}/hive"
mkdir -p "${HIVE_DIR}"

install_template_isolated "${HIVE_DIR}"

if [[ "${MODE}" == "fast" ]]; then
    combos=()
    if [[ -n "${DB_CHOICE}" ]] && [[ -n "${REDIS_CHOICE}" ]]; then
        combos+=("${DB_CHOICE}:${REDIS_CHOICE}")
    else
        combos=("sqlserver:redis" "sqlserver:no-redis" "postgres:redis" "postgres:no-redis")
    fi

    for combo in "${combos[@]}"; do
        db="${combo%%:*}"
        redis_mode="${combo##*:}"
        out_dir="${WORK_DIR}/out-${db}-${redis_mode}"
        generate_project "${HIVE_DIR}" "Acme.Shop-Api" "${db}" "${redis_mode}" "${out_dir}"
        check_no_residue "${out_dir}" "${db}" "${redis_mode}"
        build_zero_warnings "${out_dir}"
    done

    # 快速模式額外驗證各種專案名稱（點號、連字號、數字開頭）
    for proj_name in "Acme.Shop" "my-app" "123App"; do
        out_dir="${WORK_DIR}/name-${proj_name}"
        generate_project "${HIVE_DIR}" "${proj_name}" "${DB_CHOICE:-sqlserver}" "${REDIS_CHOICE:-redis}" "${out_dir}"
        check_no_residue "${out_dir}" "${DB_CHOICE:-sqlserver}" "${REDIS_CHOICE:-redis}"
        build_zero_warnings "${out_dir}"
    done

    echo "[PASS] verify-template.sh fast 模式通過"
    exit 0
fi

# 完整模式
OUT_DIR="${WORK_DIR}/Acme.Shop-Api"
generate_project "${HIVE_DIR}" "Acme.Shop-Api" "${DB_CHOICE}" "${REDIS_CHOICE}" "${OUT_DIR}"
check_no_residue "${OUT_DIR}" "${DB_CHOICE}" "${REDIS_CHOICE}"
build_zero_warnings "${OUT_DIR}"

step "執行單元測試 (${DB_CHOICE}, ${REDIS_CHOICE})"
UNIT_CSPROJ="$(find "${OUT_DIR}/src/be" -name '*.Job.Test.csproj' | head -n 1)"
assert_tests_pass_nonempty "${UNIT_CSPROJ}" "unit"

step "執行整合測試 (${DB_CHOICE}, ${REDIS_CHOICE})"
run_wait_quiet
INT_CSPROJ="$(find "${OUT_DIR}/src/be" -name '*.Job.IntegrationTest.csproj' | head -n 1)"
assert_tests_pass_nonempty "${INT_CSPROJ}" "integration"

verify_readme_quickstart "${OUT_DIR}" "${DB_CHOICE}" "${REDIS_CHOICE}"
echo "[PASS] verify-template.sh (${DB_CHOICE}, ${REDIS_CHOICE}) 完整驗證通過"
