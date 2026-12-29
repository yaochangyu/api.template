#!/usr/bin/env bash
set -euo pipefail

# agent 實測收尾：停 API 行程 -> 移除本次的容器、網路、volume -> 刪目錄
# 用法：./scripts/cleanup-e2e.sh <E2E 目錄> [--keep-dir]（失敗要查原因時保留目錄與對話紀錄）
# 只認工作目錄位於 E2E 之下的 compose 容器，不用名稱猜，避免刪到同時在跑的別人的

E2E="$(cd "${1:?E2E 目錄}" && pwd -P)"
KEEP="${2:-}"
[[ "$(basename "${E2E}")" == tpl-7-e2e.* ]] || { echo "[FAIL] 只清理 tpl-7-e2e.* 目錄：${E2E}" >&2; exit 1; }
cd /

# 自己與祖先行程不算（可能正是在 E2E 底下的 shell 執行本腳本）
skip=" "
pid=$$
while [[ "${pid}" -gt 1 ]]; do
    skip+="${pid} "
    pid="$(awk '/^PPid:/{print $2}' "/proc/${pid}/status")"
done
running() {
    local proc id cwd
    for proc in /proc/[0-9]*; do
        id="${proc#/proc/}"
        [[ "${skip}" == *" ${id} "* || "${id}" == "${BASHPID}" ]] && continue
        cwd="$(readlink "${proc}/cwd" 2>/dev/null)" || continue
        [[ "${cwd}" == "${E2E}" || "${cwd}" == "${E2E}/"* ]] && echo "${id}"
    done
    return 0
}
targets="$(running)"
if [[ -n "${targets}" ]]; then
    kill -TERM ${targets} 2>/dev/null || true
    sleep 2
    targets="$(running)"
    [[ -z "${targets}" ]] || kill -KILL ${targets} 2>/dev/null || true
fi

mine=()
declare -A ours=() others=()
listing="$(timeout 60 docker ps -a --format '{{.ID}}|{{.Label "com.docker.compose.project"}}|{{.Label "com.docker.compose.project.working_dir"}}')"
while IFS='|' read -r id project dir; do
    [[ -n "${id}" && -n "${project}" ]] || continue
    if [[ "${dir}" == "${E2E}/"* ]]; then
        mine+=("${id}")
        ours["${project}"]=1
    else
        others["${project}"]=1
    fi
done <<<"${listing}"
[[ "${#mine[@]}" -eq 0 ]] || timeout 120 docker rm -f -v "${mine[@]}" >/dev/null

# agent 自己 down 過的專案已沒有容器，從本輪的 env/local.env 取名稱
while IFS= read -r envfile; do
    name="$(sed -n 's/^COMPOSE_PROJECT_NAME=//p' "${envfile}" | tail -1 | tr -cd 'a-z0-9_-')"
    [[ -z "${name}" ]] || ours["${name}"]=1
done < <(find "${E2E}" -type f -path '*/env/local.env' -not -path "${E2E}/source/*" -not -path "${E2E}/cache/*")

# 準備階段記下的既有 volume；同名專案之前 down 過留下的資料只能靠它辨認
before="${E2E}/volumes.before"
[[ -f "${before}" ]] || echo "[WARN] 沒有 ${before}，認不出哪些 volume 是原有的，不刪 volume"

for project in "${!ours[@]}"; do
    # 同名專案也在別處使用時，網路與 volume 可能是別人的
    [[ -z "${others[${project}]:-}" ]] || { echo "[WARN] ${project} 在別處也有容器，保留網路與 volume"; continue; }
    label="label=com.docker.compose.project=${project}"
    found="$(timeout 60 docker network ls -q --filter "${label}")"
    [[ -z "${found}" ]] || timeout 120 docker network rm ${found} >/dev/null
    if [[ -f "${before}" ]]; then
        found="$(timeout 60 docker volume ls -q --filter "${label}" | { grep -vxFf "${before}" || true; })"
        [[ -z "${found}" ]] || timeout 120 docker volume rm ${found} >/dev/null
    fi
    echo "[INFO] 已清理 compose 專案 ${project}"
done

if [[ "${KEEP}" == --keep-dir ]]; then
    echo "[INFO] 保留 ${E2E}"
else
    rm -rf "${E2E}"
fi
