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

# 指向範本 repo 內部檔案；單獨提到 .claude/skills/，或前面帶路徑、變數的 dotnet-project-template 不算
OUTSIDE = re.compile(
    r"\.\./|FileResolver|development-rules|decision-framework"
    r"|(?<![~\w/\\])\.claude/(?!skills(?:/(?![\w.<{$*-])|(?![\w/-])))"
    r"|(?<![/\\])dotnet-project-template"
)
# git 與子指令之間的選項，例如 -C "$DIR"
GIT = r"""(?<![\w-])git[ \t]+(?:-[Cc][ \t]+(?:"[^"`]*"|'[^'`]*'|[^\s`]+)[ \t]+)*"""
# 會覆蓋或刪掉使用者資料的指令（含舊做法：clone 整個 repo 後刪 .git）
DESTRUCTIVE = re.compile(
    r"dotnet\s+new\s+api-template\b[^\n`（。，；]*?(?<![\w-])--force\b"
    r"|(?<![\w-])rm[ \t]+(?:-\S+[ \t]+)*?(?:-[A-Za-z]*[rR][A-Za-z]*|--recursive)(?:[ \t]+-\S+)*[ \t]+(?=[^\s`-])[^\s`]+"
    r"|(?i:Remove-Item)\b[^\n`]*?(?:(?i:-Recurse)|\.git\b)"
    rf"|{GIT}clone\b[^\n`]*?[ \t]\./?(?=[ \t]*(?:$|`|&&|;|\||#))"
    rf"|{GIT}clean\b[^\n`]*?[ \t](?:-[A-Za-z]*f[A-Za-z]*|--force)(?![\w-])"
    rf"|{GIT}reset\b[^\n`]*?[ \t]--hard(?![\w-])"
    r"|docker[ \t-]compose\b[^\n`;|&]*?[ \t]down\b[^\n`;|&]*?[ \t](?:-v|--volumes)(?![\w-])"
    r"|(?<![\w-])find[ \t][^\n`;|&]*?[ \t]-delete(?![\w-])"
)
# Claude Code 載入 SKILL.md 時會取代、執行或附加檔案的寫法（2.1.358 實測；程式區塊內一樣生效）
LOAD_SYNTAX = re.compile(
    r"\$(?:\d|ARGUMENTS)"  # 換成 skill 參數；前面加 \ 會吃掉反斜線
    r"|\$\{CLAUDE_\w*"  # 換成目錄、session 等
    r"|(?<!\S)!`|```!"  # 執行指令，內容換成輸出
    r"""|(?<!\S)@(?:"[^"\n]*[./]|[\w.~-]*/[\w.~/-]*|[\w~-]*\.\w+)"""  # 附加該檔案
)


def load_errors(skill_md: pathlib.Path, root: pathlib.Path | None = None) -> list[str]:
    """root: 給了就連沒有斜線、副檔名但實際存在的 @檔案 也擋。"""
    text = read_text(skill_md)
    if text is None:
        return []
    errors = []
    for no, line in enumerate(text.splitlines(), 1):
        found = [m[0] for m in LOAD_SYNTAX.finditer(line)]
        if root:
            found += [f"@{n}" for n in re.findall(r"(?<!\S)@([\w~-]+)(?![\w./~-])", line) if (root / n).is_file()]
        errors += [f":{no} 載入時會被 Claude Code 取代或執行 '{m}'" for m in found]
    front = re.match(r"---\r?\n(.*?)\r?\n---", text, re.S)
    if front and re.search(r"^arguments[ \t]*:", front[1], re.M):
        errors.append(" 載入時 $名稱 會被參數取代，不可宣告 arguments")
    return errors


QUOTED = re.compile(r"""("(?:[^"\\]|\\.)*"|'(?:[^']|'')*')(?:[ \t]+#.*)?""")


def read_text(path: pathlib.Path) -> str | None:
    """不是 UTF-8 文字檔時回傳 None。"""
    try:
        text = path.read_text(encoding="utf-8-sig")
    except (UnicodeDecodeError, OSError):
        return None
    return None if "\0" in text else text


def frontmatter_errors(skill_md: pathlib.Path) -> list[str]:
    text = read_text(skill_md)
    if text is None:
        return ["無法讀取（非 UTF-8 文字檔）"]
    m = re.match(r"---\n(.*?)\n---[ \t]*\n", text.replace("\r\n", "\n"), re.S)
    if not m:
        return ["缺少 frontmatter（檔案須以 --- 開頭）"]
    lines = m[1].split("\n")
    fields: dict[str, str] = {}
    errors: list[str] = []
    i = 0
    while i < len(lines):
        line = lines[i]
        i += 1
        field = re.match(r"([A-Za-z0-9_-]+):(?:[ \t]+(.*))?$", line)
        if not field:
            if line.strip() and not line.startswith("#"):
                errors.append(f"frontmatter 無法解析 '{line}'")
            continue
        key, raw = field[1], (field[2] or "").strip()
        body = []
        while i < len(lines) and (not lines[i].strip() or lines[i][0] in " \t-"):
            body.append(lines[i].strip())
            i += 1
        rest = " ".join(x for x in body if x)
        value = raw
        if re.fullmatch(r"[>|][+-]?\d*", raw):
            value = rest
            if not rest:
                errors.append(f"frontmatter {key} 的多行寫法沒有內容")
        elif raw.startswith(('"', "'")):
            quoted = QUOTED.fullmatch(f"{raw} {rest}".strip())
            if quoted:
                value = quoted[1][1:-1]
            else:
                errors.append(f"frontmatter {key} 引號不成對")
        elif not raw:
            value = rest
        elif not raw.startswith(("[", "{")) and re.search(r":(\s|$)", raw):
            errors.append(f"frontmatter {key} 含「冒號加空格」須加引號")
        fields[key] = value.strip()
    name, description = fields.get("name", ""), fields.get("description", "")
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
    errors += [f"SKILL.md{e}" for e in load_errors(skill / "SKILL.md")]
    unreadable_md = False
    for path in sorted(p for p in skill.rglob("*") if p.is_file()):
        rel = path.relative_to(skill).as_posix()
        text = read_text(path)
        if text is None:
            errors.append(f"{rel} 無法讀取（非 UTF-8 文字檔）")
            unreadable_md |= path.suffix == ".md"
            continue
        # 行尾 \ 或 ` 的續行併成一行，指令拆行也抓得到
        text = re.sub(r"[ \t][\\`][ \t]*\r?\n[ \t]*", " ", text)
        for no, line in enumerate(text.splitlines(), 1):
            if m := OUTSIDE.search(line):
                errors.append(f"{rel}:{no} 引用資料夾外的內容 '{m[0]}'")
            if m := DESTRUCTIVE.search(line):
                errors.append(f"{rel}:{no} 不可使用會覆蓋或刪除資料的指令 '{m[0]}'")

    with tempfile.TemporaryDirectory() as tmp:
        copy = pathlib.Path(tmp) / skill.name
        shutil.copytree(skill, copy)
        env = {**os.environ, "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}
        subprocess.run(["git", "init", "-q", str(copy)], check=True, env=env)
        checker = pathlib.Path(__file__).with_name("check_links.py")
        links = subprocess.run(
            [sys.executable, str(checker), str(copy)], capture_output=True, text=True, env=env
        )
        if links.returncode != 0 and not unreadable_md:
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
