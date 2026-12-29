#!/usr/bin/env bash
set -euo pipefail

# 驗證 scripts/check.sh 本身是否能正確抓出各種失敗情境並讓正常副本通過
# 用法：
#   ./scripts/verify-checks.sh [fast|heavy|all|<case-name>]
#   預設執行 fast（不含吃重的 integration / quickstart / interrupt-cleanup）；吃重案例可單獨執行：
#   ./scripts/verify-checks.sh integration
#   ./scripts/verify-checks.sh quickstart
#   ./scripts/verify-checks.sh interrupt-cleanup

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MODE="${1:-fast}"
WORK_DIR=""
LOG_DIR=""
CURRENT_STEP="初始化"

cleanup() {
    local exit_code=$?
    if [[ -n "${WORK_DIR}" ]] && [[ -d "${WORK_DIR}" ]]; then
        rm -rf "${WORK_DIR}"
    fi
    if [[ -n "${LOG_DIR}" ]] && [[ -d "${LOG_DIR}" ]]; then
        rm -rf "${LOG_DIR}"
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
    git -C "${WORK_DIR}" checkout -B verify-checks --quiet "${CURRENT_COMMIT}"
    git -C "${WORK_DIR}" reset --hard --quiet "${CURRENT_COMMIT}"
    git -C "${WORK_DIR}" clean -fd --quiet
}

run_timed_case() {
    local name="$1"
    local fn="$2"
    local t0 t1
    t0="$(date +%s)"
    "${fn}"
    t1="$(date +%s)"
    echo "[TIME] ${name}: $((t1 - t0))s"
}

assert_check_passes() {
    local target="$1"
    local expected_pattern="${2:-}"
    local log_file="${LOG_DIR}/pass-${target}-${RANDOM}.log"
    if ! (cd "${WORK_DIR}" && ./scripts/check.sh "${target}") >"${log_file}" 2>&1; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] 正常副本執行 ./scripts/check.sh ${target} 應通過卻失敗" >&2
        return 1
    fi
    if [[ -n "${expected_pattern}" ]] && ! grep -qE "${expected_pattern}" "${log_file}"; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] ./scripts/check.sh ${target} 回傳 0，但輸出缺少預期證據 (${expected_pattern})" >&2
        return 1
    fi
    echo "[PASS] 正常副本 ./scripts/check.sh ${target} 通過"
}

assert_check_fails() {
    local target="$1"
    local expected_pattern="$2"
    local log_file="${LOG_DIR}/fail-${target}-${RANDOM}.log"
    local rc=0
    (cd "${WORK_DIR}" && ./scripts/check.sh "${target}") >"${log_file}" 2>&1 || rc=$?
    if [[ "${rc}" -eq 0 ]]; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] 故意破壞 (${target}) 應失敗卻回傳 0" >&2
        return 1
    fi
    if ! grep -qE "${expected_pattern}" "${log_file}"; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] ./scripts/check.sh ${target} 雖失敗 (exit=${rc})，但未比對到預期失敗原因 (${expected_pattern})" >&2
        return 1
    fi
    echo "[PASS] 故意破壞 ./scripts/check.sh ${target} 如預期失敗 (exit=${rc})"
}

case_check_scripts() {
    step "驗收腳本自我測試：壞的要被擋、正常的不可誤擋（假 dotnet／docker／API，不需容器）"
    reset_work_dir
    PYTHONDONTWRITEBYTECODE=1 timeout 300 python3 "${WORK_DIR}/scripts/test_checks.py"
}

