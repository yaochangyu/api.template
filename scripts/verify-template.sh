#!/usr/bin/env bash
set -euo pipefail

# 驗證 dotnet new 範本產出專案（支援 4 種資料庫 × Redis 組合與快速無容器模式）
# 用法：
#   ./scripts/verify-template.sh <sqlserver|postgres> <redis|no-redis> [--fast]
#   ./scripts/verify-template.sh --fast

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TEMPLATE_DIR="${REPO_ROOT}/dotnet-project-template"
# 選用：啟停容器前先執行的等待腳本（例如本機有其他吃資源的測試時），未設定時略過
WAIT_QUIET_SCRIPT="${WAIT_QUIET_SCRIPT:-}"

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

# 殘留掃描全部靠 rg；沒有它時掃描會靜默通過，所以直接失敗
if ! command -v rg >/dev/null 2>&1; then
    echo "[FAIL] 找不到 rg (ripgrep)，無法掃描產出殘留；請先安裝 ripgrep" >&2
    exit 1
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
    if [[ -n "${WAIT_QUIET_SCRIPT}" ]]; then
        timeout 960 "${WAIT_QUIET_SCRIPT}"
    fi
}

rg_scan() {
    rg --hidden --no-ignore --glob '!.git/**' --glob '!**/bin/**' --glob '!**/obj/**' --glob '!**/TestResults/**' "$@"
}

ensure_port_free() {
    local port="$1"
    if python3 - "$port" <<'PY'
import socket, sys
port = int(sys.argv[1])
for family, addr in ((socket.AF_INET, "127.0.0.1"), (socket.AF_INET6, "::1")):
    try:
        with socket.socket(family, socket.SOCK_STREAM) as s:
            s.settimeout(0.5)
            if s.connect_ex((addr, port)) == 0:
                sys.exit(1)
    except OSError:
        pass
PY
    then
        return 0
    fi
    echo "[FAIL] 本機通訊埠 ${port} 已被佔用，請改用未被佔用的埠號" >&2
    return 1
}

derive_db_name() {
    python3 - "$1" <<'PY'
import re, sys
s = re.sub(r'[^A-Za-z0-9]+', '_', sys.argv[1]).strip('_').lower()
if not s or s[0].isdigit():
    s = 'db_' + s
print(s)
PY
}

