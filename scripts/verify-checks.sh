#!/usr/bin/env bash
set -euo pipefail

# 驗證 scripts/check.sh 本身是否能正確抓出各種失敗情境並讓正常副本通過
# 用法：
#   ./scripts/verify-checks.sh [fast|heavy|all|<case-name>]
#   預設執行 fast（不含吃重的 integration / quickstart）；吃重案例可單獨執行：
#   ./scripts/verify-checks.sh integration
#   ./scripts/verify-checks.sh quickstart

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MODE="${1:-fast}"
WORK_DIR=""
CURRENT_STEP="初始化"

cleanup() {
    local exit_code=$?
    if [[ -n "${WORK_DIR}" ]] && [[ -d "${WORK_DIR}" ]]; then
        rm -rf "${WORK_DIR}"
    fi
    if [[ "${exit_code}" -ne 0 ]]; then
        echo "[FAIL] 驗證失敗於步驟: ${CURRENT_STEP} (exit=${exit_code})" >&2
    fi
    exit "${exit_code}"
}

trap 'exit 130' INT
trap 'exit 143' TERM
trap cleanup EXIT

step() {
    CURRENT_STEP="$1"
    echo "[VERIFY] ${CURRENT_STEP}"
}

reset_work_dir() {
    git -C "${WORK_DIR}" checkout -- .
    git -C "${WORK_DIR}" clean -fd --quiet
}

assert_check_passes() {
    local target="$1"
    local log_file="${WORK_DIR}/.verify-${target}.log"
    if ! (cd "${WORK_DIR}" && ./scripts/check.sh "${target}") >"${log_file}" 2>&1; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] 正常副本執行 ./scripts/check.sh ${target} 應通過卻失敗" >&2
        return 1
    fi
    echo "[PASS] 正常副本 ./scripts/check.sh ${target} 通過"
}

assert_check_fails() {
    local target="$1"
    local expected_keyword="$2"
    local log_file="${WORK_DIR}/.verify-fail-${target}.log"
    local rc=0
    (cd "${WORK_DIR}" && ./scripts/check.sh "${target}") >"${log_file}" 2>&1 || rc=$?
    if [[ "${rc}" -eq 0 ]]; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] 故意破壞 (${target}) 應失敗卻回傳 0" >&2
        return 1
    fi
    if ! grep -qiE "${expected_keyword}" "${log_file}"; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] ./scripts/check.sh ${target} 雖失敗 (exit=${rc})，但輸出未明確指出失敗項目 (${expected_keyword})" >&2
        return 1
    fi
    echo "[PASS] 故意破壞 ./scripts/check.sh ${target} 如預期失敗 (exit=${rc}) 且指出項目"
}

case_clean_fast() {
    step "正常副本通過 fast 檢查"
    reset_work_dir
    assert_check_passes "fast"
}

case_break_build() {
    step "故意弄壞編譯 -> build 應失敗"
    reset_work_dir
    local target_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Program.cs"
    printf '\nTHIS_IS_INVALID_CSHARP_SYNTAX_FOR_VERIFY_CHECKS;\n' >>"${target_file}"
    assert_check_fails "build" "(build|編譯|error CS)"
}

case_add_warning() {
    step "故意新增編譯警告 -> build 應失敗"
    reset_work_dir
    local target_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Program.cs"
    printf '\n#warning verify-checks-intentional-warning\n' >>"${target_file}"
    assert_check_fails "build" "(build|編譯|warning|CS1030)"
}

