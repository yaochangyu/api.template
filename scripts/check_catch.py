#!/usr/bin/env python3
"""找出相對基準 commit 新增的「catch 所有例外」(E2)。只看新增的行段，既有寫法不擋。

用法：check_catch.py <git 工作目錄> <基準 commit>（新檔要先 git add --intent-to-add）
"""

import pathlib
import re
import subprocess
import sys

# 註解、字串、字元常值：換成空白（保留換行），避免比對到文字內容
NOT_CODE = re.compile(
    r'//[^\n]*|/\*.*?\*/|\$*("{3,}).*?\1|(?:\$@|@\$|@)"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\\n])+\'',
    re.S,
)
CATCH_ALL_TYPES = {"Exception", "System.Exception", "object", "not", "null"}
HUNK = re.compile(r"^@@ -\S+ \+(\d+)(?:,(\d+))? @@")


def strip_outer(expr: str) -> str:
    expr = expr.strip()
    while expr.startswith("(") and closing(expr, 0) == len(expr) - 1:
        expr = expr[1:-1].strip()
    return expr


def closing(code: str, start: int) -> int:
    depth = 0
    for i in range(start, len(code)):
        depth += {"(": 1, ")": -1}.get(code[i], 0)
        if depth == 0:
            return i
    return len(code) - 1


def split_top(expr: str, operator: str) -> list[str]:
    parts, depth, last, i = [], 0, 0, 0
    while i < len(expr):
        depth += {"(": 1, "{": 1, ")": -1, "}": -1}.get(expr[i], 0)
        if depth == 0 and expr.startswith(operator, i):
            parts.append(expr[last:i])
            i += len(operator)
            last = i
            continue
        i += 1
    return [*parts, expr[last:]]


def limits_type(condition: str, variable: str) -> bool:
    """when 成立時例外必為指名的型別。"""
    condition = strip_outer(condition)
    if len(split_top(condition, "||")) > 1:
        return False
    for part in split_top(condition, "&&"):
        m = re.fullmatch(rf"{re.escape(variable)}\s+is\s+(.+)", strip_outer(part), re.S)
        if not m:
            continue
        pattern = strip_outer(re.sub(r"\{.*\}", "", strip_outer(m[1]), flags=re.S))
        types = [
            re.fullmatch(r"(?:global::)?([A-Za-z_][\w.]*(?:<[^<>]*>)?)(?:\s+[A-Za-z_]\w*)?", alt.strip())
            for alt in re.split(r"\s+or\s+", pattern)
        ]
        if all(t and t[1] not in CATCH_ALL_TYPES for t in types):
            return True
    return False


def catch_alls(source: str) -> list[tuple[int, int]]:
    """(起始行, 結束行)。"""
    code = NOT_CODE.sub(lambda m: re.sub(r"[^\n]", " ", m[0]), source)
    found = []
    for m in re.finditer(r"(?<![\w@.])catch\b", code):
        pos = m.end() + len(code[m.end():]) - len(code[m.end():].lstrip())
        variable = ""
        end = m.end()
        if code.startswith("(", pos):
            close = closing(code, pos)
            declared = code[pos + 1 : close].split()
            kind = (declared[0] if declared else "").removeprefix("global::").rstrip("?")
            if kind not in ("Exception", "System.Exception"):
                continue
            variable = declared[1] if len(declared) > 1 else ""
            end = close
            when = re.compile(r"\s*when\s*\(").match(code, close + 1)
            if when:
                end = closing(code, when.end() - 1)
                if variable and limits_type(code[when.end() : end], variable):
                    continue
        elif not re.compile(r"\{|when\b").match(code, pos):
            continue
        found.append((code.count("\n", 0, m.start()) + 1, code.count("\n", 0, end) + 1))
    return found


def git(repo: str, *args: str) -> str:
    return subprocess.run(
        ["git", "-C", repo, "-c", "core.quotepath=off", *args],
        capture_output=True, check=True,
    ).stdout.decode("utf-8", errors="replace")


def main() -> int:
    repo, base = sys.argv[1], sys.argv[2]
    diff = git(repo, "diff", "-M", "-U0", "--text", "--no-ext-diff", "--no-textconv",
               "--src-prefix=a/", "--dst-prefix=b/", base, "--", "*.cs")
    changes: list[tuple[str | None, str, set[int]]] = []
    old = new = None
    for line in diff.split("\n"):
        if line.startswith("diff --git "):
            old = new = None
        elif line.startswith("--- "):
            old = line[6:].rstrip("\t") if line.startswith("--- a/") else None
        elif line.startswith("+++ b/"):
            new = line[6:].rstrip("\t")
            changes.append((old, new, set()))
        elif new and (m := HUNK.match(line)):
            start, count = int(m[1]), int(1 if m[2] is None else m[2])
            changes[-1][2].update(range(start, start + count))

    errors = []
    for old, new, added in changes:
        source = (pathlib.Path(repo) / new).read_text(encoding="utf-8-sig", errors="replace")
        found = catch_alls(source)
        hits = [first for first, last in found if added & set(range(first, last + 1))]
        # 只刪掉 when 時沒有新增行，改用數量比對
        if not hits and old and len(found) > len(catch_alls(git(repo, "show", f"{base}:{old}"))):
            hits = [first for first, _ in found]
        errors += [f"{new}:{line}" for line in hits]
    if errors:
        print("[FAIL] 新增了 catch 所有例外 (E2)：", *errors, sep="\n  ", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