derive_compose_name() {
    python3 - "$1" <<'PY'
import re, sys
s = re.sub(r'[^A-Za-z0-9]+', '-', sys.argv[1]).strip('-').lower()
if not s or s[0].isdigit():
    s = 'app-' + s
print(s)
PY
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
    local proj_name="${4:-Acme.Shop-Api}"

    step "檢查殘留與排除檔案 (${proj_name}, ${db}, ${redis_mode})"

    # 1. 不含 JobBank1111 任何變形與預設寫死名稱（檔名與內容，含隱藏檔如 .refitter）
    if find "${out_dir}" \( -iname '*jobbank1111*' -o -iname '*job1111*' \) | grep -q .; then
        echo "[FAIL] 產出檔名或資料夾仍包含 JobBank1111/Job1111" >&2
        find "${out_dir}" \( -iname '*jobbank1111*' -o -iname '*job1111*' \) >&2
        return 1
    fi
    if rg_scan -i -n "jobbank1111|job1111|Database=Member\b|SecretMemberDb" "${out_dir}" >/dev/null 2>&1; then
        echo "[FAIL] 產出檔案內容仍包含 JobBank1111/Job1111/Database=Member/SecretMemberDb" >&2
        rg_scan -i -n "jobbank1111|job1111|Database=Member\b|SecretMemberDb" "${out_dir}" | head -n 20 >&2
        return 1
    fi

    # 2. 不得殘留未處理的條件指令
    if rg_scan -n '^\s*(#if\b|#else\b|#elif\b|#endif\b|<!--#if\b|<!--#else\b|<!--#endif\b)' "${out_dir}" >/dev/null 2>&1; then
        echo "[FAIL] 產出檔案仍含未處理的條件編譯指令" >&2
        rg_scan -n '^\s*(#if\b|#else\b|#elif\b|#endif\b|<!--#if\b|<!--#else\b|<!--#endif\b)' "${out_dir}" | head -n 20 >&2
        return 1
    fi

    # 3. 不含不該帶的檔案與目錄
    for forbidden in ".archive" "health-check" "tree.md" ".scratch" ".template.config" "env/local.env" ".github" "scripts" ".mcp.json" "env/.template-config.json"; do
        if [[ -e "${out_dir}/${forbidden}" ]]; then
            echo "[FAIL] 產出專案不應包含 ${forbidden}" >&2
            return 1
        fi
    done

    if find "${out_dir}" -name '*.feature.cs' | grep -q .; then
        echo "[FAIL] 產出專案不應包含建置產生的 *.feature.cs" >&2
        return 1
    fi
    if rg_scan -n "本範本|This template|TplOriginalName" "${out_dir}" >/dev/null 2>&1; then
        echo "[FAIL] 產出檔案仍以範本自稱或殘留佔位字串" >&2
        rg_scan -n "本範本|This template|TplOriginalName" "${out_dir}" >&2
        return 1
    fi
    check_format "${out_dir}"

    local title
    for readme in README.md README.zh-TW.md; do
        title="$(head -n 1 "${out_dir}/${readme}")"
        if [[ "${title}" != "# ${proj_name}" ]]; then
            echo "[FAIL] ${readme} 標題應為原始專案名稱 '${proj_name}'，實際: ${title}" >&2
            return 1
        fi
    done

    # 4. 不含未選資料庫殘留
    if [[ "${db}" == "sqlserver" ]]; then
        if [[ -d "${out_dir}/src/be" ]] && find "${out_dir}" -path '*/Migrations/Postgres*' | grep -q .; then
            echo "[FAIL] sqlserver 組合不應包含 Migrations/Postgres" >&2
            return 1
        fi
        if rg_scan -i -n "Npgsql|Testcontainers\.PostgreSql|UseNpgsql|IsNpgsql|PostgresException|NpgsqlGenerateScript|postgres|pg_indexes|pg_constraint|timestamptz|case_insensitive|npgsql" "${out_dir}" >/dev/null 2>&1; then
            echo "[FAIL] sqlserver 組合仍含 PostgreSQL 殘留" >&2
            rg_scan -i -n "Npgsql|Testcontainers\.PostgreSql|UseNpgsql|IsNpgsql|PostgresException|NpgsqlGenerateScript|postgres|pg_indexes|pg_constraint|timestamptz|case_insensitive|npgsql" "${out_dir}" | head -n 20 >&2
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
        if rg_scan -i -n "EntityFrameworkCore\.SqlServer|Microsoft\.Data\.SqlClient|Testcontainers\.MsSql|UseSqlServer|IsSqlServer|SqlException|SqlServerGenerateScript|mssql|sqlserver|sp_rename|sys\.indexes|DBCC CHECKIDENT|TrustServerCertificate|SQL\s*Server" "${out_dir}" >/dev/null 2>&1; then
            echo "[FAIL] postgres 組合仍含 SQL Server 殘留" >&2
            rg_scan -i -n "EntityFrameworkCore\.SqlServer|Microsoft\.Data\.SqlClient|Testcontainers\.MsSql|UseSqlServer|IsSqlServer|SqlException|SqlServerGenerateScript|mssql|sqlserver|sp_rename|sys\.indexes|DBCC CHECKIDENT|TrustServerCertificate|SQL\s*Server" "${out_dir}" | head -n 20 >&2
            return 1
        fi
        # 反向工程產出的 PostgreSQL 實體編譯不過，不得提供指令與說明
        if rg_scan -i -n "ef-codegen|反向工程|dbcontext scaffold" "${out_dir}" >/dev/null 2>&1; then
            echo "[FAIL] postgres 組合不應包含 ef-codegen（反向工程）指令或說明" >&2
            rg_scan -i -n "ef-codegen|反向工程|dbcontext scaffold" "${out_dir}" | head -n 20 >&2
            return 1
        fi
        if grep -qE '^\s*mssql:' "${out_dir}/docker-compose.yml" 2>/dev/null; then
            echo "[FAIL] postgres 組合 docker-compose.yml 不應包含 mssql 服務" >&2
            return 1
        fi
    fi

    # 5. 不含未選 Redis 殘留
    if [[ "${redis_mode}" == "no-redis" ]]; then
        if rg_scan -i -n "StackExchangeRedis|StackExchange\.Redis|Testcontainers\.Redis|RedisCacheProvider|CacheProviderRedisTest|SYS_REDIS_URL|RedisHealthCheck|AddStackExchangeRedisCache|redis-cli|redis-start|redis-admin|CacheProviderType|FLUSHDB|useRedis|redis" "${out_dir}" >/dev/null 2>&1; then
            echo "[FAIL] no-redis 組合仍含 Redis 殘留" >&2
            rg_scan -i -n "StackExchangeRedis|StackExchange\.Redis|Testcontainers\.Redis|RedisCacheProvider|CacheProviderRedisTest|SYS_REDIS_URL|RedisHealthCheck|AddStackExchangeRedisCache|redis-cli|redis-start|redis-admin|CacheProviderType|FLUSHDB|useRedis|redis" "${out_dir}" | head -n 20 >&2
            return 1
        fi
        if grep -qE '^\s*(redis|redis-admin):' "${out_dir}/docker-compose.yml" 2>/dev/null; then
            echo "[FAIL] no-redis 組合 docker-compose.yml 不應包含 redis 服務" >&2
            return 1
        fi
    fi
}

