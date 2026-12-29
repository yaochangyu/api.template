#!/usr/bin/env python3
"""檢查 agent 說明提到的 skill 在它的使用位置找得到。

用法：check_agents.py <repo 根目錄>
找得到的定義：同一層的 .claude/skills/<名稱>/SKILL.md 存在，或說明內有連到該 SKILL.md 的相對連結。
"""

import pathlib
import re
import sys

BASES = (".", "dotnet-project-template")
LINK = re.compile(r"\]\(<?([^)>#\s]*SKILL\.md)")
# Skills 清單內的項目；清單外只認「使用 <名稱>」與已知的 skill 名稱。
# 不含 - 的名稱（handler、docker）是一般用字：清單外的「使用」只認已知 skill，單獨出現不算
ITEM = re.compile(r"^(?:\s*(?:[-*+]|\d+[.)])\s+)?[*`\[]*([a-z][a-z0-9-]+)(?![\w-])")
USE = re.compile(r"使用 [*`]*([a-z][a-z0-9-]+)(?![\w-])")


def mentioned(text: str, known: set[str]) -> set[str]:
    names = {n for n in known if "-" in n and re.search(rf"(?<![\w-]){re.escape(n)}(?![\w-])", text)}
    names.update(n for n in USE.findall(text) if "-" in n or n in known)
    in_skills = False
    for line in text.splitlines():
        if line.startswith("## "):
            in_skills = "skills" in line.lower()
        elif in_skills and (m := ITEM.match(line)):
            names.add(m[1])
    # 「使用 xxx-agent」是呼叫 agent，不是 skill
    return {n for n in names if not n.endswith("-agent")}


def main() -> int:
    root = pathlib.Path(sys.argv[1]).resolve()
    known = {p.parent.name for b in BASES for p in (root / b / ".claude/skills").glob("*/SKILL.md")}
    errors = []
    for base in BASES:
        for agent in sorted((root / base / ".claude/agents").glob("*.md")):
            text = agent.read_text(encoding="utf-8-sig")
            linked = {t.parent.name for t in (agent.parent / p for p in LINK.findall(text)) if t.is_file()}
            for name in sorted(mentioned(text, known) - linked):
                if not (root / base / ".claude/skills" / name / "SKILL.md").is_file():
                    errors.append(f"{agent.relative_to(root).as_posix()} 提到的 skill 找不到：{name}")
    if errors:
        print(f"[FAIL] agent 說明檢查 {len(errors)} 項：", *errors, sep="\n  ", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
