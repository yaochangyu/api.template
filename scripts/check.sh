#!/usr/bin/env bash
set -euo pipefail

# 本機與 CI 共用的單一檢查進入點
# 用法：./scripts/check.sh <target>
#   target: build | unit | links | vuln | integration | quickstart | fast | all

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BE_DIR="${REPO_ROOT}/dotnet-project-template/src/be"
SLN_PATH="${BE_DIR}/JobBank1111.Job.Management.sln"
UNIT_CSPROJ="${BE_DIR}/JobBank1111.Job.Test/JobBank1111.Job.Test.csproj"
INTEGRATION_CSPROJ="${BE_DIR}/JobBank1111.Job.IntegrationTest/JobBank1111.Job.IntegrationTest.csproj"
CHECK_LOCK_FILE="${CHECK_LOCK_FILE:-/tmp/api-template-heavy-check.lock}"

usage() {
    cat <<'EOF' >&2
用法: ./scripts/check.sh <target>
可用項目:
  links        Markdown 相對連結與錨點檢查
  build        檢查 Directory.Packages.props 集中管理並以 -warnaserror 編譯
  unit         執行單元測試
  vuln         檢查 NuGet 相依套件 High / Critical 漏洞（查詢失敗亦視為失敗）
  integration  執行整合測試（使用 flock 互斥鎖）
  quickstart   執行 verify-quickstart.sh（使用 flock 互斥鎖）
  fast         依序執行 links -> build -> unit -> vuln
  all          依序執行 fast -> integration -> quickstart
EOF
}

check_central_packages() {
    local props_file="${BE_DIR}/Directory.Packages.props"
    if [[ ! -f "${props_file}" ]]; then
        echo "[FAIL] 缺少集中套件版本管理檔 ${props_file}" >&2
        return 1
    fi

    python3 - "${BE_DIR}" "${props_file}" <<'PY'
import pathlib, re, sys
import xml.etree.ElementTree as ET

be_dir = pathlib.Path(sys.argv[1])
props_file = pathlib.Path(sys.argv[2])

props_tree = ET.parse(props_file)
cpm_enabled = any(
    (elem.text or "").strip().lower() == "true"
    for elem in props_tree.findall(".//ManagePackageVersionsCentrally")
)
if not cpm_enabled:
    print(f"[FAIL] {props_file} 未啟用 ManagePackageVersionsCentrally=true", file=sys.stderr)
    sys.exit(1)

violations = []
for csproj in sorted(be_dir.rglob("*.csproj")):
    tree = ET.parse(csproj)
    for pkg in tree.findall(".//PackageReference"):
        for attr in ("Version", "VersionOverride"):
            if attr in pkg.attrib:
                include = pkg.attrib.get("Include", "(unknown)")
                rel = csproj.relative_to(be_dir)
                violations.append(
                    f"{rel}: PackageReference '{include}' 不可使用 {attr}='{pkg.attrib[attr]}'，請統一在 Directory.Packages.props 管理"
                )

if violations:
    for v in violations:
        print(f"[FAIL] {v}", file=sys.stderr)
    sys.exit(1)
PY
}

run_links() {
    echo "=== links ==="
    python3 "${REPO_ROOT}/scripts/check_links.py" "${REPO_ROOT}"
    echo "[PASS] links"
}

run_build() {
    echo "=== build ==="
    check_central_packages
    dotnet build "${SLN_PATH}" --no-incremental -warnaserror /p:NuGetAuditLevel=high
    echo "[PASS] build"
}

run_unit() {
    echo "=== unit ==="
    local extra_args=()
    if [[ "${UNIT_NO_BUILD:-0}" -eq 1 ]]; then
        extra_args+=(--no-build)
    fi
    dotnet test "${UNIT_CSPROJ}" "${extra_args[@]}"
    echo "[PASS] unit"
}

run_vuln() {
    echo "=== vuln ==="
    local vuln_output
    local rc=0
    vuln_output="$(dotnet list "${SLN_PATH}" package --vulnerable --include-transitive 2>&1)" || rc=$?
    printf '%s\n' "${vuln_output}"
    if [[ "${rc}" -ne 0 ]]; then
        echo "[FAIL] vuln 查詢來源失敗 (exit=${rc})，不可視為通過" >&2
        return "${rc}"
    fi

    python3 - "${vuln_output}" <<'PY'
import re, sys

output = sys.argv[1]
high_or_critical = []
for line in output.splitlines():
    # 格式：> PackageName  Resolved  Severity  AdvisoryURL
    if re.match(r"^\s*>\s+\S+", line) and re.search(r"\b(High|Critical)\b", line):
        high_or_critical.append(line.strip())

if high_or_critical:
    print("[FAIL] 偵測到 High / Critical 套件漏洞：", file=sys.stderr)
    for item in high_or_critical:
        print(f"  {item}", file=sys.stderr)
    sys.exit(1)
PY
    echo "[PASS] vuln"
}

run_with_heavy_lock() {
    local lock_dir
    lock_dir="$(dirname "${CHECK_LOCK_FILE}")"
    mkdir -p "${lock_dir}"
    (
        exec 9>"${CHECK_LOCK_FILE}"
        flock -x 9
        "$@"
    )
}

run_integration_inner() {
    dotnet test "${INTEGRATION_CSPROJ}" --logger "trx;LogFileName=integration-results.trx"
}

run_integration() {
    echo "=== integration ==="
    run_with_heavy_lock run_integration_inner
    echo "[PASS] integration"
}

run_quickstart_inner() {
    "${REPO_ROOT}/scripts/verify-quickstart.sh"
}

run_quickstart() {
    echo "=== quickstart ==="
    run_with_heavy_lock run_quickstart_inner
    echo "[PASS] quickstart"
}

TARGET="${1:-}"
if [[ -z "${TARGET}" ]]; then
    usage
    exit 2
fi

case "${TARGET}" in
    links)
        run_links
        ;;
    build)
        run_build
        ;;
    unit)
        run_unit
        ;;
    vuln)
        run_vuln
        ;;
    integration)
        run_integration
        ;;
    quickstart)
        run_quickstart
        ;;
    fast)
        run_links
        run_build
        UNIT_NO_BUILD=1 run_unit
        run_vuln
        echo "[PASS] fast"
        ;;
    all)
        run_links
        run_build
        UNIT_NO_BUILD=1 run_unit
        run_vuln
        run_integration
        run_quickstart
        echo "[PASS] all"
        ;;
    *)
        echo "[FAIL] 未知檢查項目: ${TARGET}" >&2
        usage
        exit 2
        ;;
esac
