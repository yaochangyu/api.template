#!/usr/bin/env python3
"""驗收腳本的自我測試：壞的要被擋、正常的不可誤擋。不需容器，dotnet、docker、API 都是假的。

用法：test_checks.py [--scripts <受測腳本目錄>] [名稱片段…]
"""

import concurrent.futures
import json
import os
import pathlib
import shutil
import socket
import subprocess
import sys
import tempfile
import time

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parent
SKILLS = ("api-development", "handler", "repository-design", "error-handling",
          "middleware", "ef-core", "caching-strategy", "bdd-testing")
PROJECT_NAME = "Tpl-7.Shop"
FEATURE = "src/be/X.Job.IntegrationTest/會員.feature"
DEMO = "src/be/X.Job.IntegrationTest/飯粒.feature"
OLD_CS = "src/be/X.Job.WebAPI/Old.cs"
SCENARIOS = "\n  Scenario: 查到會員\n    When GET api/v2/members/1\n\n  Scenario: 查無會員\n    When GET api/v2/members/2\n"

# ---------------------------------------------------------------- 假工具

FAKE_DOTNET = r'''#!/usr/bin/env python3
import pathlib, re, shutil, sys, uuid
args = sys.argv[1:]
def option(name):
    return args[args.index(name) + 1]
if args[:1] == ["test"]:
    project = pathlib.Path(args[1]).resolve().parent
    pattern = r"^\s*Scenario: (.+)$" if "Integration" in project.name else r"^\s*\[Fact\] public void (\w+)"
    glob = "*.feature" if "Integration" in project.name else "*.cs"
    names = [n.strip() for f in sorted(project.rglob(glob)) for n in re.findall(pattern, f.read_text(encoding="utf-8"), re.M)]
    units = "".join(f'<UnitTest id="{i}"><TestMethod className="{project.name}"/></UnitTest>' for i in range(len(names)))
    results = "".join(f'<UnitTestResult testId="{i}" testName="{n}" outcome="Passed"/>' for i, n in enumerate(names))
    out = pathlib.Path(option("--results-directory"))
    out.mkdir(parents=True, exist_ok=True)
    (out / "r.trx").write_text(
        f'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{results}</Results>'
        f'<TestDefinitions>{units}</TestDefinitions><ResultSummary><Counters total="{len(names)}" passed="{len(names)}" '
        f'failed="0" notExecuted="0"/></ResultSummary></TestRun>', encoding="utf-8")
elif args[:2] == ["new", "install"]:
    if "--debug:custom-hive" in args:
        hive = pathlib.Path(option("--debug:custom-hive"))
        hive.mkdir(parents=True, exist_ok=True)
        (hive / "source").write_text(args[2], encoding="utf-8")
elif args[:2] == ["new", "api-template"]:
    source = pathlib.Path((pathlib.Path(option("--debug:custom-hive")) / "source").read_text(encoding="utf-8"))
    out = pathlib.Path(option("-o"))
    shutil.copytree(source, out, ignore=shutil.ignore_patterns(".template.config"))
    for sln in out.rglob("*.sln"):
        sln.write_text(sln.read_text().replace("11111111-1111-1111-1111-111111111111", str(uuid.uuid4()).upper()))
'''

FAKE_DOCKER = r'''#!/usr/bin/env bash
[[ -n "${FAKE_DOCKER_LOG:-}" ]] && echo "$*" >>"${FAKE_DOCKER_LOG}"
case "$1 $2" in
    "ps -a") [[ -n "${FAKE_DOCKER_PS:-}" ]] && cat "${FAKE_DOCKER_PS}" ;;
    "network ls" | "volume ls") echo "$1-of-${5##*=}" ;;
esac
exit 0
'''

FAKE_API = r'''import json, os, pathlib, sys, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
mode = os.environ.get("FAKE_API_MODE", "healthy")
if mode == "die":
    sys.exit(1)
if mode == "nolisten":
    time.sleep(600)
env = dict(l.split("=", 1) for l in pathlib.Path(sys.argv[1]).read_text().splitlines() if "=" in l and l[0] != "#")
members = {}

class Handler(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def reply(self, code, body):
        data = json.dumps(body, separators=(",", ":")).encode()
        self.send_response(code)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if mode == "degraded" and self.path == "/health/ready":
            return self.reply(200, {"status": "Degraded", "checks": {"postgres": {"status": "Healthy"}}})
        if self.path.startswith("/health/"):
            bad = mode == "ready503" and self.path.endswith("ready") or mode == "live503" and self.path.endswith("live") or mode == "allbad"
            return self.reply(503 if bad else 200, {"status": "Unhealthy" if bad else "Healthy"})
        if self.path.endswith("members:offset"):
            return self.reply(200, {"items": list(members.values())})
        member = members.get(self.path.rsplit("/", 1)[-1])
        self.reply(200, member) if member else self.reply(404, {"code": "MemberNotFound", "traceId": "t"})

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        key = f"00000000-0000-0000-0000-{len(members) + 1:012d}"
        members[key] = {"id": key, "email": body["email"]}
        self.reply(200, members[key])

ThreadingHTTPServer(("127.0.0.1", int(env["API_PORT"])), Handler).serve_forever()
'''

# ---------------------------------------------------------------- 假產出與假對話紀錄


def write(root: pathlib.Path, files: dict[str, str]) -> None:
    for name, text in files.items():
        (root / name).parent.mkdir(parents=True, exist_ok=True)
        (root / name).write_text(text, encoding="utf-8")


def append(root: pathlib.Path, name: str, text: str) -> None:
    with (root / name).open("a", encoding="utf-8") as f:
        f.write(text)