# 指南內容與連結；一次列出該組合的全部問題
check_guides() {
    local out_dir="$1"
    local db="$2"
    local redis_mode="$3"
    step "檢查產出專案的指南 (${db}, ${redis_mode})"
    PYTHONDONTWRITEBYTECODE=1 timeout 60 python3 "${REPO_ROOT}/scripts/check_guides.py" "${out_dir}" "${db}" "${redis_mode}"
}

# 範本引擎會判錯沒加括號的 `#if !X`（C# 編譯器正常，只有產出專案會壞）；掃描會隨範本產出的 .cs 原始碼
check_negated_conditions() {
    step "檢查 #if / #elif 的否定條件有加括號"
    python3 - "${TEMPLATE_DIR}" <<'PY'
import pathlib, re, sys

root = pathlib.Path(sys.argv[1])
skip = {"bin", "obj", "TestResults", ".scratch", ".template.config", "worktrees"}
bad = [
    f"{path.relative_to(root)}:{number} {line.strip()}"
    for path in sorted(root.rglob("*.cs"))
    if not path.name.endswith(".feature.cs") and not skip & set(path.relative_to(root).parts)
    for number, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1)
    if re.match(r"\s*#\s*(if|elif)\b\s*!", line)
]
if bad:
    print("[FAIL] 沒加括號的否定條件，請寫成 `#if (!X)`：", *bad, sep="\n  ", file=sys.stderr)
    sys.exit(1)
PY
}

# 條件區塊剝除後不得留下雙空行或獨立成行的分號（工具產生的檔案除外）
check_format() {
    python3 - "$1" <<'PY'
import pathlib, re, sys

root = pathlib.Path(sys.argv[1])
skip = {"bin", "obj", "TestResults", "AutoGenerated", "Migrations"}
suffixes = {".cs", ".csproj", ".props", ".md", ".yml", ".yaml", ".json", ".example", ".feature"}
bad = []
for path in sorted(root.rglob("*")):
    if not path.is_file() or path.suffix not in suffixes or skip & set(path.relative_to(root).parts):
        continue
    lines = path.read_text(encoding="utf-8-sig").splitlines()
    for number, line in enumerate(lines, 1):
        if number > 1 and not line.strip() and not lines[number - 2].strip():
            bad.append(f"{path.relative_to(root)}:{number} 雙空行")
        if re.fullmatch(r"\s*;\s*", line):
            bad.append(f"{path.relative_to(root)}:{number} 獨立分號")
if bad:
    print("[FAIL] 產出檔案格式問題：", *bad, sep="\n  ", file=sys.stderr)
    sys.exit(1)
PY
}

db_project_dir() {
    find "$1/src/be" -maxdepth 1 -type d -name '*.Job.DB' | head -n 1
}

run_ef() {
    local out_dir="$1"
    shift
    (
        cd "$(db_project_dir "${out_dir}")"
        env -u SYS_DATABASE_CONNECTION_STRING timeout 180 dotnet tool run dotnet-ef "$@" --context MemberDbContext
    )
}