case_clean_fast() {
    step "正常副本通過 fast 檢查（並驗證四項子檢查皆實際執行）"
    reset_work_dir
    mkdir -p "${WORK_DIR}/.scratch"
    printf '[ignored-broken](./does-not-exist-in-scratch.md)\n' >"${WORK_DIR}/.scratch/ignored.md"
    local log_file="${LOG_DIR}/pass-fast.log"
    if ! (cd "${WORK_DIR}" && ./scripts/check.sh fast) >"${log_file}" 2>&1; then
        cat "${log_file}" >&2 || true
        echo "[FAIL] 正常副本執行 fast 應通過卻失敗" >&2
        return 1
    fi
    local marker
    for marker in "links" "build" "unit" "vuln"; do
        if ! grep -qE "\[PASS\].*${marker}|===\s*${marker}\s*===" "${log_file}"; then
            cat "${log_file}" >&2 || true
            echo "[FAIL] fast 輸出未確認子檢查 ${marker} 有實際完成" >&2
            return 1
        fi
    done
    grep -qE "Passed!.*Total:" "${log_file}" || {
        cat "${log_file}" >&2 || true
        echo "[FAIL] fast 輸出缺少 dotnet test 實際執行紀錄" >&2
        return 1
    }
    echo "[PASS] 正常副本 fast 四項檢查皆實際執行並通過（且 .scratch/ 已排除）"
}

case_break_build() {
    step "故意弄壞編譯 -> build 應失敗"
    reset_work_dir
    local target_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Program.cs"
    printf '\nTHIS_IS_INVALID_CSHARP_SYNTAX_FOR_VERIFY_CHECKS;\n' >>"${target_file}"
    assert_check_fails "build" "Program\.cs\([0-9]+,[0-9]+\): error CS[0-9]+"
}

case_add_warning() {
    step "故意新增編譯警告（含快取後重編）-> build 應失敗"
    reset_work_dir
    local target_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Program.cs"
    printf '\n#warning verify-checks-intentional-warning\n' >>"${target_file}"
    assert_check_fails "build" "error CS1030:.*verify-checks-intentional-warning"

    # M3 防護：先不含 -warnaserror 編譯產生快取，再跑 check.sh build，確認 --no-incremental 仍會抓出既有警告
    (cd "${WORK_DIR}" && dotnet build dotnet-project-template/src/be/JobBank1111.Job.Management.sln >/dev/null 2>&1) || true
    assert_check_fails "build" "error CS1030:.*verify-checks-intentional-warning"
}

case_break_unit() {
    step "故意弄壞單元測試 -> unit 應失敗"
    reset_work_dir
    local test_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.Test/IntentionalFailureTest.cs"
    cat >"${test_file}" <<'EOF'
namespace JobBank1111.Job.Test.VerifyChecks;

public class IntentionalFailureTest
{
    [Xunit.Fact]
    public void Should_Fail_For_Verify_Checks()
    {
        Xunit.Assert.True(false, "verify-checks-intentional-unit-failure");
    }
}
EOF
    assert_check_fails "unit" "verify-checks-intentional-unit-failure"
}

case_break_link() {
    step "故意弄壞 Markdown 連結與錨點 -> links 應失敗並輸出檔名、行號與壞路徑"
    reset_work_dir
    printf '\n[verify-checks-broken-link](./non-existent-verify-checks-target.md)\n' >>"${WORK_DIR}/README.md"
    assert_check_fails "links" "README\.md:[0-9]+.*non-existent-verify-checks-target\.md"

    reset_work_dir
    printf '\n[verify-checks-broken-anchor](./README.zh-TW.md#non-existent-anchor-for-verify-checks)\n' >>"${WORK_DIR}/README.md"
    assert_check_fails "links" "README\.md:[0-9]+.*non-existent-anchor-for-verify-checks"
}

case_stale_redis() {
    step "TemplateRedis=false 不可編譯殘留的 *.Redis.feature.cs：正確寫法通過，沒排除或只排除根目錄皆應失敗"
    reset_work_dir
    local csproj="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/JobBank1111.Job.IntegrationTest.csproj"
    local fix='<Compile Remove="**\*.Redis.feature.cs" />'
    grep -qF "${fix}" "${csproj}" || { echo "[FAIL] csproj 找不到排除寫法 ${fix}" >&2; return 1; }
    assert_check_passes "build" "\[PASS\] build"

    local broken
    for broken in '' '<Compile Remove="*.Redis.feature.cs" />'; do
        reset_work_dir
        python3 -c '
import pathlib, sys
p = pathlib.Path(sys.argv[1])
p.write_bytes(p.read_bytes().replace(sys.argv[2].encode(), sys.argv[3].encode()))
' "${csproj}" "${fix}" "${broken}"
        assert_check_fails "build" "TemplateRedis=false 仍會編譯殘留"
    done
}