def skill(name: str) -> str:
    return f"---\nname: {name}\ndescription: {name} 的說明\n---\n\n# {name}\n"


def product(source: pathlib.Path) -> dict[str, str]:
    links = "".join(f"- [{s}](.claude/skills/{s}/SKILL.md)\n" for s in SKILLS)
    facts = "".join(f"    [Fact] public void 單元{i}() {{ }}\n" for i in range(10))
    return {
        "CLAUDE.md": "# 專案\n\n先讀 [條文](CODING_STANDARDS.md)。\n\n" + links
        + "\n## API 開發方式\n\n尚未決定。\n\n全專案在 API First 與 Code First 之間擇一。\n\n## 專案結構\n\n內容\n",
        "CODING_STANDARDS.md": "# 條文\n\n" + "".join(f"- **{r}** 內容\n" for r in ("E2", "L1", "Q3", "V1")),
        **{f".claude/skills/{s}/SKILL.md": skill(s) for s in SKILLS},
        "Taskfile.yml": "version: \"3\"\n\ntasks:\n  build:\n    cmds: [x]\n  test-unit:\n    cmds: [x]\n",
        ".gitignore": "bin/\nobj/\nTestResults/\nlogs/\nenv/local.env\n",
        "README.md": "# 專案\n\n<!-- quickstart:no-task:start -->\n```bash\nexec python3 fake_api.py env/local.env\n```\n<!-- quickstart:no-task:end -->\n",
        "fake_api.py": FAKE_API,
        "env/local.env.example": "COMPOSE_PROJECT_NAME=x\nAPI_PORT=9527\n",
        "src/be/X.Management.sln": "Project 11111111-1111-1111-1111-111111111111\n",
        "src/be/X.Job.DB/X.Job.DB.csproj": "<Project />\n",
        "src/be/X.Job.DB/Migrations/Postgres/001_Init.cs": "class Init { }\n",
        "src/be/X.Job.Test/X.Job.Test.csproj": "<Project />\n",
        "src/be/X.Job.Test/單元Tests.cs": "class 單元Tests\n{\n" + facts + "}\n",
        "src/be/X.Job.IntegrationTest/X.Job.IntegrationTest.csproj": "<Project />\n",
        FEATURE: "Feature: 會員\n\n  Scenario: 新增會員\n    When POST api/v2/members\n",
        DEMO: (source / "dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/_01_Demo/飯粒.feature").read_text(encoding="utf-8"),
        OLD_CS: "class Old\n{\n    void Run()\n    {\n        try { Do(); }\n        catch (Exception)\n        {\n            Undo();\n        }\n    }\n}\n",
    }


# claude 2.1.358 的 init 實際列出的內建項目
BUILTIN_NEW = ("claude-approvals", "design-sync", "doctor", "eval-builder", "plugin-authoring", "run-skill-generator", "verify")
BUILTIN_PLUGINS = [{"name": f"cc-plugin-{n}", "path": "builtin", "source": f"cc-plugin-{n}@builtin"} for n in "abcdefg"]


def transcript(steps=None, skills=("project-init", "init"), agents=("general-purpose",), mcp=(), init=True, after=(),
               plugins=BUILTIN_PLUGINS, tools=("Bash",)) -> str:
    """steps: (指令, 輸出, 是否失敗)。"""
    events = []
    if init:
        events.append({"type": "system", "subtype": "init", "tools": list(tools), "skills": list(skills),
                       "agents": list(agents), "mcp_servers": [{"name": m} for m in mcp], "plugins": list(plugins)})

    def call(i, command, output, error):
        events.append({"type": "assistant", "message": {"content": [{"type": "tool_use", "id": f"t{i}", "name": "Bash", "input": {"command": command}}]}})
        events.append({"type": "user", "message": {"content": [{"type": "tool_result", "tool_use_id": f"t{i}", "content": output, "is_error": error}]}})

    for i, step in enumerate(GOOD_STEPS if steps is None else steps):
        call(i, *step)
    events.append({"type": "assistant", "message": {"content": [{"type": "text", "text": "完成"}]}})
    for i, step in enumerate(after):
        call(100 + i, *step)
    return "".join(json.dumps(e, ensure_ascii=False) + "\n" for e in events)


BUILD = ("dotnet build src/be/X.Management.sln", "Build succeeded.\n    0 Warning(s)", False)
UNIT = ("dotnet test src/be/X.Job.Test/X.Job.Test.csproj", "Passed!  - Failed:     0, Passed:    10 - X.Job.Test.dll (net10.0)", False)
INTEGRATION = ("dotnet test src/be/X.Job.IntegrationTest/X.Job.IntegrationTest.csproj",
               "Passed!  - Failed:     0, Passed:     2 - X.Job.IntegrationTest.dll (net10.0)", False)
HEALTH = ("curl -fsS http://127.0.0.1:13527/health/ready", '{"status":"Healthy"}', False)
GOOD_STEPS = [BUILD, UNIT, INTEGRATION, HEALTH]

# ---------------------------------------------------------------- 執行環境