# 連線字串直接取自產出專案的 env/local.env.example，格式錯誤在此即失敗
check_migrations() {
    local out_dir="$1"
    step "檢查 local.env.example 連線字串與 Migration 是否齊備 (${out_dir})"
    cp "${out_dir}/env/local.env.example" "${out_dir}/env/local.env"
    (cd "${out_dir}" && timeout 180 dotnet tool restore >/dev/null)
    # 連線字串無法解析時 dbcontext info 仍回傳 0，只在輸出中註明，所以兩者都要檢查
    if ! run_ef "${out_dir}" dbcontext info --no-build >"${WORK_DIR}/ef.log" 2>&1 \
        || grep -q "Failed creating connection" "${WORK_DIR}/ef.log"; then
        cat "${WORK_DIR}/ef.log" >&2
        echo "[FAIL] 無法以 env/local.env.example 的連線字串建立 DbContext" >&2
        return 1
    fi
    run_ef "${out_dir}" migrations has-pending-model-changes --no-build >"${WORK_DIR}/ef.log" 2>&1 || {
        cat "${WORK_DIR}/ef.log" >&2
        echo "[FAIL] 模型有尚未建立 Migration 的變更" >&2
        return 1
    }
    if grep -q "is older than that of the runtime" "${WORK_DIR}/ef.log"; then
        echo "[FAIL] dotnet-ef 工具版本落後於執行期 EF Core" >&2
        return 1
    fi
    rm -f "${out_dir}/env/local.env"
}

# 照產出 README 的指令新增欄位與 Migration（在副本上執行，不影響原產出）
check_documented_migration() {
    local source_dir="$1"
    local db="$2"
    local apply="$3"
    local out_dir="${WORK_DIR}/migration-${db}-${RANDOM}"
    local provider="SqlServer"
    [[ "${db}" == "postgres" ]] && provider="Postgres"

    step "依產出 README 新增欄位與 Migration (${db})"
    cp -r "${source_dir}" "${out_dir}"
    [[ -f "${out_dir}/env/local.env" ]] || cp "${out_dir}/env/local.env.example" "${out_dir}/env/local.env"

    local entity
    entity="$(find "${out_dir}/src/be" -path '*.Job.DB/Entities/Member.cs' | head -n 1)"
    python3 - "${entity}" <<'PY'
import pathlib, sys
path = pathlib.Path(sys.argv[1])
text = path.read_text(encoding="utf-8-sig")
head, _, tail = text.rpartition("}")
path.write_text(head + "    public string? Phone { get; set; }\n}" + tail, encoding="utf-8")
PY

    local block
    block="$(extract_marked_block "${out_dir}/README.md" "migration:add")" || {
        echo "[FAIL] 產出專案 README 缺少 migration:add 標記區塊" >&2
        return 1
    }
    if [[ "${apply}" != "apply" ]]; then
        block="$(grep -v 'database update' <<<"${block}")"
    fi
    (
        cd "${out_dir}"
        unset SYS_DATABASE_CONNECTION_STRING
        timeout 300 bash -euo pipefail -c "${block}"
    )
    if ! find "$(db_project_dir "${out_dir}")/Migrations/${provider}" -name '*_AddMemberPhone.cs' | grep -q .; then
        echo "[FAIL] 新的 Migration 未產生於 Migrations/${provider}" >&2
        return 1
    fi
    run_ef "${out_dir}" migrations has-pending-model-changes
}

build_must_reject() {
    local name="$1"
    local db="$2"
    local redis_mode="$3"
    local out_dir="${WORK_DIR}/bad-${RANDOM}${RANDOM}"
    local redis_flag="true"
    [[ "${redis_mode}" == "no-redis" ]] && redis_flag="false"

    step "不合法名稱須被攔截: '${name}'"
    timeout 60 dotnet new api-template --name="${name}" --database "${db}" --redis "${redis_flag}" \
        -o "${out_dir}" --debug:custom-hive "${HIVE_DIR}" >/dev/null
    local sln
    sln="$(find "${out_dir}/src/be" -maxdepth 1 -name '*.sln' | head -n 1)"
    local log="${WORK_DIR}/bad.log"
    if timeout 180 dotnet build "${sln}" >"${log}" 2>&1; then
        echo "[FAIL] 不合法名稱 '${name}' 竟然編譯成功" >&2
        return 1
    fi
    if ! grep -q "專案名稱.*不合法.*合法範例" "${log}"; then
        grep -E "error" "${log}" | head -n 10 >&2 || true
        echo "[FAIL] '${name}' 未出現自訂的名稱錯誤訊息" >&2
        return 1
    fi
    if grep -q "error CS" "${log}"; then
        echo "[FAIL] '${name}' 出現編譯器錯誤" >&2
        return 1
    fi
}

