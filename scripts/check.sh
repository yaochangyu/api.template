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
import pathlib, sys
import xml.etree.ElementTree as ET

be_dir = pathlib.Path(sys.argv[1]).resolve()
props_file = pathlib.Path(sys.argv[2]).resolve()

props_tree = ET.parse(props_file)
cpm_enabled = any(
    elem.tag.split("}")[-1] == "ManagePackageVersionsCentrally"
    and (elem.text or "").strip().lower() == "true"
    for elem in props_tree.iter()
)
if not cpm_enabled:
    print(f"[FAIL] {props_file} 未啟用 ManagePackageVersionsCentrally=true", file=sys.stderr)
    sys.exit(1)

violations = []
for msbuild_file in sorted(
    p for p in be_dir.rglob("*")
    if p.is_file()
    and p.suffix.lower() in (".csproj", ".props", ".targets")
    and p.resolve() != props_file
    and not any(part in ("bin", "obj") for part in p.parts)
):
    rel = msbuild_file.relative_to(be_dir)
    tree = ET.parse(msbuild_file)
    for elem in tree.iter():
        tag = elem.tag.split("}")[-1]
        if tag == "ManagePackageVersionsCentrally" and (elem.text or "").strip().lower() == "false":
            violations.append(f"{rel}: 不可在 Directory.Packages.props 以外停用 ManagePackageVersionsCentrally")
        if tag == "PackageReference":
            pkg_id = elem.attrib.get("Include") or elem.attrib.get("Update") or "(unknown)"
            for attr in ("Version", "VersionOverride"):
                if attr in elem.attrib:
                    violations.append(
                        f"{rel}: PackageReference '{pkg_id}' 不可使用屬性 {attr}='{elem.attrib[attr]}'，請統一在 Directory.Packages.props 管理"
                    )
            for child in elem:
                ctag = child.tag.split("}")[-1]
                if ctag in ("Version", "VersionOverride"):
                    violations.append(
                        f"{rel}: PackageReference '{pkg_id}' 不可使用子元素 <{ctag}>，請統一在 Directory.Packages.props 管理"
                    )

if violations:
    for v in violations:
        print(f"[FAIL] {v}", file=sys.stderr)
    sys.exit(1)
PY
}

# 切換 TemplateRedis 後，目錄裡殘留的 *.Redis.feature.cs 不可被編譯（只做 MSBuild 求值，不編譯）
check_stale_redis_features() {
    local project="JobBank1111.Job.IntegrationTest" tmp redis items rc=0
    tmp="$(mktemp -d)"
    # 假檔放子資料夾：真正的產生檔都在子資料夾，只排除專案根目錄的寫法必須被擋下
    mkdir -p "${tmp}/${project}/Sub"
    cp "${BE_DIR}/Directory.Build.props" "${tmp}/"
    cp "${INTEGRATION_CSPROJ}" "${tmp}/${project}/"
    touch "${tmp}/${project}/Sub/Keep.feature.cs" "${tmp}/${project}/Sub/Stale.Redis.feature.cs"
    for redis in true false; do
        if ! items="$(dotnet msbuild "${tmp}/${project}/${project}.csproj" -getItem:Compile "-p:TemplateRedis=${redis}")" \
            || [[ "${items}" != *'/Keep.feature.cs"'* ]]; then
            echo "[FAIL] 無法取得 TemplateRedis=${redis} 的編譯清單" >&2
            rc=1
        elif [[ "${redis}" == "true" && "${items}" != *'/Stale.Redis.feature.cs"'* ]]; then
            echo "[FAIL] TemplateRedis=true 漏編 *.Redis.feature.cs" >&2
            rc=1
        elif [[ "${redis}" == "false" && "${items}" == *'/Stale.Redis.feature.cs"'* ]]; then
            echo "[FAIL] TemplateRedis=false 仍會編譯殘留的 *.Redis.feature.cs" >&2
            rc=1
        fi
    done
    rm -rf "${tmp}"
    return "${rc}"
}

run_links() {
    echo "=== links ==="
    python3 "${REPO_ROOT}/scripts/check_links.py" "${REPO_ROOT}"
    PYTHONDONTWRITEBYTECODE=1 python3 "${REPO_ROOT}/scripts/check_skill.py" "${REPO_ROOT}/.claude/skills/project-init"
    python3 "${REPO_ROOT}/scripts/check_agents.py" "${REPO_ROOT}"
    echo "[PASS] links"
}

run_build() {
    echo "=== build ==="
    check_central_packages
    check_stale_redis_features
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
    local json_file err_file rc=0
    json_file="$(mktemp)"
    err_file="$(mktemp)"
    trap 'rm -f "${json_file}" "${err_file}"' RETURN
    dotnet list "${SLN_PATH}" package --vulnerable --include-transitive --format json >"${json_file}" 2>"${err_file}" || rc=$?
    if [[ -s "${err_file}" ]]; then
        cat "${err_file}" >&2
    fi
    if [[ "${rc}" -ne 0 ]]; then
        echo "[FAIL] vuln 查詢來源失敗 (exit=${rc})，不可視為通過" >&2
        return "${rc}"
    fi

    python3 - "${BE_DIR}" "${json_file}" <<'PY'
import json, pathlib, sys

be_dir = pathlib.Path(sys.argv[1]).resolve()
raw = pathlib.Path(sys.argv[2]).read_text(encoding="utf-8")
try:
    data = json.loads(raw)
except json.JSONDecodeError as exc:
    print(f"[FAIL] vuln 輸出不是合法 JSON：{exc}\n{raw[:500]}", file=sys.stderr)
    sys.exit(1)

problems = data.get("problems") or []
if problems:
    print("[FAIL] vuln 執行出現 problems（來源失敗／部分來源失敗／還原失敗）：", file=sys.stderr)
    for p in problems:
        print(f"  [{p.get('level')}] {p.get('text')}", file=sys.stderr)
    sys.exit(1)

sources = data.get("sources") or []
if not sources:
    print("[FAIL] vuln 未使用任何 NuGet 來源 (sources 為空)", file=sys.stderr)
    sys.exit(1)

expected = {p.resolve() for p in be_dir.rglob("*.csproj")}
actual = {pathlib.Path(p["path"]).resolve() for p in data.get("projects") or [] if "path" in p}
missing = expected - actual
if missing:
    print(f"[FAIL] vuln 漏掉 {len(missing)} 個專案：{sorted(str(p) for p in missing)}", file=sys.stderr)
    sys.exit(1)

hits = []
for proj in data.get("projects") or []:
    proj_name = pathlib.Path(proj["path"]).name
    for fw in proj.get("frameworks") or []:
        for section in ("topLevelPackages", "transitivePackages"):
            for pkg in fw.get(section) or []:
                for v in pkg.get("vulnerabilities") or []:
                    sev = (v.get("severity") or "").strip()
                    if sev.lower() in ("high", "critical"):
                        hits.append(f"{proj_name}: {pkg.get('id')} {pkg.get('resolvedVersion')} [{sev}] {v.get('advisoryurl')}")

if hits:
    print("[FAIL] 偵測到 High / Critical 套件漏洞：", file=sys.stderr)
    for h in hits:
        print(f"  {h}", file=sys.stderr)
    sys.exit(1)

print(f"[INFO] vuln 已檢查 {len(actual)} 個專案，0 個 High/Critical 漏洞")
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