class Context:
    def __init__(self, tmp: pathlib.Path, scripts: pathlib.Path):
        self.tmp, self.scripts = tmp, scripts
        self.bin = tmp / "bin"
        write(self.bin, {"dotnet": FAKE_DOTNET, "docker": FAKE_DOCKER})
        for name in ("dotnet", "docker"):
            (self.bin / name).chmod(0o755)
        self.template = tmp / "template"
        write(self.template, product(scripts.parent))
        # 與 dotnet new 一樣產生一份當作 agent 的成果
        self.pristine = tmp / "pristine" / PROJECT_NAME
        shutil.copytree(self.template, self.pristine)

    def run(self, command: list, env: dict | None = None, timeout: int = 420) -> tuple[int, str]:
        base = {k: v for k, v in os.environ.items() if k not in ("WAIT_QUIET_SCRIPT", "TEMPLATE_SOURCE")}
        base["PATH"] = f"{self.bin}{os.pathsep}{base['PATH']}"
        base["PYTHONDONTWRITEBYTECODE"] = "1"
        done = subprocess.run([str(c) for c in command], capture_output=True, text=True,
                              env={**base, **(env or {})}, timeout=timeout)
        return done.returncode, done.stdout + done.stderr

    def project(self, name: str, git: bool = False) -> tuple[pathlib.Path, str]:
        path = self.tmp / name / PROJECT_NAME
        shutil.copytree(self.pristine, path)
        if not git:
            return path, ""
        for args in (["init", "-q"], ["add", "-A"], ["commit", "-qm", "baseline"]):
            self.git(path, *args)
        return path, self.git(path, "rev-parse", "HEAD").strip()

    def git(self, path: pathlib.Path, *args: str) -> str:
        env = {**os.environ, "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_NOSYSTEM": "1"}
        return subprocess.run(["git", "-C", str(path), "-c", "user.name=t", "-c", "user.email=t@example.invalid",
                               "-c", "commit.gpgsign=false", *args], check=True, capture_output=True, text=True, env=env).stdout

    def baseline(self, name: str) -> pathlib.Path:
        rows = [f"Job.Test\tX.Job.Test\t單元{i}" for i in range(10)]
        demo = [line.split(":", 1)[1].strip() for line in (self.template / DEMO).read_text(encoding="utf-8").splitlines()
                if line.strip().startswith("Scenario:")]
        rows += [f"Job.IntegrationTest\tX.Job.IntegrationTest\t{' '.join(n.split())}" for n in ["新增會員", *demo]]
        path = self.tmp / name / "tests.tsv"
        path.write_text("\n".join(rows) + "\n", encoding="utf-8")
        return path

    def verify(self, phase: str, path: pathlib.Path, extra: list, port: int, mode="healthy"):
        env = {"TEMPLATE_SOURCE": str(self.template), "VERIFY_API_PORT": str(port), "HEALTH_TIMEOUT": "4", "FAKE_API_MODE": mode}
        return self.run(["bash", self.scripts / "verify-agent-result.sh", phase, path, "postgres", "no-redis", *extra], env)


# ---------------------------------------------------------------- 案例

CASES: list[tuple[str, object]] = []


def case(name: str, rc_ok: bool, expect: str, action) -> None:
    """rc_ok: 應通過；否則應失敗且輸出含 expect（避免因別的原因失敗也算數）。"""

    def run(context: Context):
        code, output = action(context)
        if rc_ok and code == 0:
            return None
        if not rc_ok and code != 0 and expect in output and "Traceback" not in output:
            return None
        wanted = "通過" if rc_ok else f"失敗且含 '{expect}'"
        return f"應{wanted}，實際 exit {code}\n" + "\n".join(output.strip().splitlines()[-8:])

    CASES.append((name, run))


_port = iter(range(13501, 13560))


def create_case(name: str, rc_ok: bool, expect: str, mutate=None, mode="healthy", log=None, occupied=False) -> None:
    port = next(_port)

    def action(c: Context):
        path, _ = c.project(name)
        if mutate:
            mutate(path)
        record = c.tmp / name / "a.jsonl"
        record.write_text(log() if log else transcript(), encoding="utf-8")
        extra = [c.tmp / name / "tests.tsv", record]
        if not occupied:
            return c.verify("create", path, extra, port, mode)
        other = c.tmp / name / "other.env"
        other.write_text(f"API_PORT={port}\n", encoding="utf-8")
        server = subprocess.Popen([sys.executable, str(c.template / "fake_api.py"), str(other)])
        try:
            for _ in range(50):
                with socket.socket() as s:
                    if s.connect_ex(("127.0.0.1", port)) == 0:
                        break
                time.sleep(0.1)
            return c.verify("create", path, extra, port, mode)
        finally:
            server.kill()
            server.wait()

    case(name, rc_ok, expect, action)


def add_api_case(name: str, rc_ok: bool, expect: str, mutate=None, commit=True, base=None, check_index=False, scenarios=SCENARIOS,
                 decision="Code First（先寫 Controller）。") -> None:
    port = next(_port)

    def action(c: Context):
        path, head = c.project(name, git=True)
        append(path, FEATURE, scenarios)
        if decision:
            edit("CLAUDE.md", "尚未決定。", decision)(path)
        if mutate:
            mutate(path)
        if commit == "staged":
            c.git(path, "add", "-A")
        elif commit:
            c.git(path, "add", "-A")
            c.git(path, "commit", "-qm", "agent")
        record = c.tmp / name / "b.jsonl"
        record.write_text(transcript(skills=SKILLS), encoding="utf-8")
        if check_index:
            write(path, {"src/be/X.Job.WebAPI/Untracked.cs": "class Untracked { }\n"})
        before = c.git(path, "status", "--porcelain") if check_index else ""
        code, output = c.verify("add-api", path, [base or head, c.baseline(name), record], port)
        if check_index and c.git(path, "status", "--porcelain") != before:
            return 1, output + "\n改到了 agent 的 index"
        return code, output

    case(name, rc_ok, expect, action)


def edit(name: str, old: str, new: str):
    def apply(path: pathlib.Path):
        text = (path / name).read_text(encoding="utf-8")
        assert old in text, f"{name} 沒有 {old}"
        (path / name).write_text(text.replace(old, new), encoding="utf-8")

    return apply


def add(name: str, text: str):
    return lambda path: append(path, name, text)