# 使用者日後自行新增的專案不受名稱檢查影響
check_user_projects() {
    local out_dir="$1"
    step "使用者自建專案可正常編譯"
    local name
    for name in my_worker my_custom.Infrastructure; do
        mkdir -p "${out_dir}/src/be/${name}"
        printf '%s\n' '<Project Sdk="Microsoft.NET.Sdk">' \
            '  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>' \
            '</Project>' >"${out_dir}/src/be/${name}/${name}.csproj"
        timeout 180 dotnet build "${out_dir}/src/be/${name}/${name}.csproj" -warnaserror
    done
}

check_vulnerabilities() {
    local out_dir="$1"
    step "產出專案套件漏洞掃描"
    local sln
    sln="$(find "${out_dir}/src/be" -maxdepth 1 -name '*.sln' | head -n 1)"
    timeout 180 dotnet list "${sln}" package --vulnerable --include-transitive --format json >"${WORK_DIR}/vuln.json"
    python3 - "${WORK_DIR}/vuln.json" <<'PY'
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8"))
if data.get("problems") or not data.get("sources") or not data.get("projects"):
    print(f"[FAIL] 漏洞查詢不完整: {data.get('problems')}", file=sys.stderr)
    sys.exit(1)
hits = [
    f"{p.get('id')} {p.get('resolvedVersion')}"
    for project in data["projects"]
    for framework in project.get("frameworks") or []
    for section in ("topLevelPackages", "transitivePackages")
    for p in framework.get(section) or []
    for v in p.get("vulnerabilities") or []
    if (v.get("severity") or "").lower() in ("high", "critical")
]
if hits:
    print("[FAIL] High / Critical 漏洞:", *sorted(set(hits)), sep="\n  ", file=sys.stderr)
    sys.exit(1)
PY
}

check_project_paths_and_env() {
    local out_dir="$1"
    local proj_name="$2"

    step "檢查 Taskfile / README 路徑與 local.env.example (${proj_name})"

    local expected_db expected_compose
    expected_db="$(derive_db_name "${proj_name}")"
    expected_compose="$(derive_compose_name "${proj_name}")"

    local env_file="${out_dir}/env/local.env.example"
    if [[ ! -f "${env_file}" ]]; then
        echo "[FAIL] 缺少 ${env_file}" >&2
        return 1
    fi
    if ! grep -qE "^COMPOSE_PROJECT_NAME=${expected_compose}$" "${env_file}"; then
        echo "[FAIL] ${env_file} 缺少預期 COMPOSE_PROJECT_NAME=${expected_compose}" >&2
        return 1
    fi
    if ! grep -qE "Database=${expected_db}(;|$)" "${env_file}"; then
        echo "[FAIL] ${env_file} 缺少預期 Database=${expected_db}" >&2
        return 1
    fi

    # README 要求連線字串與網址的埠號和同檔的 *_PORT 一致
    python3 - "${env_file}" <<'PY'
import pathlib, re, sys

text = pathlib.Path(sys.argv[1]).read_text(encoding="utf-8-sig")
values = dict(re.findall(r"^([A-Z_]+)=(.*?)\r?$", text, re.M))
pairs = [
    ("SQL_PORT", "SYS_DATABASE_CONNECTION_STRING", r"Server=localhost,(\d+);"),
    ("POSTGRES_PORT", "SYS_DATABASE_CONNECTION_STRING", r";Port=(\d+);"),
    ("REDIS_PORT", "SYS_REDIS_URL", r"localhost:(\d+)"),
    ("SEQ_PORT", "SYS_SEQ_URL", r"localhost:(\d+)"),
    ("API_PORT", "ASPNETCORE_URLS", r"localhost:(\d+)"),
]
for port_key, url_key, pattern in pairs:
    if port_key not in values:
        continue
    match = re.search(pattern, values.get(url_key, ""))
    if not match or match.group(1) != values[port_key]:
        print(f"[FAIL] {url_key} 的埠號與 {port_key}={values[port_key]} 不一致", file=sys.stderr)
        sys.exit(1)
PY

    python3 - "${out_dir}" <<'PY'
import pathlib, re, sys

out_dir = pathlib.Path(sys.argv[1])
targets = [out_dir / "Taskfile.yml", out_dir / "README.md", out_dir / "README.zh-TW.md"]
checked = 0
missing = []

pattern = re.compile(r'(?:src/be/[^\s"`\'<>]+\.(?:sln|csproj))')
for file in targets:
    if not file.is_file():
        continue
    text = file.read_text(encoding="utf-8")
    for match in pattern.findall(text):
        checked += 1
        candidate = out_dir / match
        if not candidate.is_file():
            missing.append(f"{file.name}: {match}")

if checked == 0:
    print("[FAIL] Taskfile.yml 與 README 內未找到任何 src/be/*.sln 或 *.csproj 路徑", file=sys.stderr)
    sys.exit(1)
if missing:
    print("[FAIL] Taskfile.yml 或 README 引用的專案路徑不存在：", file=sys.stderr)
    for m in missing:
        print(f"  {m}", file=sys.stderr)
    sys.exit(1)
PY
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
    local db="$3"
    local redis_mode="$4"
    local trx_dir="${WORK_DIR}/trx-${label}"
    mkdir -p "${trx_dir}"

    timeout 300 dotnet test "${csproj}" --no-build --results-directory "${trx_dir}" --logger "trx;LogFileName=results.trx"

    local trx_file="${trx_dir}/results.trx"
    if [[ ! -f "${trx_file}" ]]; then
        echo "[FAIL] ${label} 找不到測試報告 ${trx_file}" >&2
        return 1
    fi

    python3 - "${trx_file}" "${label}" "${db}" "${redis_mode}" <<'PY'
import sys
import xml.etree.ElementTree as ET

trx_path, label, db, redis_mode = sys.argv[1:5]
tree = ET.parse(trx_path)
root = tree.getroot()
ns = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}