case_break_unit() {
    step "故意弄壞單元測試 -> unit 應失敗"
    reset_work_dir
    local test_file
    test_file="$(find "${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.Test" -maxdepth 2 -name '*Test.cs' | head -n 1)"
    if [[ -z "${test_file}" ]]; then
        echo "[FAIL] 找不到單元測試檔案" >&2
        return 1
    fi
    cat >>"${test_file}" <<'EOF'

namespace JobBank1111.Job.Test.VerifyChecks
{
    public class IntentionalFailureTest
    {
        [Xunit.Fact]
        public void Should_Fail_For_Verify_Checks()
        {
            Xunit.Assert.True(false, "verify-checks-intentional-unit-failure");
        }
    }
}
EOF
    assert_check_fails "unit" "(unit|單元|Failed|verify-checks-intentional-unit-failure)"
}

case_break_link() {
    step "故意弄壞 Markdown 連結 -> links 應失敗"
    reset_work_dir
    printf '\n[verify-checks-broken-link](./non-existent-verify-checks-target.md)\n' >>"${WORK_DIR}/README.md"
    assert_check_fails "links" "(links|連結|找不到檔案|non-existent-verify-checks-target)"
}

case_uncentralized_pkg() {
    step "故意使用未集中管理的套件版本 -> build 應失敗"
    reset_work_dir
    local csproj="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.Test/JobBank1111.Job.Test.csproj"
    python3 -c '
import pathlib, re, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
new_txt, n = re.subn(r"(<PackageReference\s+Include=\"[^\"]+\")(\s*/>)", r"\1 Version=\"99.99.99\"\2", txt, count=1)
if n == 0:
    new_txt, n = re.subn(r"(<PackageReference\s+Include=\"[^\"]+\"\s+Version=\"[^\"]+\")", r"\1 VersionOverride=\"99.99.99\"", txt, count=1)
if n == 0:
    sys.exit("無法在 csproj 插入未集中管理的版本屬性")
p.write_text(new_txt, encoding="utf-8")
' "${csproj}"
    assert_check_fails "build" "(build|Directory\.Packages\.props|集中|Version|NU1008)"
}

case_integration() {
    step "吃重案例：正常副本與故意弄壞的整合測試 -> integration"
    reset_work_dir
    assert_check_passes "integration"

    local test_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/ControllerDiContractTest.cs"
    cat >>"${test_file}" <<'EOF'

namespace JobBank1111.Job.WebAPI.IntegrationTest.VerifyChecks
{
    public class IntentionalIntegrationFailureTest
    {
        [Xunit.Fact]
        public void Should_Fail_For_Verify_Checks()
        {
            Xunit.Assert.True(false, "verify-checks-intentional-integration-failure");
        }
    }
}
EOF
    assert_check_fails "integration" "(integration|整合|Failed|verify-checks-intentional-integration-failure)"
}

case_quickstart() {
    step "吃重案例：照 README 啟動驗證 -> quickstart"
    reset_work_dir
    export COMPOSE_PROJECT_NAME="tpl-5-vq-$$"
    export SQL_PORT=13333
    export REDIS_PORT=13379
    export REDIS_ADMIN_PORT=13380
    export SEQ_PORT=13341
    export API_PORT=13327
    assert_check_passes "quickstart"
}

step "1/2 建立暫存副本並檢查 scripts/check.sh 是否存在"
WORK_DIR="$(mktemp -d /tmp/verify-checks.XXXXXX)"
CURRENT_COMMIT="$(git -C "${REPO_ROOT}" rev-parse HEAD)"
git clone --quiet "${REPO_ROOT}" "${WORK_DIR}"
git -C "${WORK_DIR}" checkout --quiet "${CURRENT_COMMIT}"

if [[ ! -x "${WORK_DIR}/scripts/check.sh" ]]; then
    if [[ -f "${REPO_ROOT}/scripts/check.sh" ]]; then
        echo "[FAIL] scripts/check.sh 尚未提交或無執行權限（暫存副本缺少可執行的 scripts/check.sh）" >&2
    else
        echo "[FAIL] scripts/check.sh 尚未建立，無法執行驗證（預期紅燈）" >&2
    fi
    exit 1
fi

step "2/2 依模式 (${MODE}) 執行檢查驗證"
case "${MODE}" in
    fast)
        case_clean_fast
        case_break_build
        case_add_warning
        case_break_unit
        case_break_link
        case_uncentralized_pkg
        ;;
    heavy)
        case_integration
        case_quickstart
        ;;
    all)
        case_clean_fast
        case_break_build
        case_add_warning
        case_break_unit
        case_break_link
        case_uncentralized_pkg
        case_integration
        case_quickstart
        ;;
    clean-fast) case_clean_fast ;;
    break-build) case_break_build ;;
    add-warning) case_add_warning ;;
    break-unit) case_break_unit ;;
    break-link) case_break_link ;;
    uncentralized-pkg) case_uncentralized_pkg ;;
    integration) case_integration ;;
    quickstart) case_quickstart ;;
    *)
        echo "未知模式: ${MODE}（可用：fast|heavy|all|clean-fast|break-build|add-warning|break-unit|break-link|uncentralized-pkg|integration|quickstart）" >&2
        exit 2
        ;;
esac

echo "[PASS] verify-checks.sh (${MODE}) 全部驗證通過"