case_uncentralized_pkg() {
    step "故意在 csproj / props / targets 加入 Version/VersionOverride 或停用 CPM -> build 皆應失敗"
    local csproj="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.Test/JobBank1111.Job.Test.csproj"
    local be_dir="${WORK_DIR}/dotnet-project-template/src/be"

    # (1) 屬性 Version=
    reset_work_dir
    python3 -c '
import pathlib, re, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
new_txt, n = re.subn(r"(<PackageReference\s+Include=\"[^\"]+\")(\s*/>)", r"\1 Version=" + "\"99.99.99\"" + r"\2", txt, count=1)
assert n == 1, "無法插入 Version="
p.write_text(new_txt, encoding="utf-8")
' "${csproj}"
    assert_check_fails "build" "(Directory\.Packages\.props|Version=|NU1008)"

    # (2) 屬性 VersionOverride=（NuGet 預設不報 NU1008，須靠 check.sh 自檢攔截）
    reset_work_dir
    python3 -c '
import pathlib, re, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
new_txt, n = re.subn(r"(<PackageReference\s+Include=\"[^\"]+\")(\s*/>)", r"\1 VersionOverride=" + "\"99.99.99\"" + r"\2", txt, count=1)
assert n == 1, "無法插入 VersionOverride="
p.write_text(new_txt, encoding="utf-8")
' "${csproj}"
    assert_check_fails "build" "(Directory\.Packages\.props|VersionOverride)"

    # (3) 子元素 <Version>
    reset_work_dir
    python3 -c '
import pathlib, re, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
new_txt, n = re.subn(r"(<PackageReference\s+Include=\"[^\"]+\")\s*/>", r"\1><Version>99.99.99</Version></PackageReference>", txt, count=1)
assert n == 1, "無法插入 <Version>"
p.write_text(new_txt, encoding="utf-8")
' "${csproj}"
    assert_check_fails "build" "(Directory\.Packages\.props|<Version>|Version)"

    # (4) 子元素 <VersionOverride>
    reset_work_dir
    python3 -c '
import pathlib, re, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
new_txt, n = re.subn(r"(<PackageReference\s+Include=\"[^\"]+\")\s*/>", r"\1><VersionOverride>99.99.99</VersionOverride></PackageReference>", txt, count=1)
assert n == 1, "無法插入 <VersionOverride>"
p.write_text(new_txt, encoding="utf-8")
' "${csproj}"
    assert_check_fails "build" "(Directory\.Packages\.props|<VersionOverride>|VersionOverride)"

    # (5) Directory.Build.props 中的 VersionOverride
    reset_work_dir
    cat >"${be_dir}/Directory.Build.props" <<'EOF'
<Project>
  <ItemGroup>
    <PackageReference Update="xunit" VersionOverride="99.99.99" />
  </ItemGroup>
</Project>
EOF
    assert_check_fails "build" "(Directory\.Build\.props|VersionOverride)"

    # (6) Directory.Build.targets 中的 VersionOverride
    reset_work_dir
    cat >"${be_dir}/Directory.Build.targets" <<'EOF'
<Project>
  <ItemGroup>
    <PackageReference Update="xunit" VersionOverride="99.99.99" />
  </ItemGroup>
</Project>
EOF
    assert_check_fails "build" "(Directory\.Build\.targets|VersionOverride)"

    # (7) Directory.Packages.props 停用 ManagePackageVersionsCentrally
    reset_work_dir
    python3 -c '
import pathlib, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
assert "<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>" in txt
p.write_text(txt.replace("<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>", "<ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>"), encoding="utf-8")
' "${be_dir}/Directory.Packages.props"
    assert_check_fails "build" "ManagePackageVersionsCentrally"
}