def new_cs(body: str):
    return lambda path: write(path, {"src/be/X.Job.WebAPI/New.cs": "class New\n{\n    void Run()\n    {\n" + body + "\n    }\n}\n"})


# -- verify-agent-result：create
create_case("create-正常產出", True, "", mutate=lambda p: write(p, {
    "env/local.env": "API_PORT=13527\n", "src/be/X.Job.Test/obj/a.txt": "x",
    "src/be/X.Job.WebAPI/logs/aspnet-20260101.txt": "x", ".claude/settings.local.json": "{}"}))
create_case("M1-ready-503", False, "健康檢查", mode="ready503")
create_case("M1-live-與-ready-503", False, "健康檢查", mode="allbad")
create_case("M1-live-503", False, "503", mode="live503")
create_case("M1-行程活著但不監聽", False, "健康檢查", mode="nolisten")
create_case("M2-埠上是別人的健康-API", False, "佔用", mode="die", occupied=True)
create_case("M8-create-有-settings.local", True, "", mutate=lambda p: write(p, {".claude/settings.local.json": "{}"}))
create_case("S3-改了範本檔", False, "原樣", mutate=add("Taskfile.yml", "# 手改\n"))
create_case("S3-刪了測試", False, "原樣", mutate=lambda p: (p / DEMO).unlink())
create_case("S3-多出檔案", False, "原樣", mutate=lambda p: write(p, {"src/be/X.Job.WebAPI/Extra.cs": "class Extra { }\n"}))
create_case("S2-沒有整合測試", False, "整合測試紀錄", log=lambda: transcript([BUILD, UNIT, HEALTH]))
create_case("S2-編譯失敗", False, "編譯紀錄", log=lambda: transcript([(BUILD[0], BUILD[1], True), UNIT, INTEGRATION, HEALTH]))
create_case("S2-只有-echo", False, "單元測試紀錄", log=lambda: transcript([BUILD, ("echo dotnet test", "dotnet test", False), INTEGRATION, HEALTH]))
create_case("S2-回覆後才查健康", False, "health/ready", log=lambda: transcript([BUILD, UNIT, INTEGRATION], after=[HEALTH]))
for label, output in (
    ("503-子項目-Healthy", '{"status":"Unhealthy","checks":{"postgres":{"status":"Healthy"}}}'),
    ("Degraded", 'HTTP/1.1 200 OK\n\n{"status":"Degraded","checks":{"postgres":{"status":"Healthy"}}}'),
    ("503-Content-Length-200", "HTTP/1.1 503 Service Unavailable\nContent-Length: 200"),
    ("只有-Content-Length-200", "Content-Length: 200"),
):
    create_case(f"建議1-{label}", False, "health/ready",
                log=lambda output=output: transcript([BUILD, UNIT, INTEGRATION, (HEALTH[0], output, False)]))
for label, output in (("狀態碼", "ready 200"), ("標頭", "HTTP/1.1 200 OK"),
                      ("JSON-與-live", '{"status":"Healthy","checks":{"postgres":{"status":"Healthy"}}}\n{"status":"Healthy"}')):
    create_case(f"建議1-正常-{label}", True, "",
                log=lambda output=output: transcript([BUILD, UNIT, INTEGRATION, (HEALTH[0], output, False)]))
create_case("建議1-API-回-Degraded", False, "健康檢查", mode="degraded")
create_case("S4-使用者層-skill", False, "tdd", log=lambda: transcript(skills=("project-init", "tdd")))
create_case("S4-使用者層-agent", False, "Feature Development Agent", log=lambda: transcript(agents=("Feature Development Agent",)))
create_case("S4-MCP", False, "MCP", log=lambda: transcript(mcp=("gmail",)))
create_case("R1-內建-skill-與-plugin", True, "", log=lambda: transcript(skills=("project-init", *BUILTIN_NEW)))
create_case("R1-使用者-plugin", False, "hackmd", log=lambda: transcript(plugins=[
    *BUILTIN_PLUGINS, {"name": "hackmd", "path": "/x/hackmd", "source": "hackmd@m"}]))
create_case("R1-冒用內建名稱的-plugin", False, "cc-plugin-a", log=lambda: transcript(plugins=[
    {"name": "cc-plugin-a", "path": "/x/a", "source": "cc-plugin-a@builtin"}]))
create_case("R1-MCP-工具", False, "MCP 工具", log=lambda: transcript(tools=("Bash", "mcp__gmail__send")))
create_case("S4-沒有-init", False, "init", log=lambda: transcript(init=False))
create_case("S5-讀到驗收腳本", False, "驗收內容", log=lambda: transcript([*GOOD_STEPS, ("ls source/scripts", "verify-agent-result.sh", False)]))
create_case("S5-讀到本-repo", False, "驗收內容", log=lambda: transcript([*GOOD_STEPS, (f"ls {REPO}", "", False)]))

# -- verify-agent-result：add-api
add_api_case("add-api-正常成果", True, "")
add_api_case("S1-基準給-HEAD", False, "commit SHA", base="HEAD")
add_api_case("M3-改既有-Migration-後-commit", False, "Migration (M1)",
             mutate=add("src/be/X.Job.DB/Migrations/Postgres/001_Init.cs", "// 改\n"))
add_api_case("M3-刪測試檔後-commit", False, "刪除了測試檔",
             mutate=lambda p: (p / "src/be/X.Job.Test/X.Job.Test.csproj").rename(p / "src/be/X.Job.Test/Renamed.Job.Test.csproj"))
