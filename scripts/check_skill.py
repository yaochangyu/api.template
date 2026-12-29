#!/usr/bin/env python3
"""檢查 skill 資料夾可獨立安裝：frontmatter 有效、不引用資料夾外的檔案、只複製該資料夾後連結仍有效。

用法：check_skill.py <skill 資料夾>
"""

import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile

# 指向範本 repo 內部檔案，或舊做法（clone 整個 repo 後刪 .git）
OUTSIDE = re.compile(
    r"\.\./|(?<![~\w/\\])\.claude/|FileResolver|development-rules|decision-framework"
    r"|(?<!api-template/)(?<!api-template\\)dotnet-project-template"
    r"|rm -rf \.git\b|Remove-Item[^\n]*\.git\b"
)


def frontmatter_errors(skill_md: pathlib.Path) -> list[str]:
    text = skill_md.read_text(encoding="utf-8-sig").replace("\r\n", "\n")
    m = re.match(r"---\n(.*?)\n---\n", text, re.S)
    if not m:
        return ["缺少 frontmatter（檔案須以 --- 開頭）"]
    fields = dict(re.findall(r"^([A-Za-z-]+):[ \t]*(.*)$", m[1], re.M))
    errors = []
    name, description = fields.get("name", "").strip(), fields.get("description", "").strip()
    if name != skill_md.parent.name or not re.fullmatch(r"[a-z0-9-]{1,64}", name):
        errors.append(f"frontmatter name '{name}' 須為小寫、數字、連字號且與資料夾同名")
    if not 0 < len(description) <= 1024:
        errors.append("frontmatter description 須為 1～1024 字元")
    return errors


def main() -> int:
    skill = pathlib.Path(sys.argv[1]).resolve()
    if not (skill / "SKILL.md").is_file():
        print(f"[FAIL] 缺少 {skill}/SKILL.md", file=sys.stderr)
        return 1
    errors = [f"SKILL.md {e}" for e in frontmatter_errors(skill / "SKILL.md")]
    for path in sorted(p for p in skill.rglob("*") if p.is_file()):
        rel = path.relative_to(skill).as_posix()
        for no, line in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
            if m := OUTSIDE.search(line):
                errors.append(f"{rel}:{no} 引用資料夾外的內容 '{m[0]}'")

    with tempfile.TemporaryDirectory() as tmp:
        copy = pathlib.Path(tmp) / skill.name
        shutil.copytree(skill, copy)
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
        print(f"[FAIL] skill {skill.name} 無法獨立使用：", *errors, sep="\n  ", file=sys.stderr)
        return 1
    print(f"[INFO] skill {skill.name} 可獨立使用")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
