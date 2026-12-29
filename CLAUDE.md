# CLAUDE.md

本檔只寫在這個 repo（`dotnet new` 範本的原始碼）工作時要知道的事。用台灣用語的繁體中文回覆。

產出專案的開發規則在 [dotnet-project-template/CLAUDE.md](./dotnet-project-template/CLAUDE.md)；改範本內的程式時一併遵守，審查依 [CODING_STANDARDS.md](./dotnet-project-template/CODING_STANDARDS.md)。

## 目錄

| 路徑 | 內容 |
|------|------|
| `dotnet-project-template/` | 範本本體，也是產出專案的內容（含 `CLAUDE.md`、`.claude/skills/`） |
| `.claude/skills/project-init/` | 建立新專案的 skill，單一資料夾即可安裝到別處 |
| `scripts/` | 本機與 CI 共用的檢查 |

## 檢查

| 指令 | 用途 |
|------|------|
| `./scripts/check.sh all`（快速：`fast`） | 與 `.github/workflows/ci.yml` 同一套 |
| `./scripts/verify-template.sh` | 四種組合產出、建置、測試、啟動；`--fast` 只做產出檢查 |
| `./scripts/verify-checks.sh fast` | 檢查腳本的自我測試 |

agent 實測步驟在 [scripts/agent-e2e.md](./scripts/agent-e2e.md)。

## 修改範本

- 四種組合：`--database sqlserver|postgres` × `--redis true|false`。在原始碼內用 `/p:TemplateDb=postgres`、`/p:TemplateRedis=false` 編譯與測試各組合。
- 依組合裁切：C# 用 `#if (USE_POSTGRES)`／`#if (USE_REDIS)`，Markdown 與專案檔用 `<!--#if (...)-->`；整個檔案的取捨寫在 `dotnet-project-template/.template.config/template.json`。
- 原始碼中的 `JobBank1111` 產出時換成專案名稱。指南裡的專案、資料夾名稱一律寫成 `src/be/JobBank1111…` 路徑，含 `-` 的名稱才不會換錯。
- 產出專案的指南限制（可帶的 skill、禁用字樣、路徑必須存在）寫在 [scripts/check_guides.py](./scripts/check_guides.py)。指南裡的範例程式要貼進產出專案編譯過。
- 範本刻意以 v1 示範 API First、v2 示範 Code First。
