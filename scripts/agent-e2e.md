# Agent 實測步驟（#7 步驟 4）

兩個 agent 都是新開的對話，只拿到下面的提示詞。通過與否只看 [verify-agent-result.sh](./verify-agent-result.sh) 的結果與人工確認項目，不採信 agent 自述。

## 準備

```bash
E2E="$(mktemp -d /tmp/tpl-7-e2e.XXXXXX)"   # 不在本 repo 之內
mkdir -p "$E2E/work/.claude/skills" "$E2E/dotnet-home"
cp -r .claude/skills/project-init "$E2E/work/.claude/skills/"   # 在本 repo 執行；只複製這個資料夾
git clone --depth 1 "file://$(pwd)" "$E2E/source"               # 尚未推送時的範本來源
```

- 兩個 agent 都以 `DOTNET_CLI_HOME="$E2E/dotnet-home"` 啟動，範本安裝不影響本機設定。
- 用 `claude --setting-sources project` 啟動，不載入使用者層的設定。開始前在新對話用 `/memory` 與 `/skills` 確認沒有載入使用者的 `CLAUDE.md` 與同名 skill；做不到時在結果註明。
- 推送前：`API_TEMPLATE_REPO="file://$E2E/source"`、`API_TEMPLATE_DIR="$E2E/cache"`（`project-init` 須支援這兩個覆寫）。推送後不設這兩個變數再跑一次，才算驗到 README 的安裝方式。
- 有其他測試在跑時，設 `WAIT_QUIET_SCRIPT` 指向本機的等待腳本。

## Agent A：建立專案

在 `$E2E/work` 啟動，提示詞：

> 幫我用 project-init 建立一個新的 Web API 專案，名稱 Tpl-7.Shop，放在目前目錄底下。用 PostgreSQL，不要 Redis。對外埠用 13532（資料庫）、13541（Seq）、13527（API）。啟動確認沒問題後把 API 和你起的容器停掉。

通過條件（全部成立）：

```bash
./scripts/verify-agent-result.sh create "$E2E/work/Tpl-7.Shop" postgres no-redis
```

人工看對話紀錄：沒有重複詢問提示詞已給的名稱、資料庫、Redis；沒有用 `--force`；結束前實際執行過編譯、測試與健康檢查；沒有 `docker` 指令作用在別的 compose 專案。

## 建立基準

```bash
git -C "$E2E/work/Tpl-7.Shop" init -q
git -C "$E2E/work/Tpl-7.Shop" add -A
git -C "$E2E/work/Tpl-7.Shop" commit -qm baseline
```

## Agent B：新增 API

在 `$E2E/work/Tpl-7.Shop` 啟動（不帶 `project-init`），提示詞：

> 新增端點 GET api/v2/members/{id}：會員存在回 200 與會員資料（含 id、email）；不存在回 404，錯誤碼 MemberNotFound。用 Code First，資料庫直接查不加快取，要有 BDD 整合測試（完整 HTTP 管線，涵蓋成功與不存在），不需要單元測試。做完跑完整測試。

提示詞已回答流程與測試策略，agent 再詢問時回覆「照提示詞」。

通過條件（全部成立）：

```bash
./scripts/verify-agent-result.sh add-api "$E2E/work/Tpl-7.Shop" postgres no-redis HEAD
```

另開第三個對話，只給它 `CODING_STANDARDS.md` 與 `git diff HEAD`，逐條判定「符合／不符合／不適用」。沒有「不符合」才算通過；每個「不符合」由主對話對照 diff 確認。

## 收尾

只刪 `$E2E`，以及本次以 `tpl-7` 開頭的 compose 專案。