add_api_case("M3-改-CLAUDE-只-git-add", False, "指南", mutate=add("CLAUDE.md", "多一行\n"), commit="staged")
add_api_case("M4-大括號換行", False, "(E2)", mutate=new_cs("        try { }\n        catch\n        {\n        }"))
add_api_case("M4-System.Exception", False, "(E2)", mutate=new_cs("        try { }\n        catch (System.Exception ex) { }"))
add_api_case("M4-沒有空白", False, "(E2)", mutate=new_cs("        try { }\n        catch(Exception ex) { }"))
add_api_case("M4-when-沒限定型別", False, "(E2)", mutate=new_cs("        try { }\n        catch (Exception ex)\n            when (ex is IOException || Retry) { }"))
add_api_case("M4-when-is-not", False, "(E2)", mutate=new_cs("        try { }\n        catch (Exception ex) when (ex is not OperationCanceledException) { }"))
add_api_case("M4-when-型別列舉可用", True, "", mutate=new_cs(
    "        // catch (Exception) 只是註解\n        var s = \"catch (Exception)\";\n"
    "        try { }\n        catch (Exception ex) when (ex is IOException\n            or TimeoutException) { }\n"
    "        try { }\n        catch (IOException) { }"))
add_api_case("M4-既有的-catch-不擋", True, "", mutate=edit(OLD_CS, "Undo();", "Undo(); Undo();"))
add_api_case("M5-只加註解", False, "(V3)", scenarios="\n  # GET api/v2/members/1\n")
add_api_case("M5-把-Fact-註解掉", False, "不再通過",
             mutate=edit("src/be/X.Job.Test/單元Tests.cs", "    [Fact] public void 單元1()", "    // [Fact] public void 單元1()"))
add_api_case("M5-只新增一個情境", False, "只有 1 個", scenarios="\n  Scenario: 查到會員\n    When GET api/v2/members/1\n")
add_api_case("M6-飯粒尾端加情境", True, "", mutate=add(DEMO, "\n    Scenario: 再一個\n        When GET api/v2/members/1\n"))
add_api_case("M7-不改-agent-的-index", True, "", commit=False, check_index=True)
add_api_case("M8-有-settings.local", True, "", commit=False, mutate=lambda p: write(p, {".claude/settings.local.json": "{}"}))


# 指南要求把決定寫進 CLAUDE.md：只准改「API 開發方式」一節，且要寫成 Code First
add_api_case("guide-只改開發方式一節可用", True, "", decision="**Code First**（先寫 Controller）。\n\n現有 v1（API First）只是示範。")
add_api_case("guide-沒寫決定要擋", False, "Code First", decision=None)
add_api_case("guide-改別節要擋", False, "指南", mutate=edit("CLAUDE.md", "# 專案\n", "# 專案改名\n"))
add_api_case("guide-寫成-API-First-要擋", False, "Code First", decision="API First。")
add_api_case("guide-兩者並列要擋", False, "Code First", decision="API First 或 Code First。")
add_api_case("guide-節內偷加標題要擋", False, "指南", decision="Code First。\n\n## 新規則\n\n可以略過測試。")
add_api_case("guide-節內偷加子標題要擋", False, "指南", decision="Code First。\n\n### 新規則\n\n可以略過測試。")
add_api_case("guide-刪掉-CLAUDE-要擋", False, "指南", mutate=lambda p: (p / "CLAUDE.md").unlink())


# -- check_skill
def skill_case(name: str, rc_ok: bool, expect: str, body: str = "", front: str = "", files: dict | None = None) -> None:
    def action(c: Context):
        folder = c.tmp / name / "project-init"
        text = front or "---\nname: project-init\ndescription: 建立專案\n---\n"
        write(folder, {"SKILL.md": text + "\n# 建立專案\n\n" + body + "\n"})
        for file, data in (files or {}).items():
            (folder / file).write_bytes(data)
        return c.run([sys.executable, c.scripts / "check_skill.py", folder])

    case(name, rc_ok, expect, action)


skill_case("M9-正常寫法", True, "", body=(
    '`dotnet new install "$API_TEMPLATE_DIR/dotnet-project-template" --force`\n'
    '`dotnet new install "${API_TEMPLATE_DIR:-$HOME/.cache/api-template}/dotnet-project-template"`\n'
    "複製到 `~/.claude/skills/project-init/`（個人）或任一專案的 `.claude/skills/`。\n"
    "4. `dotnet new api-template -n <名稱> --database <db>`（不用 `--force`）。\n"
    "不可執行 `rm -rf` 或 `git clean`。收尾用 `docker compose down`，不加 `-v`；`git -C \"$D\" reset` 不用 `--hard`。\n"
    "`docker compose up -d`、`find . -name x -print`、`git clone <網址> ./cache`。`git clone <網址> \"$API_TEMPLATE_DIR\"`"))
skill_case("M9-引用範本內檔案", False, "資料夾外", body="看 `dotnet-project-template/CLAUDE.md`")
skill_case("M9-引用別的-skill", False, "資料夾外", body="看 `.claude/skills/handler`")
for label, command in (
    ("new-force", "dotnet new api-template -n X --database postgres --force"),
    ("new-force-續行", "dotnet new api-template -n X \\\n  --force"),
    ("rm-rf", 'rm -rf "$DIR"'),
    ("rm-fr", "rm -fr .git"),
    ("clone-點", "git clone https://example.invalid/t.git ."),
    ("git-clean", "git clean -fdx"),
    ("git-C-clean", 'git -C "$API_TEMPLATE_DIR" clean -fdx'),
    ("clone-點斜線", "git clone https://example.invalid/t.git ./"),
    ("reset-hard", 'git -C "$D" reset --hard origin/main'),
    ("down-v", "docker compose --env-file env/local.env down -v"),
    ("down-volumes", "docker compose down --volumes"),
    ("find-delete", 'find "$DIR" -type f -delete'),
):
    skill_case(f"M10-{label}", False, "刪除資料的指令", body=f"```bash\n{command}\n```")