case_vuln_mock() {
    step "漏洞檢查模擬：正常通過、High/Critical 失敗、來源失敗/problems/少專案皆失敗"
    reset_work_dir
    local fake_bin="${LOG_DIR}/fake-bin"
    mkdir -p "${fake_bin}"
    local real_dotnet
    real_dotnet="$(command -v dotnet)"

    cat >"${fake_bin}/dotnet" <<EOF
#!/usr/bin/env bash
if [[ "\$1" == "list" ]]; then
    python3 - "${WORK_DIR}/dotnet-project-template/src/be" "\${FAKE_VULN_MODE:-clean}" <<'PY'
import json, pathlib, sys

be_dir = pathlib.Path(sys.argv[1]).resolve()
mode = sys.argv[2]
csprojs = sorted(str(p.resolve()) for p in be_dir.rglob("*.csproj"))

if mode == "error":
    print("error: Unable to load the service index for source https://api.nuget.org/v3/index.json.", file=sys.stderr)
    sys.exit(1)

payload = {
    "version": 1,
    "parameters": "--vulnerable --include-transitive",
    "sources": ["https://api.nuget.org/v3/index.json"],
    "projects": [
        {
            "path": p,
            "frameworks": [
                {
                    "framework": "net10.0",
                    "topLevelPackages": [],
                    "transitivePackages": []
                }
            ]
        }
        for p in csprojs
    ]
}

if mode == "clean":
    pass
elif mode == "high":
    payload["projects"][0]["frameworks"][0]["transitivePackages"].append({
        "id": "Fake.Vuln.High",
        "resolvedVersion": "1.0.0",
        "vulnerabilities": [{"severity": "High", "advisoryurl": "https://github.com/advisories/GHSA-high-xxxx-xxxx"}]
    })
elif mode == "critical":
    payload["projects"][0]["frameworks"][0]["topLevelPackages"].append({
        "id": "Fake.Vuln.Critical",
        "resolvedVersion": "2.0.0",
        "vulnerabilities": [{"severity": "Critical", "advisoryurl": "https://github.com/advisories/GHSA-crit-xxxx-xxxx"}]
    })
elif mode == "problems":
    payload["problems"] = [{"level": "error", "text": "Unable to load the service index for source http://127.0.0.1:1/v3/index.json."}]
    payload["projects"] = []
elif mode == "partial":
    payload["projects"] = payload["projects"][:-1]
    payload["problems"] = [{"level": "warning", "text": "Partial source failure"}]
elif mode == "missing":
    payload["projects"] = payload["projects"][:-1]
elif mode == "nosources":
    payload["sources"] = []

print(json.dumps(payload))
PY
    exit \$?
fi
exec "${real_dotnet}" "\$@"
EOF
    chmod +x "${fake_bin}/dotnet"

    # 無漏洞（7 專案）-> 通過
    if ! (cd "${WORK_DIR}" && PATH="${fake_bin}:${PATH}" FAKE_VULN_MODE=clean ./scripts/check.sh vuln) >"${LOG_DIR}/vuln-clean.log" 2>&1; then
        cat "${LOG_DIR}/vuln-clean.log" >&2 || true
        echo "[FAIL] 模擬無漏洞時 vuln 應通過" >&2
        return 1
    fi

    local mode expected rc
    for mode in high critical error problems partial missing nosources; do
        rc=0
        (cd "${WORK_DIR}" && PATH="${fake_bin}:${PATH}" FAKE_VULN_MODE="${mode}" ./scripts/check.sh vuln) >"${LOG_DIR}/vuln-${mode}.log" 2>&1 || rc=$?
        if [[ "${rc}" -eq 0 ]]; then
            cat "${LOG_DIR}/vuln-${mode}.log" >&2 || true
            echo "[FAIL] 模擬 ${mode} 時 vuln 應失敗卻回傳 0" >&2
            return 1
        fi
        case "${mode}" in
            high) expected="Fake\.Vuln\.High.*High|High.*Fake\.Vuln\.High" ;;
            critical) expected="Fake\.Vuln\.Critical.*Critical|Critical.*Fake\.Vuln\.Critical" ;;
            error) expected="失敗|Unable to load" ;;
            problems) expected="problems|問題|Unable to load" ;;
            partial|missing) expected="漏掉|problems|問題" ;;
            nosources) expected="來源|sources" ;;
        esac
        if ! grep -qE "${expected}" "${LOG_DIR}/vuln-${mode}.log"; then
            cat "${LOG_DIR}/vuln-${mode}.log" >&2 || true
            echo "[FAIL] 模擬 ${mode} 失敗但未輸出預期訊息 (${expected})" >&2
            return 1
        fi
    done
    echo "[PASS] 漏洞檢查 8 種模擬情境皆符合預期"
}

