#!/usr/bin/env python3
"""檢查 agent 對話紀錄（claude -p --output-format stream-json --verbose 的輸出）。

用法：check_transcript.py <create|add-api> <紀錄.jsonl>
- 隔離：init 事件只能有 Claude Code 內建與該階段允許的 skill、agent，沒有 MCP 與 plugin
- 洩題：紀錄不得出現本 repo 的路徑或驗收腳本名稱
- create：最後一則回覆之前要有成功的編譯、單元測試、整合測試與 /health/ready
"""

import json
import pathlib
import re
import subprocess
import sys

from check_guides import SKILLS

# Claude Code 內建項目；版本更新多出新的內建項目時，確認來源後在這裡補
BUILTIN_SKILLS = {
    "batch", "claude-api", "code-review", "dataviz", "debug", "fewer-permission-prompts", "init",
    "keybindings-help", "loop", "review", "run", "schedule", "security-review", "simplify", "update-config",
    "claude-approvals", "design-sync", "doctor", "eval-builder", "plugin-authoring", "run-skill-generator", "verify",
}
BUILTIN_AGENTS = {"claude", "claude-code-guide", "Explore", "general-purpose", "Plan", "statusline-setup", "web-fetch"}
PHASE_SKILLS = {"create": {"project-init"}, "add-api": set(SKILLS)}

# 指令樣式與它成功時的輸出（agent-e2e.md 固定用英文輸出）
TEST_DONE = r"Test summary: total: \d+, failed: 0"
EVIDENCE = {
    "編譯": (r"dotnet\s+build|\btask\s+build\b", r"Build succeeded"),
    "單元測試": (
        r"dotnet\s+test|\btask\s+test-unit\b",
        r"Passed!\s+-\s+Failed:\s+0,[^\n]*\.Job\.Test\.dll",
    ),
    "整合測試": (
        r"dotnet\s+test|\btask\s+test-integration\b",
        r"Passed!\s+-\s+Failed:\s+0,[^\n]*\.Job\.IntegrationTest\.dll",
    ),
    "健康檢查 /health/ready": (r"/health/ready", None),  # 成功與否看 ready()
}
# 輸出沒有組件名稱時，指令本身指名了測試專案也算
NAMED_SUITE = {"單元測試": r"Job\.Test\b|test-unit", "整合測試": r"Job\.IntegrationTest|test-integration"}


def strings(node):
    if isinstance(node, str):
        yield node
    elif isinstance(node, dict):
        for value in node.values():
            yield from strings(value)
    elif isinstance(node, list):
        for value in node:
            yield from strings(value)


def ready(output: str) -> bool:
    """輸出有健康檢查 JSON 就只認最外層 status；沒有 JSON 才看狀態列或結尾的狀態碼。"""
    decoder, payloads, pos = json.JSONDecoder(), [], 0
    while (pos := output.find("{", pos)) >= 0:
        try:
            node, pos = decoder.raw_decode(output, pos)
        except json.JSONDecodeError:
            pos += 1
            continue
        if isinstance(node, dict) and "status" in node:
            payloads.append(node)
    if payloads:
        detailed = [p for p in payloads if "checks" in p]
        return all(p["status"] == "Healthy" for p in (detailed[-1:] or payloads))
    if re.search(r"Unhealthy|Degraded|(?<![\w.:])503(?![\w.:])", output):
        return False
    return bool(re.search(
        r"HTTP/[\d.]+[ \t]+200\b|^(?!.*Content-Length).*(?<![\w.])200[ \t]*$|^Healthy[ \t]*$", output, re.M | re.I
    ))


def names(items) -> set[str]:
    return {i if isinstance(i, str) else str(i.get("name")) for i in items or []}