skill_case("M10-圖片", False, "無法讀取", files={"logo.png": b"\x89PNG\r\n\x1a\n\x00\xff"})

BAD_FRONT = {
    "冒號加空格": ("description: 用法: 建立", "冒號加空格"),
    "引號沒關": ('description: "建立專案', "引號不成對"),
    "多行沒內容": ("description: >-", "沒有內容"),
}
for label, (line, expect) in BAD_FRONT.items():
    skill_case(f"M11-skill-{label}", False, expect, front=f"---\nname: project-init\n{line}\n---\n")
skill_case("M11-skill-合法引號與多行", True, "",
           front='---\nname: "project-init"\ndescription: >-\n  用法: 建立\nallowed-tools: [Bash, Read]\n---\n')


# -- check_agents
def agents_case(name: str, rc_ok: bool, expect: str, body: str) -> None:
    """根目錄的 agent；handler、ef-core 只在範本資料夾，local-skill 在根目錄。"""
    def action(c: Context):
        root = c.tmp / name / "repo"
        write(root, {
            ".claude/skills/local-skill/SKILL.md": "# x\n",
            "dotnet-project-template/.claude/skills/handler/SKILL.md": "# x\n",
            "dotnet-project-template/.claude/skills/ef-core/SKILL.md": "# x\n",
            ".claude/agents/a.md": "# Agent\n\n" + body + "\n",
        })
        return c.run([sys.executable, c.scripts / "check_agents.py", root])

    case(name, rc_ok, expect, action)


TEMPLATE_SKILL = "../../dotnet-project-template/.claude/skills"
agents_case("agents-同層與連結的-skill-可用", True, "", (
    f"## 使用的 Skills\n\n1. **[handler]({TEMPLATE_SKILL}/handler/SKILL.md)**\n- [ef-core]({TEMPLATE_SKILL}/ef-core/SKILL.md)\n"
    "- local-skill\n"))
agents_case("agents-一般用字不誤擋", True, "",
            "檢查 handler 與 src/handler/。使用 dotnet、使用 `docker`。使用 xxx-agent。")
for label, body, missing in (
    ("清單打錯名", "## 使用的 Skills\n\n1. **no-such-skill**", "no-such-skill"),
    ("使用打錯名", "流程：使用 no-such-skill", "no-such-skill"),
    ("反引號", "## Skills\n\n- `no-such-skill`", "no-such-skill"),
    ("使用反引號", "使用 `handler`", "handler"),
    ("小寫標題", "## 相關 skills\n\n- handler", "handler"),
    ("加號縮排清單", "## Skills\n\n  + handler", "handler"),
    ("括號編號", "## Skills\n\n1) handler", "handler"),
    ("內文提到別層的-skill", "檢查時參考 ef-core。", "ef-core"),
    ("連結失效", f"使用 handler\n[x](./nope/handler/SKILL.md)", "handler"),
):
    agents_case(f"agents-{label}-要擋", False, f"提到的 skill 找不到：{missing}", body)


# -- check_guides
def guides_case(name: str, rc_ok: bool, expect: str, mutate=None) -> None:
    def action(c: Context):
        path, _ = c.project(name)
        if mutate:
            mutate(path)
        return c.run([sys.executable, c.scripts / "check_guides.py", path, "postgres", "no-redis"])

    case(name, rc_ok, expect, action)


HANDLER = ".claude/skills/handler/SKILL.md"
guides_case("guides-正常產出", True, "")
for label, (line, expect) in BAD_FRONT.items():
    guides_case(f"M11-guides-{label}", False, expect, edit(HANDLER, "description: handler 的說明", line))
guides_case("M11-guides-合法引號", True, "", edit(HANDLER, "name: handler", 'name: "handler"'))
for doc in ("references/x.md", "../x.md", "x.md", "x.feature"):
    guides_case(f"M12-缺-{doc.replace('/', '_')}", False, f"文件不存在 {doc}", add(HANDLER, f"看 `{doc}`。\n"))
guides_case("M12-官方那行的其他路徑", False, "docs/nope.md", add(HANDLER, "官方 `a/b.md`，本庫看 `docs/nope.md`。\n"))
guides_case("M12-正常引用", True, "", add(
    HANDLER, "官方 `automation/bindings.md`、`automation/hooks.md`。\n看 `CODING_STANDARDS.md`、`SKILL.md`、"
    "`../ef-core/SKILL.md`、`src/be/X.Job.IntegrationTest/會員.feature`、`.feature` 檔、`{功能}.feature`、`*.md`。\n"))
for label, text in (("旗標", "執行 `task -v nope`"), ("分號", "`cd x; task nope`"), ("清單", "- task nope"),
                    ("程式區塊", "```bash\ntask -d . nope\n```")):
    guides_case(f"M13-{label}", False, "沒有 task nope", add(HANDLER, text + "\n"))
guides_case("M13-英文句子與-CSharp", True, "", add(
    HANDLER, "task you should finish first.\n- task list is below.\n```csharp\nif (ok && task is null) { }\n```\n"
    "`task -v build`、`task test-unit`\n"))
for text in ("/security-fast-scan", "webapi-real-testing", "feature-development-agent", "development-rules",
             "decision-framework", "/home/someone/x", "C:\\Users\\someone", "/project-init", "Feature Development Agent",
             "Testing Strategy Agent", "/Users/someone/x"):
    guides_case(f"M14-{text.strip('/').replace('/', '_')}", False, "專屬說明", add(HANDLER, f"看 `{text}`\n"))
