#!/usr/bin/env python3
"""Markdown 連結檢查：相對連結、錨點、HTML href/src、參照式連結、含空白的路徑、FileResolver 路徑。

用法：check_links.py [repo 根目錄]（預設為本腳本的上一層）。不檢查外部網址。
"""

import pathlib
import re
import subprocess
import sys
import unicodedata
import urllib.parse


def read_text(path: pathlib.Path) -> str:
    return path.read_text(encoding="utf-8-sig")


def strip_code_blocks(text: str) -> list[str]:
    out: list[str] = []
    fence: str | None = None
    for line in text.split("\n"):
        m = re.match(r"\s*(`{3,}|~{3,})(.*)", line)
        if fence:
            if m and m[1][0] == fence[0] and len(m[1]) >= len(fence) and not m[2].strip():
                fence = None
            out.append("")
            continue
        if m:
            fence = m[1]
            out.append("")
            continue
        out.append(line)
    return out


def extract_anchors(path: pathlib.Path) -> set[str]:
    seen: dict[str, int] = {}
    res: set[str] = set()
    for line in strip_code_blocks(read_text(path)):
        m = re.match(r" {0,3}#{1,6}\s+(.*?)\s*#*\s*$", line)
        if m:
            t = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", m[1]).replace("`", "")
            # GitHub 保留 U+FE0F 這類組合字元
            slug = "".join(
                c
                for c in t.lower()
                if c.isalnum() or c in "-_ " or unicodedata.category(c)[0] == "M"
            ).replace(" ", "-")
            n = seen.get(slug, 0)
            seen[slug] = n + 1
            res.add(slug if n == 0 else f"{slug}-{n}")
        res.update(re.findall(r'<a\s+(?:id|name)=["\']([^"\']+)["\']', line))
    return res


def normalize_label(s: str) -> str:
    return " ".join(s.split()).lower()


# 目的地：<...> 可含空白；否則取到右括號（允許一層成對括號），尾端可帶 "標題"
INLINE_RE = re.compile(
    r'\]\(\s*(<[^>]*>|(?:[^()]|\([^()]*\))*?)(\s+(?:"[^"]*"|\'[^\']*\'))?\s*\)'
)
DEFINE_RE = re.compile(r"^ {0,3}\[([^\]^]+)\]:\s+(<[^>]*>|\S+)")
USE_RE = re.compile(r"\[((?:[^\[\]])+)\]\[([^\[\]]*)\]")
HTML_RE = re.compile(
    r'<(?:a|img)\b[^>]*?\s(?:href|src)\s*=\s*(?:"([^"]*)"|\'([^\']*)\'|([^\s>]+))',
    re.I,
)
RESOLVER_RE = re.compile(
    r'(?:getFileContent\(\s*(?=["\'])|FileResolver\.js\s+(?:get-content|get-path|get-github-url)\s+(?:\\\r?\n\s*)?)'
    r'(?:"([^"\n]+)"|\'([^\'\n]+)\'|([^\s`"\']+))'
)


def main() -> int:
    root = pathlib.Path(
        sys.argv[1] if len(sys.argv) > 1 else pathlib.Path(__file__).resolve().parent.parent
    ).resolve()

    ls_output = subprocess.run(
        [
            "git",
            "-C",
            str(root),
            "-c",
            "core.quotepath=off",
            "ls-files",
            "-co",
            "--exclude-standard",
            "*.md",
        ],
        capture_output=True,
        text=True,
        check=True,
    ).stdout.splitlines()

    files = [
        f
        for f in ls_output
        if not f.startswith(".scratch/") and (root / f).exists()
    ]

    bad: list[str] = []
    count = {"links": 0, "resolver": 0}

    def check_url(file_rel: str, line_no: int, url: str) -> None:
        if url.startswith("<") and url.endswith(">"):
            url = url[1:-1]
        if not url or re.match(r"[a-zA-Z][\w+.-]*:|//", url):
            return
        count["links"] += 1
        path_part, _, frag = url.partition("#")
        path_part = urllib.parse.unquote(path_part.partition("?")[0])
        frag = urllib.parse.unquote(frag)
        target = (
            root / path_part.lstrip("/")
            if path_part.startswith("/")
            else (root / file_rel).parent / path_part
            if path_part
            else root / file_rel
        )
        if not target.resolve().is_relative_to(root):
            bad.append(f"{file_rel}:{line_no} 指向根目錄外 {url}")
            return
        if not target.exists():
            bad.append(f"{file_rel}:{line_no} 找不到檔案 {url}")
            return
        if not frag:
            return
        if target.is_dir():
            target = target / "README.md"
            if not target.exists():
                bad.append(f"{file_rel}:{line_no} 目錄沒有 README.md，錨點無效 {url}")
                return
        if target.suffix == ".md" and frag not in extract_anchors(target):
            bad.append(f"{file_rel}:{line_no} 找不到錨點 {url}")

    for file_rel in files:
        raw = read_text(root / file_rel)
        lines = [re.sub(r"`[^`]*`", "``", line) for line in strip_code_blocks(raw)]
        defined = {normalize_label(m[1]) for line in lines if (m := DEFINE_RE.match(line))}
        for line_no, line in enumerate(lines, 1):
            if m := DEFINE_RE.match(line):
                check_url(file_rel, line_no, m[2])
            for m in INLINE_RE.finditer(line):
                url = m[1].strip()
                if not url.startswith("<") and re.search(r"\s", url):
                    if re.search(r"[/#]|\.\w+$", url):
                        bad.append(
                            f"{file_rel}:{line_no} 路徑含空白且未用 <> 包住，不會成為連結 {url}"
                        )
                    continue
                check_url(file_rel, line_no, url)
            for m in HTML_RE.finditer(line):
                check_url(file_rel, line_no, m[1] or m[2] or m[3] or "")
            for m in USE_RE.finditer(line):
                if normalize_label(m[2] or m[1]) not in defined:
                    bad.append(f"{file_rel}:{line_no} 參照未定義 {m[0]}")
        # FileResolver 路徑以 repo 根目錄為準，常寫在 code block 內，所以掃原文
        for m in RESOLVER_RE.finditer(raw):
            p = m[1] or m[2] or m[3]
            if p.startswith(("<", "$", "{", "your/")):
                continue
            count["resolver"] += 1
            if not (root / p).is_file():
                line_no = raw.count("\n", 0, m.start()) + 1
                bad.append(f"{file_rel}:{line_no} FileResolver 路徑不存在 {p}")

    print(
        f'檔案 {len(files)}、相對連結 {count["links"]}、'
        f'FileResolver 路徑 {count["resolver"]}、失效 {len(bad)}'
    )
    if bad:
        print("\n".join(bad))
    return 1 if bad else 0


if __name__ == "__main__":
    raise SystemExit(main())