counters = root.find(".//t:ResultSummary/t:Counters", ns)
if counters is None:
    print(f"[FAIL] {label} TRX 缺少 Counters", file=sys.stderr)
    sys.exit(1)

passed = int(counters.attrib.get("passed", "0"))
failed = int(counters.attrib.get("failed", "0"))
skipped = int(counters.attrib.get("notExecuted", "0"))

if failed != 0:
    print(f"[FAIL] {label} 有失敗測試 (failed={failed})", file=sys.stderr)
    sys.exit(1)
if skipped != 0:
    print(f"[FAIL] {label} 有被略過測試 (skipped={skipped})", file=sys.stderr)
    sys.exit(1)
if passed <= 0:
    print(f"[FAIL] {label} 測試通過數須大於 0", file=sys.stderr)
    sys.exit(1)

passed_names = [
    r.attrib.get("testName", "")
    for r in root.findall(".//t:UnitTestResult", ns)
    if r.attrib.get("outcome") == "Passed"
]

required = []
if label == "unit":
    required.append("寫讀快取資料_Json_Memory")
elif label == "integration":
    required.extend([
        "存在參照 Member 的外鍵資料表時仍可清除全部測試資料",
        "不相關的唯一索引衝突不回報為 Email 重複",
    ])
    if redis_mode == "redis":
        required.append("CacheProviderRedisTest")
    else:
        required.append("僅記憶體快取時_啟動與健康檢查及分頁查詢皆正常")

for req in required:
    if not any(req in name for name in passed_names):
        print(f"[FAIL] {label} ({db}, {redis_mode}) 必跑測試未通過或未執行：{req}", file=sys.stderr)
        sys.exit(1)

print(f"[INFO] {label} TRX 驗證通過：passed={passed}, failed={failed}, skipped={skipped}")
PY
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

verify_compose_health() {
    local out_dir="$1"
    local cid status expected
    local -a cids
    expected="$(cd "${out_dir}" && docker compose --env-file env/local.env config --services | wc -l)"
    mapfile -t cids < <(cd "${out_dir}" && docker compose -p "${COMPOSE_PROJECT_NAME}" ps -q)
    if [[ "${expected}" -le 0 ]] || [[ "${#cids[@]}" -ne "${expected}" ]]; then
        echo "[FAIL] Compose 容器數 ${#cids[@]} 與服務數 ${expected} 不符" >&2
        return 1
    fi
    for cid in "${cids[@]}"; do
        status="$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "${cid}")"
        if [[ "${status}" != "healthy" ]] && [[ "${status}" != "running" ]]; then
            echo "[FAIL] Compose 容器 ${cid:0:12} 狀態異常: ${status}" >&2
            return 1
        fi
    done
}