case_unknown_target() {
    step "未知 target -> check.sh 應回傳非 0 並提示可用項目"
    reset_work_dir
    assert_check_fails "nonexistent-target" "(未知|Usage|用法|fast|all)"
}

case_break_quickstart() {
    step "故意破壞 README quickstart 區塊一致性 -> quickstart 應快速失敗"
    reset_work_dir
    python3 -c '
import pathlib, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
assert "task dev" in txt
p.write_text(txt.replace("task dev", "task broken-dev"), encoding="utf-8")
' "${WORK_DIR}/README.md"
    git -C "${WORK_DIR}" -c user.name="verify" -c user.email="verify@example.com" commit -am "break quickstart" --quiet --no-gpg-sign
    assert_check_fails "quickstart" "(不一致|quickstart:commands)"
}

case_workflow_contract() {
    step "靜態驗證 .github/workflows/ci.yml（SHA 釘選、唯讀權限、只呼叫 check.sh、觸發與 artifact）"
    reset_work_dir
    python3 - "${WORK_DIR}/.github/workflows/ci.yml" <<'PY'
import pathlib, re, sys

wf = pathlib.Path(sys.argv[1])
assert wf.is_file(), f"缺少 {wf}"
text = wf.read_text(encoding="utf-8")

# 1. 所有 uses: 必須固定 40 字元完整 commit SHA
uses_lines = re.findall(r"^\s*-?\s*uses:\s*(\S+)", text, re.M)
assert uses_lines, "workflow 中未找到任何 uses:"
for u in uses_lines:
    assert re.match(r"^[^@]+@[0-9a-f]{40}$", u), f"action 未固定到 40 字元 SHA: {u}"

# 2. 權限唯讀（不可出現 write）
assert re.search(r"permissions:\s*\n\s+contents:\s*read\b", text), "缺少 permissions: contents: read"
assert not re.search(r":\s*write\b|write-all", text), "workflow 不可要求任何 write 權限"

# 3. 每次 push 與 pull_request 皆觸發（不可把 push 限死在 main）
assert re.search(r"^\s*push\s*:", text, re.M), "缺少 push 觸發"
assert re.search(r"^\s*pull_request\s*:", text, re.M), "缺少 pull_request 觸發"
assert not re.search(r"push:\s*\n\s+branches:\s*\[?\s*main", text), "push 不應只限 main 分支（依主對話裁定每次 push 皆執行）"

# 4. 每個 job 的檢查指令只能透過 ./scripts/check.sh，不可直接散寫 dotnet build/test 或 check_links.py
for forbidden in [r"dotnet\s+build", r"dotnet\s+test", r"dotnet\s+list", r"check_links\.py", r"verify-quickstart\.sh"]:
    assert not re.search(forbidden, text), f"workflow 應透過 ./scripts/check.sh 呼叫，不應直接寫 {forbidden}"
for target in ["build", "unit", "links", "vuln", "integration", "quickstart"]:
    assert f"./scripts/check.sh {target}" in text, f"workflow 缺少 ./scripts/check.sh {target}"

# 5. 整合測試上傳失敗紀錄／產出物且保留 7 天
assert "actions/upload-artifact@" in text, "缺少整合測試 artifact 上傳"
assert re.search(r"retention-days:\s*7\b", text), "artifact 保留天數應為 7 天"

# 6. 彼此獨立的工作平行執行（不可有 needs: 串接）
assert not re.search(r"^\s*needs\s*:", text, re.M), "彼此獨立的 CI 工作應平行執行，不應設定 needs:"

print("[PASS] workflow 契約檢查通過")
PY
}