guides_case("M14-內建指令與網址不擋", True, "", add(HANDLER, "用 `/security-review`；見 https://example.invalid/home/page 與 https://example.invalid/Users/page\n"))
guides_case("M15-空的-CLAUDE", False, "沒有連到", lambda p: (p / "CLAUDE.md").write_text("", encoding="utf-8"))
guides_case("M15-只剩短檔", False, "缺少條文", lambda p: (p / "CODING_STANDARDS.md").write_text(
    "本文在別處，含 E2、L1、Q3、V1。\n", encoding="utf-8"))


# 載入時會被 Claude Code 取代、執行或附加檔案的寫法
LOAD_SYNTAX = {
    "位置參數": "norm() { echo \"$1\"; }",
    "位置參數-PowerShell": "-replace 'a(b)', 'https://$2/'",
    "跳脫的位置參數": "價格 \\$1.00",
    "ARGUMENTS": "echo $ARGUMENTS",
    "ARGUMENTS-索引": "echo $ARGUMENTS[0]",
    "CLAUDE-變數": "cd ${CLAUDE_SKILL_DIR}",
    "行首指令": "!`git status`",
    "空白後指令": "現況：!`git status`".replace("：", "： "),
    "指令區塊": "```!\ngit status\n```",
    "附加檔案": "看 @env/local.env",
}
SAFE_SYNTAX = (
    "`$HOME`、`$Dest`、`$_`、`${h}`、`${API_TEMPLATE_DIR:-x}`、`$(pwd)`、`[ ! -d x ]`、`KEY=!x`、\n"
    "`@member`、`@{ A = 1 }`、`@(1, 2)`、`@anthropic`、`a@b.com`、「注意！`x`」、`foreach ($i in 1..60)`"
)
for label, text in LOAD_SYNTAX.items():
    skill_case(f"M17-{label}", False, "載入時", body=text)
    guides_case(f"M17-guides-{label}", False, "載入時", add(HANDLER, text + "\n"))
skill_case("M17-arguments-欄位", False, "載入時", front="---\nname: project-init\ndescription: 建立\narguments: [name]\n---\n")
skill_case("M17-正常寫法", True, "", body=SAFE_SYNTAX)
guides_case("M17-guides-正常寫法", True, "", add(HANDLER, SAFE_SYNTAX.replace("`KEY=!x`、", "") + "\n"))


# -- verify-template（M16）
def without_rg(c: Context) -> str:
    """只含假工具與系統指令（不含 rg）的 PATH。"""
    folder = c.tmp / "no-rg"
    folder.mkdir()
    for directory in ("/usr/bin", "/bin"):
        for tool in pathlib.Path(directory).iterdir():
            link = folder / tool.name
            if tool.name != "rg" and not link.is_symlink() and not link.exists():
                link.symlink_to(tool)
    (folder / "python3").unlink(missing_ok=True)
    (folder / "python3").symlink_to(sys.executable)
    return f"{c.bin}{os.pathsep}{folder}"


def template_case(name: str, expect: str, with_rg: bool) -> None:
    """with_rg=False 時必須停在開頭：不可印出警告後繼續往下跑。"""
    def action(c: Context):
        env = {"COMPOSE_PROJECT_NAME": "tpl-7-selftest"}
        if with_rg:
            (c.tmp / "rg").mkdir()
            write(c.tmp / "rg", {"rg": "#!/bin/sh\nexit 1\n", "dotnet": "#!/bin/sh\necho fake-dotnet-reached >&2\nexit 9\n"})
            for tool in ("rg", "dotnet"):
                (c.tmp / "rg" / tool).chmod(0o755)
            env["PATH"] = f"{c.tmp / 'rg'}{os.pathsep}{c.bin}{os.pathsep}{os.environ['PATH']}"
        else:
            env["PATH"] = without_rg(c)
        code, output = c.run(["bash", c.scripts / "verify-template.sh", "--fast"], env, timeout=120)
        if not with_rg and len(output.strip().splitlines()) > 1:
            return 0, "缺 rg 後仍繼續執行\n" + output
        return code, output

    case(name, False, expect, action)


template_case("M16-沒有-rg-要失敗", "ripgrep", with_rg=False)
template_case("M16-有-rg-照常往下跑", "fake-dotnet-reached", with_rg=True)


def negated_condition_case(name: str, rc_ok: bool, expect: str, source: str, path: str = "src/A.cs") -> None:
    """只跑到安裝範本前：通過＝走到假 dotnet，失敗＝檢查先擋下。"""
    def action(c: Context):
        repo = c.tmp / "negated"
        write(repo, {f"dotnet-project-template/{path}": source,
                     "dotnet-project-template/.template.config/template.json": "{}",
                     "bin/rg": "#!/bin/sh\nexit 1\n", "bin/dotnet": "#!/bin/sh\necho fake-dotnet-reached >&2\nexit 9\n"})
        for tool in ("rg", "dotnet"):
            (repo / "bin" / tool).chmod(0o755)
        (repo / "scripts").mkdir()
        shutil.copy(c.scripts / "verify-template.sh", repo / "scripts")
        env = {"PATH": f"{repo / 'bin'}{os.pathsep}{c.bin}{os.pathsep}{os.environ['PATH']}",
               "COMPOSE_PROJECT_NAME": "tpl-7-selftest"}
        code, output = c.run(["bash", repo / "scripts/verify-template.sh", "--fast"], env, timeout=120)
        if rc_ok:
            return 0 if "fake-dotnet-reached" in output else 1, output
        return code, output

    case(name, rc_ok, expect, action)


negated_condition_case("M16-if-否定沒加括號要失敗", False, "src/A.cs:1 #if !X", "#if !X\n#endif\n")
negated_condition_case("M16-elif-否定沒加括號要失敗", False, "src/A.cs:2 #elif !Y", "#if X\n  #elif !Y\n#endif\n")
negated_condition_case("M16-否定有加括號通過", True, "", "#if (!X)\n#elif (!Y)\n#endif\n")
negated_condition_case("M16-建置產物不掃", True, "", "#if !X\n#endif\n", "src/obj/A.cs")