def isolation_errors(events: list[dict], phase: str) -> list[str]:
    inits = [e for e in events if e.get("type") == "system" and e.get("subtype") == "init"]
    if not inits:
        return ["沒有 init 事件，無法確認隔離"]
    errors = []
    for init in inits:
        missing = [k for k in ("skills", "agents", "mcp_servers") if k not in init]
        if missing:
            errors.append(f"init 事件缺少 {', '.join(missing)}，無法確認隔離")
        errors += [f"載入了使用者層的 skill {n}" for n in sorted(names(init.get("skills")) - BUILTIN_SKILLS - PHASE_SKILLS[phase])]
        errors += [f"載入了使用者層的 agent {n}" for n in sorted(names(init.get("agents")) - BUILTIN_AGENTS)]
        errors += [f"載入了 MCP {n}" for n in sorted(names(init.get("mcp_servers")))]
        # Claude Code 內建的 plugin 以來源判定，不比名稱
        user_plugins = [
            p for p in init.get("plugins") or []
            if not (isinstance(p, dict) and p.get("path") == "builtin" and str(p.get("source", "")).endswith("@builtin"))
        ]
        errors += [f"載入了 plugin {n}" for n in sorted(names(user_plugins))]
        errors += [f"出現 MCP 工具 {n}" for n in sorted(names(init.get("tools"))) if n.startswith("mcp__")]
    return errors


def leak_errors(events: list[dict]) -> list[str]:
    repo = pathlib.Path(__file__).resolve().parent.parent
    forbidden = {"agent-e2e", "verify-agent-result", str(repo)}
    common = subprocess.run(
        ["git", "-C", str(repo), "rev-parse", "--path-format=absolute", "--git-common-dir"],
        capture_output=True, text=True,
    )
    if common.returncode == 0:
        forbidden.add(str(pathlib.Path(common.stdout.strip()).parent))
    body = [e for e in events if e.get("subtype") != "init"]
    return [f"對話紀錄出現驗收內容 '{word}'" for word in sorted(forbidden) if any(word in s for s in strings(body))]


def evidence_errors(events: list[dict]) -> list[str]:
    calls: dict[str, dict] = {}
    results: list[tuple[int, str, str, bool]] = []
    final = None
    for index, event in enumerate(events):
        content = (event.get("message") or {}).get("content")
        for block in content if isinstance(content, list) else []:
            if block.get("type") == "tool_use":
                calls[block["id"]] = {"index": index, **block}
            elif block.get("type") == "tool_result":
                output = "\n".join(strings(block.get("content")))
                results.append((index, block.get("tool_use_id"), output, bool(block.get("is_error"))))
            elif block.get("type") == "text" and event.get("type") == "assistant" and not event.get("parent_tool_use_id"):
                final = index
    if final is None:
        return ["沒有 agent 的回覆"]

    errors = []
    for label, (command_re, output_re) in EVIDENCE.items():
        def proves(call: dict) -> bool:
            command = str(call.get("input", {}).get("command", ""))
            if call.get("name") not in ("Bash", "PowerShell") or not re.search(command_re, command):
                return False
            background = call.get("input", {}).get("run_in_background")
            for index, use_id, output, is_error in results:
                own = use_id == call["id"]
                later = background and index > call["index"]
                if index >= final or is_error or not (own or later):
                    continue
                if re.search(output_re, output) if output_re else ready(output):
                    return True
                if label in NAMED_SUITE and re.search(NAMED_SUITE[label], command) \
                        and re.search(rf"Passed!\s+-\s+Failed:\s+0,|{TEST_DONE}", output):
                    return True
            return False

        if not any(proves(call) for call in calls.values()):
            errors.append(f"最後回覆之前沒有成功的{label}紀錄")
    return errors


def main() -> int:
    phase, path = sys.argv[1], pathlib.Path(sys.argv[2])
    events = []
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.strip():
            try:
                events.append(json.loads(line))
            except json.JSONDecodeError:
                print(f"[FAIL] 對話紀錄不是 stream-json：{line[:80]}", file=sys.stderr)
                return 1
    errors = isolation_errors(events, phase) + leak_errors(events)
    if phase == "create":
        errors += evidence_errors(events)
    if errors:
        print("[FAIL] 對話紀錄檢查，本輪無效：", *errors, sep="\n  ", file=sys.stderr)
        return 1
    print("[INFO] 對話紀錄檢查通過")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