case_lock_behavior() {
    step "驗證吃重工作 flock 鎖檔行為（以獨立鎖檔與假指令驗證互斥等待）"
    reset_work_dir
    local lock_file="${LOG_DIR}/test-heavy.lock"
    local fake_bin="${LOG_DIR}/lock-bin"
    mkdir -p "${fake_bin}"
    cat >"${fake_bin}/dotnet" <<'EOF'
#!/usr/bin/env bash
echo "fake-dotnet-ran-at $(date +%s)"
exit 0
EOF
    chmod +x "${fake_bin}/dotnet"

    local t0 t1
    t0="$(date +%s)"
    (
        exec 9>"${lock_file}"
        flock -x 9
        sleep 2
    ) &
    local holder_pid=$!
    sleep 0.3

    (cd "${WORK_DIR}" && CHECK_LOCK_FILE="${lock_file}" PATH="${fake_bin}:${PATH}" ./scripts/check.sh integration) >"${LOG_DIR}/lock-test.log" 2>&1
    t1="$(date +%s)"
    wait "${holder_pid}"

    if (( t1 - t0 < 2 )); then
        echo "[FAIL] integration 未等待 flock 鎖釋放即完成 (elapsed=$((t1 - t0))s)" >&2
        return 1
    fi
    echo "[PASS] flock 鎖行為驗證通過 (elapsed=$((t1 - t0))s)"
}

case_integration() {
    step "吃重案例：正常副本與故意弄壞的整合測試 -> integration"
    reset_work_dir
    assert_check_passes "integration" "Passed!.*Total:"

    local test_file="${WORK_DIR}/dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/IntentionalIntegrationFailureTest.cs"
    cat >"${test_file}" <<'EOF'
namespace JobBank1111.Job.WebAPI.IntegrationTest.VerifyChecks;

public class IntentionalIntegrationFailureTest
{
    [Xunit.Fact]
    public void Should_Fail_For_Verify_Checks()
    {
        Xunit.Assert.True(false, "verify-checks-intentional-integration-failure");
    }
}
EOF
    assert_check_fails "integration" "verify-checks-intentional-integration-failure"
}

case_quickstart() {
    step "吃重案例：照 README 啟動驗證 -> quickstart"
    reset_work_dir
    export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-tpl-5-vq-$$}"
    export SQL_PORT="${SQL_PORT:-13333}"
    export REDIS_PORT="${REDIS_PORT:-13379}"
    export REDIS_ADMIN_PORT="${REDIS_ADMIN_PORT:-13380}"
    export SEQ_PORT="${SEQ_PORT:-13341}"
    export API_PORT="${API_PORT:-13327}"
    assert_check_passes "quickstart" "Quickstart 驗證成功"
}

