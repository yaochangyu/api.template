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

from check_skill import frontmatter_errors, load_errors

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
    # 不帶進新專案的 skill、agent、文件，以及個人電腦路徑
    r"|/security-(?!review\b)[a-z*]|\bsecurity-(?:check|deep-review|fast-scan)|webapi-real-testing"
    r"|(?:feature-development|architecture-review|testing-strategy|project-setup)-agent"
    r"|development-rules|decision-framework"
    r"|/project-init(?![\w-])"
    r"|(?i:(?:feature[ -]development|architecture[ -]review|testing[ -]strategy|project[ -]setup) agent)"
    r"|(?<![\w.~-])/(?:home|Users)/[\w.-]+|[A-Za-z]:[\\/]+Users[\\/]"
)
# 產出檢查既有的殘留掃描之外，指南特有的「不成立說明」
NOT_TRUE = {
    "no-redis": re.compile(r"L1\s*\+\s*L2|L2 快取|redis", re.I),
    "postgres": re.compile(r"nvarchar|ONLINE = ON|\b2601\b|\b2627\b|SqlException|SQL\s*Server", re.I),
    "sqlserver": re.compile(r"postgres|npgsql|CONCURRENTLY", re.I),
}
# task 指令：可帶旗標與環境變數，前面可接 ; && | $ 或清單符號
TASK_FLAG = r"(?:(?:-[dtoCI]|--dir|--taskfile|--output|--concurrency|--interval)[= ][ \t]*[^-\s]\S*|--?[A-Za-z][\w-]*(?:=\S+)?)"
TASK_CMD = rf"task[ \t]+(?:{TASK_FLAG}[ \t]+)*([a-z][a-z0-9-]*)"
TASK_USE = re.compile(rf"(?:^[ \t]*(?:-[ \t]+)?(?:[A-Z_]+=\S*[ \t]+)*|[;&|][ \t]*|\$[ \t]+){TASK_CMD}")
# 不在反引號內時，只認整個清單項就是指令的寫法
TASK_ITEM = re.compile(rf"^[ \t]*(?:[-*+]|\d+\.)[ \t]+{TASK_CMD}[ \t]*(?=$|[（(：:#])")
# 這些語言的程式區塊裡 task 不是指令
NOT_SHELL = {"cs", "csharp", "c#", "json", "xml", "gherkin", "feature", "sql"}
DOC_USE = re.compile(r"`([^`\s]+\.(?:md|feature|yml))(?:#[^`\s]*)?`")
# 「官方 `…`」指的是外部專案文件的路徑，只略過被指定的那幾個
OFFICIAL = re.compile(r"官方(?:文件)?[ \t]*`[^`]*`(?:[ \t]*[、,，][ \t]*`[^`]*`)*")
# CLAUDE.md 與 CODING_STANDARDS.md 的最低內容
RULE_IDS = ("E2", "L1", "Q3", "V1")
PATH_USE = re.compile(r"(?<![\w./-])((?:src/be|docs?|env|k8s|\.claude)/[^\s`\"'()<>\[\]|，。、；：（）]*)")
CS_USE = re.compile(r"`([^`\s/{}<>*]+\.cs)`")


def task_uses(text: str):
    """(行號, task 名稱)；只看反引號、程式區塊與整行是指令的清單項。"""
    fence = lang = None
    for no, line in enumerate(text.splitlines(), 1):
        mark = re.match(r"\s*(`{3,}|~{3,})\s*([^\s`]*)", line)
        if mark and not fence:
            fence, lang = mark[1], mark[2].lower()
        elif mark and mark[1].startswith(fence) and not mark[2]:
            fence = None
        elif fence:
            if lang not in NOT_SHELL:
                yield from ((no, name) for name in TASK_USE.findall(line))
        else:
            for span in re.findall(r"`([^`]+)`", line):
                yield from ((no, name) for name in TASK_USE.findall(span))
            yield from ((no, name) for name in TASK_ITEM.findall(line))


def content_errors(out: pathlib.Path) -> list[str]:
    errors = []
    standards = out / "CODING_STANDARDS.md"
    if standards.is_file():
        text = standards.read_text(encoding="utf-8-sig")
        for rule in RULE_IDS:
            if not re.search(rf"^[ \t]*(?:[-*|]|#{{1,6}})[ \t]*\**{rule}\b", text, re.M):
                errors.append(f"CODING_STANDARDS.md 缺少條文 {rule}")
    claude = out / "CLAUDE.md"
    if claude.is_file():
        targets = {
            os.path.normpath(t)
            for t in re.findall(r"\]\(<?([^)>#\s]+)", claude.read_text(encoding="utf-8-sig"))
        }
        if "CODING_STANDARDS.md" not in targets:
            errors.append("CLAUDE.md 沒有連到 CODING_STANDARDS.md")
        for skill in SKILLS:
            folder = f".claude/skills/{skill}"
            if not targets & {folder, f"{folder}/SKILL.md"}:
                errors.append(f"CLAUDE.md 沒有連到 skill {skill}")
    return errors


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
            errors += [f"{path}{e}" for e in load_errors(out / path, out)]

    allowed = tuple(f".claude/skills/{s}/" for s in SKILLS)
    for f in files:
        if f.startswith(".claude/") and not f.startswith(allowed):
            errors.append(f"不應帶入 {f}")
        elif FORBIDDEN_FILES.search(f):
            errors.append(f"不應帶入 {f}")

    errors += content_errors(out)
    names = {pathlib.PurePosixPath(f).name for f in files}

    taskfile = (out / "Taskfile.yml").read_text(encoding="utf-8-sig")
    tasks = set(re.findall(r"^  ([A-Za-z0-9_-]+):\s*$", taskfile.split("\ntasks:", 1)[-1], re.M))
    cs_names = {pathlib.PurePosixPath(f).name for f in files if f.endswith(".cs")}
    rules = [p for k, p in NOT_TRUE.items() if k in (db, redis)]

    for f in (f for f in files if f.endswith(".md")):
        is_guide = f in ROOT_GUIDES or f.startswith((".claude/", "docs/"))
        text = (out / f).read_text(encoding="utf-8-sig")
        errors += [f"{f}:{no} Taskfile 沒有 task {name}" for no, name in task_uses(text) if name not in tasks]
        for no, line in enumerate(text.splitlines(), 1):
            where = f"{f}:{no}"
            if m := REPO_ONLY.search(line):
                errors.append(f"{where} 範本 repo 專屬說明 '{m[0]}'")
            for rule in rules:
                if m := rule.search(line):
                    errors.append(f"{where} {db}/{redis} 不成立的說明 '{m[0]}'")
            if not is_guide:
                continue
            line = OFFICIAL.sub("", line)
            for path in PATH_USE.findall(line):
                path = path.split("#")[0].rstrip(".,:;/")
                if re.search(r"[{}*$…]|\.\.\.|Xxx", path) or path == "env/local.env":
                    continue
                if not (out / path).exists():
                    errors.append(f"{where} 路徑不存在 {path}")
            for doc in DOC_USE.findall(line):
                # 佔位、網址、個人目錄、單講副檔名（.feature）不查
                if re.search(r"[{}<>*$~…]|\.\.\.|Xxx|://", doc) or (doc.startswith(".") and "/" not in doc):
                    continue
                candidates = ((out / f).parent / doc, out / doc.lstrip("/"))
                if not any(c.exists() for c in candidates) and not ("/" not in doc and doc in names):
                    errors.append(f"{where} 文件不存在 {doc}")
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
