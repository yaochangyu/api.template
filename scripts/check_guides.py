#!/usr/bin/env python3
"""檢查 dotnet new 產出專案內的指南（不需 Docker、不需編譯）。

用法：check_guides.py <產出目錄> <sqlserver|postgres> <redis|no-redis>
一次列出全部問題。
"""

import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile

from check_skill import frontmatter_errors

# 新專案要帶的 skill；.claude 底下只允許這些（調整清單時改這裡）
SKILLS = (
    "api-development",
    "handler",
    "repository-design",
    "error-handling",
    "middleware",
    "ef-core",
    "caching-strategy",
    "bdd-testing",
)
ROOT_GUIDES = ("CLAUDE.md", "CODING_STANDARDS.md")

# 歷史文件、計畫、測試報告、個人設定
FORBIDDEN_FILES = re.compile(
    r"(^|/)(\.archive|health-check|\.scratch)(/|$)"
    r"|(^|/)settings(\.local)?\.json$"
    r"|(^|/)[^/]*(test-report|test-plan|[.-]plan)[^/]*\.md$"
    r"|(^|/)(tree\.md|FileResolver\.js)$",
    re.I,
)
# 只在範本 repo 成立的說明
REPO_ONLY = re.compile(
    r"api[.-]template|yaochangyu|dotnet-project-template|範本 ?repo|本範本|FileResolver"
    r"|verify-template|scripts/check\.sh"
)
# 產出檢查既有的殘留掃描之外，指南特有的「不成立說明」
NOT_TRUE = {
    "no-redis": re.compile(r"L1\s*\+\s*L2|L2 快取|redis", re.I),
    "postgres": re.compile(r"nvarchar|ONLINE = ON|\b2601\b|\b2627\b|SqlException|SQL\s*Server", re.I),
    "sqlserver": re.compile(r"postgres|npgsql|CONCURRENTLY", re.I),
}
TASK_USE = re.compile(r"(?:^\s*|`|\$\s+|&&\s*)task[ \t]+([a-z][a-z0-9-]*)")
PATH_USE = re.compile(r"(?<![\w./-])((?:src/be|docs?|env|k8s|\.claude)/[^\s`\"'()<>\[\]|，。、；：（）]*)")
CS_USE = re.compile(r"`([^`\s/{}<>*]+\.cs)`")


def main() -> int:
    out = pathlib.Path(sys.argv[1]).resolve()
    db, redis = sys.argv[2], sys.argv[3]
    errors: list[str] = []

    files = sorted(
        p.relative_to(out).as_posix()
        for p in out.rglob("*")
        if p.is_file() and not {"bin", "obj", "TestResults", ".git"} & set(p.relative_to(out).parts)
    )
    present = set(files)

    for name in ROOT_GUIDES:
        if name not in present:
            errors.append(f"缺少 {name}")
    for skill in SKILLS:
        path = f".claude/skills/{skill}/SKILL.md"
        if path not in present:
            errors.append(f"缺少 {path}")
        else:
            errors += [f"{path} {e}" for e in frontmatter_errors(out / path)]

    allowed = tuple(f".claude/skills/{s}/" for s in SKILLS)
    for f in files:
        if f.startswith(".claude/") and not f.startswith(allowed):
            errors.append(f"不應帶入 {f}")
        elif FORBIDDEN_FILES.search(f):
            errors.append(f"不應帶入 {f}")

    taskfile = (out / "Taskfile.yml").read_text(encoding="utf-8-sig")
    tasks = set(re.findall(r"^  ([A-Za-z0-9_-]+):\s*$", taskfile.split("\ntasks:", 1)[-1], re.M))
    cs_names = {pathlib.PurePosixPath(f).name for f in files if f.endswith(".cs")}
    rules = [p for k, p in NOT_TRUE.items() if k in (db, redis)]

    for f in (f for f in files if f.endswith(".md")):
        is_guide = f in ROOT_GUIDES or f.startswith((".claude/", "docs/"))
        for no, line in enumerate((out / f).read_text(encoding="utf-8-sig").splitlines(), 1):
            where = f"{f}:{no}"
            if m := REPO_ONLY.search(line):
                errors.append(f"{where} 範本 repo 專屬說明 '{m[0]}'")
            for rule in rules:
                if m := rule.search(line):
                    errors.append(f"{where} {db}/{redis} 不成立的說明 '{m[0]}'")
            for name in TASK_USE.findall(line):
                if name not in tasks:
                    errors.append(f"{where} Taskfile 沒有 task {name}")
            if not is_guide:
                continue
            # 「官方 …」是外部專案文件的路徑
            for path in PATH_USE.findall("" if "官方" in line else line):
                path = path.split("#")[0].rstrip(".,:;/")
                if re.search(r"[{}*$…]|\.\.\.|Xxx", path) or path == "env/local.env":
                    continue
                if not (out / path).exists():
                    errors.append(f"{where} 路徑不存在 {path}")
            for name in CS_USE.findall(line):
                if not name[0].isdigit() and "Xxx" not in name and name not in cs_names:
                    errors.append(f"{where} 檔案不存在 {name}")

    # 連結檢查用 git ls-files 列檔，在副本建暫時的 repo，並避開使用者的全域 ignore
    with tempfile.TemporaryDirectory() as tmp:
        copy = pathlib.Path(tmp) / "out"
        shutil.copytree(out, copy, ignore=shutil.ignore_patterns("bin", "obj", "TestResults", ".git"))
        env = {**os.environ, "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}
        subprocess.run(["git", "init", "-q", str(copy)], check=True, env=env)
        checker = pathlib.Path(__file__).with_name("check_links.py")
        links = subprocess.run(
            [sys.executable, str(checker), str(copy)], capture_output=True, text=True, env=env
        )
        if links.returncode != 0:
            if "失效" not in links.stdout:
                raise SystemExit(f"check_links.py 執行失敗：{links.stderr}")
            errors += [f"連結 {line}" for line in links.stdout.splitlines()[1:]]

    if errors:
        print(f"[FAIL] 指南檢查 ({db}, {redis}) {len(errors)} 項：", *errors, sep="\n  ", file=sys.stderr)
        return 1
    print(f"[INFO] 指南檢查 ({db}, {redis}) 通過")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