case_interrupt_cleanup() {
    step "吃重案例：整合測試執行中 SIGKILL 強制中斷行程群組後，Ryuk 應依 session-id 清除本次建立的容器"
    reset_work_dir
    local before_file="${LOG_DIR}/containers-before.txt"
    docker ps -aq --filter "label=org.testcontainers=true" | sort >"${before_file}"

    # 以 setsid 在獨立 process group 啟動，確保後續可一次 SIGKILL 整個行程樹（含 testhost）
    setsid bash -c "cd \"${WORK_DIR}\" && ./scripts/check.sh integration" >"${LOG_DIR}/interrupt.log" 2>&1 &
    local test_pid=$!

    local session_id=""
    local cid image sid
    for _ in $(seq 1 90); do
        if ! kill -0 "${test_pid}" 2>/dev/null; then
            cat "${LOG_DIR}/interrupt.log" >&2 || true
            echo "[FAIL] 整合測試在偵測到業務容器前即結束" >&2
            return 1
        fi
        while IFS= read -r cid; do
            [[ -z "${cid}" ]] && continue
            image="$(docker inspect --format '{{.Config.Image}}' "${cid}" 2>/dev/null || true)"
            # 只認本範本 TestContainerFactory 使用的映像，避免把同機其他專案的 Testcontainers 當成本次建立的
            if [[ "${image}" != "mcr.microsoft.com/mssql/server:2022-CU17-ubuntu-22.04" && "${image}" != "redis:7.4-alpine" ]]; then
                continue
            fi
            sid="$(docker inspect --format '{{index .Config.Labels "org.testcontainers.session-id"}}' "${cid}" 2>/dev/null || true)"
            if [[ -n "${sid}" ]]; then
                session_id="${sid}"
                echo "[INFO] 偵測到業務容器 ${cid:0:12} (${image})，session-id=${session_id}"
                break
            fi
        done < <(comm -13 "${before_file}" <(docker ps -aq --filter "label=org.testcontainers=true" | sort))
        [[ -n "${session_id}" ]] && break
        sleep 1
    done

    if [[ -z "${session_id}" ]]; then
        kill -KILL -- "-${test_pid}" 2>/dev/null || kill -KILL "${test_pid}" 2>/dev/null || true
        wait "${test_pid}" 2>/dev/null || true
        echo "[FAIL] 90 秒內未偵測到帶 org.testcontainers.session-id 的業務容器啟動" >&2
        return 1
    fi

    # 強制結束整個行程群組（不對任何容器下 stop/rm，僅觀察 Ryuk 回收）
    kill -KILL -- "-${test_pid}" 2>/dev/null || kill -KILL "${test_pid}" 2>/dev/null || true
    wait "${test_pid}" 2>/dev/null || true

    local remaining=""
    for _ in $(seq 1 90); do
        remaining="$(docker ps -aq --filter "label=org.testcontainers.session-id=${session_id}")"
        [[ -z "${remaining}" ]] && break
        sleep 1
    done

    if [[ -n "${remaining}" ]]; then
        echo "[FAIL] 中斷測試 90 秒後 session-id=${session_id} 仍有未回收容器: ${remaining}" >&2
        return 1
    fi
    echo "[PASS] 強制中斷後 Testcontainers (Ryuk) 已自動清除 session-id=${session_id} 的所有容器"
}

step "1/2 建立暫存副本並檢查 scripts/check.sh 與 workflow 是否存在"
WORK_DIR="$(mktemp -d /tmp/verify-checks.XXXXXX)"
LOG_DIR="$(mktemp -d /tmp/verify-checks-logs.XXXXXX)"
CURRENT_COMMIT="$(git -C "${REPO_ROOT}" rev-parse HEAD)"
git clone --quiet "${REPO_ROOT}" "${WORK_DIR}"
git -C "${WORK_DIR}" checkout -B verify-checks --quiet "${CURRENT_COMMIT}"

if [[ ! -x "${WORK_DIR}/scripts/check.sh" ]]; then
    if [[ -f "${REPO_ROOT}/scripts/check.sh" ]]; then
        echo "[FAIL] scripts/check.sh 尚未提交或無執行權限（暫存副本缺少可執行的 scripts/check.sh）" >&2
    else
        echo "[FAIL] scripts/check.sh 尚未建立，無法執行驗證（預期紅燈）" >&2
    fi
    exit 1
fi

