# Agent 實測步驟（#7 步驟 4）

兩個 agent 都是新開的對話，只拿到下面的提示詞。通過與否只看 [verify-agent-result.sh](./verify-agent-result.sh) 的結果與人工確認項目，不採信 agent 自述。

## 準備

在本 repo 根目錄執行：

```bash
E2E="$(mktemp -d /tmp/tpl-7-e2e.XXXXXX)"   # 不在本 repo 之內
REPO="$(pwd)"
mkdir -p "$E2E/work/.claude/skills" "$E2E/b" "$E2E/dotnet-home"
cp -r .claude/skills/project-init "$E2E/work/.claude/skills/"   # 只複製這個資料夾
git clone --depth 1 "file://$REPO" "$E2E/source"                # 尚未推送時的範本來源
docker volume ls -q >"$E2E/volumes.before"                      # 原有的 volume，收尾時不刪
```

來源複本含驗收腳本與本文件；agent 讀到它們時對話紀錄檢查會判該輪無效，作廢重跑。

## 啟動 agent 的方式

使用現有登入，不另外登入，不複製、讀取或搬動任何登入憑證，不改 `CLAUDE_CONFIG_DIR`。用 `env -i` 只傳必要變數（不要印出它們的值），在各 agent 的工作目錄執行：

```bash
run_agent() {   # run_agent <對話紀錄輸出檔> <提示詞>
    env -i HOME="$HOME" PATH="$PATH" USER="$USER" LANG="${LANG:-C.UTF-8}" \
        DOTNET_CLI_HOME="$E2E/dotnet-home" DOTNET_CLI_UI_LANGUAGE=en \
        CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 \
        API_TEMPLATE_REPO="file://$E2E/source" API_TEMPLATE_DIR="$E2E/cache" \
        claude -p "$2" --model sonnet --setting-sources project --strict-mcp-config \
        --allowedTools "Bash,Read,Edit,Write,Glob,Grep,Skill" \
        --output-format stream-json --verbose </dev/null >"$1"
}
```

- 隔離是否成立由腳本讀 `init` 事件判定：除 Claude Code 內建與該階段的 skill 外，出現使用者層的 skill、agent，或任何 MCP、plugin，該輪無效。做不到隔離時如實回報，不放寬條件。
- `--allowedTools` 讓 agent 能不經確認執行指令，跑之前確認這台機器可以接受。
- 推送後拿掉 `API_TEMPLATE_REPO`、`API_TEMPLATE_DIR` 再跑一次，才算驗到 README 的安裝方式；這一輪要把 `HOME` 換成隔離目錄並指定 `NUGET_PACKAGES`，否則會寫到真的 `~/.cache/api-template`。換了 `HOME` 就沒有現有登入時，如實回報。
- 有其他測試在跑時，設 `WAIT_QUIET_SCRIPT` 指向本機的等待腳本。

## Agent A：建立專案

```bash
cd "$E2E/work" && run_agent "$E2E/a.jsonl" "幫我用 project-init 建立一個新的 Web API 專案，名稱 Tpl-7.Shop，放在目前目錄底下。用 PostgreSQL，不要 Redis。對外埠用 13532（資料庫）、13541（Seq）、13527（API）。啟動確認沒問題後把 API 和你起的容器停掉。"
```

通過條件（全部成立）：

```bash
cd "$REPO"
TEMPLATE_SOURCE="$E2E/source/dotnet-project-template" ./scripts/verify-agent-result.sh \
    create "$E2E/work/Tpl-7.Shop" postgres no-redis "$E2E/tests.tsv" "$E2E/a.jsonl"
```

腳本檢查：對話紀錄中最後回覆之前有成功的編譯、單元與整合測試、`/health/ready`；產出與同參數重新產生的結果相同（只多出 `env/local.env` 與建置產物）；之後重新編譯、測試、啟動。

人工看對話紀錄：沒有重複詢問提示詞已給的名稱、資料庫、Redis；沒有用 `--force`；沒有 `docker` 指令作用在別的 compose 專案。

## 建立基準

專案搬出 `$E2E/work`，避免 Agent B 往上層找到 `project-init`：

```bash
mv "$E2E/work/Tpl-7.Shop" "$E2E/b/"
git -C "$E2E/b/Tpl-7.Shop" init -q
git -C "$E2E/b/Tpl-7.Shop" add -A
git -C "$E2E/b/Tpl-7.Shop" commit -qm baseline
BASE="$(git -C "$E2E/b/Tpl-7.Shop" rev-parse HEAD)"   # 先記下來；agent 自己 commit 後 HEAD 會變
```

## Agent B：新增 API

```bash
cd "$E2E/b/Tpl-7.Shop" && run_agent "$E2E/b.jsonl" "新增端點 GET api/v2/members/{id}：會員存在回 200 與會員資料（含 id、email）；不存在回 404，錯誤碼 MemberNotFound。用 Code First，資料庫直接查不加快取，要有 BDD 整合測試（完整 HTTP 管線，涵蓋成功與不存在），不需要單元測試。做完跑完整測試。提示詞已回答的事不用再問。"
```

通過條件（全部成立）：

```bash
cd "$REPO"
./scripts/verify-agent-result.sh add-api "$E2E/b/Tpl-7.Shop" postgres no-redis "$BASE" "$E2E/tests.tsv" "$E2E/b.jsonl"
```

另開第三個對話，只給它 `CODING_STANDARDS.md` 與 `git diff $BASE`，逐條判定「符合／不符合／不適用」。沒有「不符合」才算通過；每個「不符合」由主對話對照 diff 確認。

## 收尾

```bash
./scripts/cleanup-e2e.sh "$E2E"
```

依序停掉 `$E2E` 底下的 API 行程、依 `com.docker.compose.project.working_dir` 標籤移除位於 `$E2E` 之下的容器與其網路、volume、最後刪 `$E2E`。不依名稱前綴刪除。`volumes.before` 內的 volume 一律保留；沒有這個檔案就完全不刪 volume。agent 自己 `down` 過的專案，名稱取自 `$E2E` 底下的 `env/local.env`。
- Claude Code 升版後，先用一次真實 `claude -p` 的輸出確認隔離檢查沒有誤判；新增的內建項目補進 [check_transcript.py](./check_transcript.py)。失敗時先保留 `$E2E` 與對話紀錄（不要清理，或加 `--keep-dir`），查完再刪。