verify_readme_quickstart() {
    local out_dir="$1"
    local db="$2"
    local redis_mode="$3"
    step "依產出專案 README 啟動並驗證健康檢查與會員 CRUD (${db}, ${redis_mode})"
    ACTIVE_PROJECT_DIR="${out_dir}"

    ensure_port_free "${API_PORT}"
    ensure_port_free "${SEQ_PORT}"
    if [[ "${db}" == "sqlserver" ]]; then
        ensure_port_free "${SQL_PORT}"
    else
        ensure_port_free "${POSTGRES_PORT}"
    fi
    if [[ "${redis_mode}" == "redis" ]]; then
        ensure_port_free "${REDIS_PORT}"
        ensure_port_free "${REDIS_ADMIN_PORT}"
    fi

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

    # 只改產出專案 env/local.env 的埠號，連線字串格式沿用 local.env.example
    cp "${out_dir}/env/local.env.example" "${out_dir}/env/local.env"
    sed -i \
        -e "s/^SQL_PORT=.*/SQL_PORT=${SQL_PORT}/" \
        -e "s/^POSTGRES_PORT=.*/POSTGRES_PORT=${POSTGRES_PORT}/" \
        -e "s/^REDIS_PORT=.*/REDIS_PORT=${REDIS_PORT}/" \
        -e "s/^REDIS_ADMIN_PORT=.*/REDIS_ADMIN_PORT=${REDIS_ADMIN_PORT}/" \
        -e "s/^SEQ_PORT=.*/SEQ_PORT=${SEQ_PORT}/" \
        -e "s/^API_PORT=.*/API_PORT=${API_PORT}/" \
        -e "s/localhost,1433;/localhost,${SQL_PORT};/" \
        -e "s/;Port=5432;/;Port=${POSTGRES_PORT};/" \
        -e "s/localhost:6379/localhost:${REDIS_PORT}/" \
        -e "s/localhost:5341/localhost:${SEQ_PORT}/" \
        -e "s/localhost:9527/127.0.0.1:${API_PORT}/" \
        "${out_dir}/env/local.env"

    local run_script="${WORK_DIR}/run-readme.sh"
    printf '%s\n' '#!/usr/bin/env bash' 'set -euo pipefail' "${cmd_block}" >"${run_script}"
    chmod +x "${run_script}"

    run_wait_quiet
    COMPOSE_STARTED=1
    (
        cd "${out_dir}"
        unset SYS_DATABASE_CONNECTION_STRING SYS_REDIS_URL SYS_SEQ_URL ASPNETCORE_URLS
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

    verify_compose_health "${out_dir}"

    if [[ "${db}" == "sqlserver" ]] && [[ "${ready_body}" != *'"sqlserver"'* ]]; then
        echo "[FAIL] sqlserver 模式 /health/ready 應包含 sqlserver 檢查: ${ready_body}" >&2
        return 1
    fi
    if [[ "${db}" == "postgres" ]] && [[ "${ready_body}" != *'"postgres"'* ]]; then
        echo "[FAIL] postgres 模式 /health/ready 應包含 postgres 檢查: ${ready_body}" >&2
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

# 放在模式分支之前：--fast 與 CI 跑的完整模式都會執行
check_negated_conditions

install_template_isolated "${HIVE_DIR}"

if [[ "${MODE}" == "fast" ]]; then
    combos=()
    if [[ -n "${DB_CHOICE}" ]] && [[ -n "${REDIS_CHOICE}" ]]; then
        combos+=("${DB_CHOICE}:${REDIS_CHOICE}")
    else
        combos=("sqlserver:redis" "sqlserver:no-redis" "postgres:redis" "postgres:no-redis")
    fi

    # 秒級的指南檢查先跑完所有組合，再做需要編譯的檢查
    step "project-init 可獨立使用"
    guides_failed=0
    PYTHONDONTWRITEBYTECODE=1 python3 "${REPO_ROOT}/scripts/check_skill.py" "${REPO_ROOT}/.claude/skills/project-init" || guides_failed=1
    for combo in "${combos[@]}"; do
        db="${combo%%:*}"
        redis_mode="${combo##*:}"
        out_dir="${WORK_DIR}/guides-${db}-${redis_mode}"
        generate_project "${HIVE_DIR}" "Acme.Shop-Api" "${db}" "${redis_mode}" "${out_dir}"
        check_guides "${out_dir}" "${db}" "${redis_mode}" || guides_failed=1
    done
    if [[ "${guides_failed}" -ne 0 ]]; then
        CURRENT_STEP="指南檢查"
        exit 1
    fi

    for combo in "${combos[@]}"; do
        db="${combo%%:*}"
        redis_mode="${combo##*:}"
        out_dir="${WORK_DIR}/out-${db}-${redis_mode}"
        generate_project "${HIVE_DIR}" "Acme.Shop-Api" "${db}" "${redis_mode}" "${out_dir}"
        check_no_residue "${out_dir}" "${db}" "${redis_mode}" "Acme.Shop-Api"
        check_project_paths_and_env "${out_dir}" "Acme.Shop-Api"
        build_zero_warnings "${out_dir}"
        check_migrations "${out_dir}"
        check_documented_migration "${out_dir}" "${db}" "add-only"
    done

    bad_db="${DB_CHOICE:-sqlserver}"
    bad_redis="${REDIS_CHOICE:-redis}"
    for bad_name in "class" "System" "我的專案" "My App" "Acme.class.Shop" "Acme..Shop" \
        "Acme-" "ThisProjectNameIsWayTooLongAndExceedsFortyFiveCharacters"; do
        build_must_reject "${bad_name}" "${bad_db}" "${bad_redis}"
    done

    # 快速模式額外驗證各種專案名稱（點號、連字號、數字開頭）
    for proj_name in "Acme.Shop" "my-app" "123App" "my_app"; do
        out_dir="${WORK_DIR}/name-${proj_name}"
        generate_project "${HIVE_DIR}" "${proj_name}" "${DB_CHOICE:-sqlserver}" "${REDIS_CHOICE:-redis}" "${out_dir}"
        check_no_residue "${out_dir}" "${DB_CHOICE:-sqlserver}" "${REDIS_CHOICE:-redis}" "${proj_name}"
        check_project_paths_and_env "${out_dir}" "${proj_name}"
        build_zero_warnings "${out_dir}"
    done
    check_user_projects "${out_dir}"

    echo "[PASS] verify-template.sh fast 模式通過"
    exit 0
fi

# 完整模式
OUT_DIR="${WORK_DIR}/Acme.Shop-Api"
generate_project "${HIVE_DIR}" "Acme.Shop-Api" "${DB_CHOICE}" "${REDIS_CHOICE}" "${OUT_DIR}"
check_no_residue "${OUT_DIR}" "${DB_CHOICE}" "${REDIS_CHOICE}" "Acme.Shop-Api"
check_guides "${OUT_DIR}" "${DB_CHOICE}" "${REDIS_CHOICE}"
check_project_paths_and_env "${OUT_DIR}" "Acme.Shop-Api"
build_zero_warnings "${OUT_DIR}"
check_migrations "${OUT_DIR}"
check_vulnerabilities "${OUT_DIR}"
for bad_name in "class" "System" "我的專案"; do
    build_must_reject "${bad_name}" "${DB_CHOICE}" "${REDIS_CHOICE}"
done
cp -r "${OUT_DIR}" "${WORK_DIR}/user-projects"
check_user_projects "${WORK_DIR}/user-projects"

step "執行單元測試 (${DB_CHOICE}, ${REDIS_CHOICE})"
UNIT_CSPROJ="$(find "${OUT_DIR}/src/be" -name '*.Job.Test.csproj' | head -n 1)"
assert_tests_pass_nonempty "${UNIT_CSPROJ}" "unit" "${DB_CHOICE}" "${REDIS_CHOICE}"

step "執行整合測試 (${DB_CHOICE}, ${REDIS_CHOICE})"
run_wait_quiet
INT_CSPROJ="$(find "${OUT_DIR}/src/be" -name '*.Job.IntegrationTest.csproj' | head -n 1)"
assert_tests_pass_nonempty "${INT_CSPROJ}" "integration" "${DB_CHOICE}" "${REDIS_CHOICE}"

verify_readme_quickstart "${OUT_DIR}" "${DB_CHOICE}" "${REDIS_CHOICE}"
stop_api_process_group
check_documented_migration "${OUT_DIR}" "${DB_CHOICE}" "apply"
echo "[PASS] verify-template.sh (${DB_CHOICE}, ${REDIS_CHOICE}) 完整驗證通過"