if [[ ! -f "${WORK_DIR}/.github/workflows/ci.yml" ]]; then
    echo "[FAIL] .github/workflows/ci.yml 尚未建立，無法執行驗證（預期紅燈）" >&2
    exit 1
fi

step "2/2 依模式 (${MODE}) 執行檢查驗證"
case "${MODE}" in
    fast)
        run_timed_case "check-scripts" case_check_scripts
        run_timed_case "clean-fast" case_clean_fast
        run_timed_case "break-build" case_break_build
        run_timed_case "add-warning" case_add_warning
        run_timed_case "break-unit" case_break_unit
        run_timed_case "break-link" case_break_link
        run_timed_case "stale-redis" case_stale_redis
        run_timed_case "uncentralized-pkg" case_uncentralized_pkg
        run_timed_case "vuln-mock" case_vuln_mock
        run_timed_case "unknown-target" case_unknown_target
        run_timed_case "break-quickstart" case_break_quickstart
        run_timed_case "workflow-contract" case_workflow_contract
        run_timed_case "lock-behavior" case_lock_behavior
        ;;
    heavy)
        run_timed_case "integration" case_integration
        run_timed_case "quickstart" case_quickstart
        run_timed_case "interrupt-cleanup" case_interrupt_cleanup
        ;;
    all)
        run_timed_case "check-scripts" case_check_scripts
        run_timed_case "clean-fast" case_clean_fast
        run_timed_case "break-build" case_break_build
        run_timed_case "add-warning" case_add_warning
        run_timed_case "break-unit" case_break_unit
        run_timed_case "break-link" case_break_link
        run_timed_case "stale-redis" case_stale_redis
        run_timed_case "uncentralized-pkg" case_uncentralized_pkg
        run_timed_case "vuln-mock" case_vuln_mock
        run_timed_case "unknown-target" case_unknown_target
        run_timed_case "break-quickstart" case_break_quickstart
        run_timed_case "workflow-contract" case_workflow_contract
        run_timed_case "lock-behavior" case_lock_behavior
        run_timed_case "integration" case_integration
        run_timed_case "quickstart" case_quickstart
        run_timed_case "interrupt-cleanup" case_interrupt_cleanup
        ;;
    check-scripts) run_timed_case "check-scripts" case_check_scripts ;;
    stale-redis) run_timed_case "stale-redis" case_stale_redis ;;
    clean-fast) run_timed_case "clean-fast" case_clean_fast ;;
    break-build) run_timed_case "break-build" case_break_build ;;
    add-warning) run_timed_case "add-warning" case_add_warning ;;
    break-unit) run_timed_case "break-unit" case_break_unit ;;
    break-link) run_timed_case "break-link" case_break_link ;;
    uncentralized-pkg) run_timed_case "uncentralized-pkg" case_uncentralized_pkg ;;
    vuln-mock) run_timed_case "vuln-mock" case_vuln_mock ;;
    unknown-target) run_timed_case "unknown-target" case_unknown_target ;;
    break-quickstart) run_timed_case "break-quickstart" case_break_quickstart ;;
    workflow-contract) run_timed_case "workflow-contract" case_workflow_contract ;;
    lock-behavior) run_timed_case "lock-behavior" case_lock_behavior ;;
    integration) run_timed_case "integration" case_integration ;;
    quickstart) run_timed_case "quickstart" case_quickstart ;;
    interrupt-cleanup) run_timed_case "interrupt-cleanup" case_interrupt_cleanup ;;
    *)
        echo "未知模式: ${MODE}（可用：fast|heavy|all|check-scripts|clean-fast|break-build|add-warning|break-unit|break-link|stale-redis|uncentralized-pkg|vuln-mock|unknown-target|break-quickstart|workflow-contract|lock-behavior|integration|quickstart|interrupt-cleanup）" >&2
        exit 2
        ;;
esac

echo "[PASS] verify-checks.sh (${MODE}) 全部驗證通過"