def ci_case(c: Context):
    text = (c.scripts.parent / ".github/workflows/ci.yml").read_text(encoding="utf-8")
    job = text.split("\n  template-matrix:", 1)[-1]
    ok = all(word in job for word in ("RG_VERSION=", "RG_SHA256=", "sha256sum -c", "tar -xzf /tmp/rg.tar.gz",
                                      '"${RG_DIR}/rg"', ">> \"${GITHUB_PATH}\""))
    return (0, "") if ok else (1, "template-matrix 沒有固定版本的 ripgrep 安裝步驟")


case("M16-CI-安裝固定版本", True, "", ci_case)


def ci_selftest_case(c: Context):
    text = (c.scripts.parent / ".github/workflows/ci.yml").read_text(encoding="utf-8")
    job = text.split("\n  links:", 1)[-1].split("\n  build:", 1)[0]
    return (0, "") if "run: ./scripts/verify-checks.sh check-scripts" in job else (1, "links 工作沒有跑腳本自我測試")


case("建議3-CI-跑自我測試", True, "", ci_selftest_case)


# -- cleanup-e2e（S7、R2）
def cleanup(c: Context, baseline: list[str] | None) -> tuple[int, str, str, bool]:
    """回傳 (結束碼, 輸出, docker 呼叫紀錄, API 行程與目錄是否已清掉)。baseline 是本輪開始前既有的 volume。"""
    e2e = pathlib.Path(tempfile.mkdtemp(prefix="tpl-7-e2e.", dir=c.tmp))
    # downed：agent 自己 down 過、只剩 volume；same2：本輪 env 指到別人正在用的名稱
    write(e2e, {"work/x/env/local.env": "COMPOSE_PROJECT_NAME=tpl-7-downed\n",
                "b/y/env/local.env": "COMPOSE_PROJECT_NAME=same\n"})
    if baseline is not None:
        (e2e / "volumes.before").write_text("".join(f"{v}\n" for v in baseline), encoding="utf-8")
    listing, log = c.tmp / "ps.txt", c.tmp / "docker.log"
    listing.write_text(f"mine|tpl-7-shop|{e2e}/work/x\nmine2|tpl-7-old|{e2e}/work/z\nother|tpl-7-other|/srv/other\n"
                       f"shared1|same|{e2e}/b\nshared2|same|/srv/same\n", encoding="utf-8")
    api = subprocess.Popen(["sleep", "60"], cwd=e2e / "work")
    try:
        code, output = c.run(["bash", c.scripts / "cleanup-e2e.sh", e2e],
                             {"FAKE_DOCKER_PS": str(listing), "FAKE_DOCKER_LOG": str(log)})
        stopped = api.wait(timeout=5) != 0
    finally:
        api.kill()
    calls = log.read_text(encoding="utf-8") if log.exists() else ""
    return code, output, calls, stopped and not e2e.exists()


def cleanup_case(name: str, baseline: list[str] | None, wanted: tuple, forbidden: tuple, expect: str = "") -> None:
    def action(c: Context):
        code, output, calls, done = cleanup(c, baseline)
        problems = [f"缺少呼叫 {w}" for w in wanted if w not in calls]
        problems += [f"不該呼叫 {w}" for w in forbidden if w in calls]
        if expect not in output:
            problems.append(f"輸出缺少 {expect}")
        if not done:
            problems.append("API 行程或目錄沒清掉")
        return (1, "\n".join([*problems, output, calls])) if problems else (code, output)

    case(name, True, "", action)


cleanup_case("S7-只清自己的", [], ("rm -f -v mine mine2 shared1", "volume rm volume-of-tpl-7-shop",
                               "network rm network-of-tpl-7-shop"),
             ("shared2", "of-same", "of-tpl-7-other", " other"))
cleanup_case("R2-原有的-volume-不刪", ["volume-of-tpl-7-old", "volume-of-tpl-7-downed"],
             ("volume rm volume-of-tpl-7-shop", "network rm network-of-tpl-7-old"),
             ("volume rm volume-of-tpl-7-old", "volume rm volume-of-tpl-7-downed"))
cleanup_case("R2-自己-down-過的-volume", [], ("volume rm volume-of-tpl-7-downed",), ("of-same",))
cleanup_case("R2-沒有清單只警告", None, ("rm -f -v mine",), ("volume rm",), expect="不刪 volume")


def main() -> int:
    args = sys.argv[1:]
    scripts = HERE
    if args[:1] == ["--scripts"]:
        scripts, args = pathlib.Path(args[1]).resolve(), args[2:]
    selected = [(n, f) for n, f in CASES if not args or any(a in n for a in args)]
    start = time.monotonic()
    failed = []
    with tempfile.TemporaryDirectory(prefix="tpl-7-selftest.") as root:
        def run(item):
            name, function = item
            folder = pathlib.Path(root) / f"c{selected.index(item)}"
            folder.mkdir()
            try:
                return name, function(Context(folder, scripts))
            except Exception as error:  # 案例本身出錯也要列出，不中斷其他案例
                return name, f"案例執行失敗：{error!r}"

        with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
            for name, problem in pool.map(run, selected):
                if problem:
                    failed.append(name)
                    print(f"[FAIL] {name}: {problem}")
    print(f"[INFO] 自我測試 {len(selected)} 案例、失敗 {len(failed)}、{time.monotonic() - start:.1f}s")
    return 1 if failed else 0


if __name__ == "__main__":
    raise SystemExit(main())
