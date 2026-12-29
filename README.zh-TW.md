# api.template — WebAPI 開發範本

**語言**: [English](./README.md) | 繁體中文

.NET WebAPI 開發範本，實踐 **Clean Architecture**、**分層架構** 與 **Result Pattern** 的最佳實踐。

## 🧩 作為 `dotnet new` 範本使用

依選擇的資料庫（`sqlserver` / `postgres`）與 Redis（`true` / `false`）產出乾淨專案；未選用的資料庫套件、Migration、compose 服務與 Redis 程式碼皆不會出現在產出專案中。

> **重要提醒**：本機資料夾安裝為路徑參照，請勿移動或刪除 `~/.cache/api-template`（Windows 為 `$HOME\.cache\api-template`），否則後續執行 `dotnet new` 會失敗（exit `103`）。

### 安裝（最新版）

**macOS / Linux (bash / zsh)**
```bash
git clone --depth 1 https://github.com/yaochangyu/api.template.git ~/.cache/api-template && dotnet new install ~/.cache/api-template/dotnet-project-template
```

**Windows (PowerShell)**
```powershell
git clone --depth 1 https://github.com/yaochangyu/api.template.git "$HOME\.cache\api-template"
dotnet new install "$HOME\.cache\api-template\dotnet-project-template"
```

### 固定版本（commit）

本 repo 沒有 tag，以 commit SHA 固定版本（`git clone --branch` 不接受 SHA）。快取資料夾須尚未存在：

**macOS / Linux (bash / zsh)**
```bash
git init ~/.cache/api-template && cd ~/.cache/api-template &&
git remote add origin https://github.com/yaochangyu/api.template.git &&
git fetch --depth 1 origin <commit-sha> && git checkout FETCH_HEAD &&
dotnet new install ~/.cache/api-template/dotnet-project-template
```

**Windows (PowerShell)**
```powershell
git init "$HOME\.cache\api-template"
git -C "$HOME\.cache\api-template" remote add origin https://github.com/yaochangyu/api.template.git
git -C "$HOME\.cache\api-template" fetch --depth 1 origin <commit-sha>
git -C "$HOME\.cache\api-template" checkout FETCH_HEAD
dotnet new install "$HOME\.cache\api-template\dotnet-project-template"
```

### 產生新專案

```bash
# 預設（SQL Server + Redis）
dotnet new api-template -n Acme.Shop-Api

# PostgreSQL 且不使用 Redis
dotnet new api-template -n Acme.Shop-Api --database postgres --redis false
```

- `--database`：`sqlserver`（預設）或 `postgres`
- `--redis`：`true`（預設）或 `false`
- **專案名稱（`-n`）規則**：僅允許英文字母、數字、`.`、`-` 與 `_`，至少包含一個英文字母、開頭與結尾須為英文字母或數字、不可有連續的 `..`、長度 ≤ 45 字元、不可含空白或 C# 保留字（如 `class`、`namespace`），且首段不可與 BCL／核心套件衝突（如 `System`、`Microsoft`）。合法範例：`Acme.Shop`、`my-app`、`my_app`、`Acme.Shop-Api`、`123App`。

### 更新

**macOS / Linux (bash / zsh)**
```bash
git -C ~/.cache/api-template pull --ff-only && dotnet new install ~/.cache/api-template/dotnet-project-template --force
```

**Windows (PowerShell)**
```powershell
git -C "$HOME\.cache\api-template" pull --ff-only
dotnet new install "$HOME\.cache\api-template\dotnet-project-template" --force
```

### 移除

**macOS / Linux (bash / zsh)**
```bash
dotnet new uninstall ~/.cache/api-template/dotnet-project-template
```

**Windows (PowerShell)**
```powershell
dotnet new uninstall "$HOME\.cache\api-template\dotnet-project-template"
```

## 🤖 用 skill 建立專案與開發

### 安裝 `project-init`

`project-init` 是單一資料夾的 skill，複製到 `~/.claude/skills/`（個人）或任一專案的 `.claude/skills/` 即可使用。以下假設已照上面的步驟 clone 到快取資料夾；更新時重跑同一指令。

**macOS / Linux (bash / zsh)**
```bash
mkdir -p ~/.claude/skills && cp -r ~/.cache/api-template/.claude/skills/project-init ~/.claude/skills/
```

**Windows (PowerShell)**
```powershell
New-Item -ItemType Directory -Force "$HOME\.claude\skills" | Out-Null
Copy-Item -Recurse -Force "$HOME\.cache\api-template\.claude\skills\project-init" "$HOME\.claude\skills\"
```

### 使用

在任意目錄開啟 Claude Code，輸入 `/project-init`，或直接說「建立一個新的 Web API 專案，名稱 Acme.Shop，用 PostgreSQL、不要 Redis」。它會檢查環境、產生專案，並實際編譯、測試、啟動到健康檢查通過才回報完成。需要 .NET 10 SDK、Git 與 Docker。

來源與快取位置可用環境變數 `API_TEMPLATE_REPO`、`API_TEMPLATE_DIR` 覆寫。PowerShell 指令尚未在 Windows 上實測。

### 在產出的專案裡開發

專案帶有 `CLAUDE.md`、`CODING_STANDARDS.md` 與 8 個 skill（`api-development`、`handler`、`repository-design`、`error-handling`、`middleware`、`ef-core`、`caching-strategy`、`bdd-testing`），在專案目錄開啟 Claude Code 即可使用。

## 📋 快速開始

### 前置需求
- .NET 10 SDK
- Docker & Docker Compose（`docker compose`，用於啟動 SQL Server、Redis 與 Seq）
- [go-task](https://taskfile.dev/installation/)（`task`，選用 — 下方亦附不裝 `task` 的等效指令）
  - macOS / Linux：`brew install go-task` 或 `sh -c "$(curl -fsSL https://taskfile.dev/install.sh)" -- -d -b ~/.local/bin`
  - Windows：`winget install Task.Task`
- Git

### 基本步驟

1. **檢出專案**
   ```bash
   git clone https://github.com/yaochangyu/api.template.git
   cd api.template/dotnet-project-template
   ```

2. **準備本機設定並以單一指令啟動（`task dev`）**

   <!-- quickstart:commands:start -->
   ```bash
   [ -f env/local.env ] || cp env/local.env.example env/local.env
   task dev
   ```
   <!-- quickstart:commands:end -->

   `task dev` 會依序啟動 SQL Server、Redis、Redis Admin 與 Seq（`docker compose --env-file env/local.env up -d --wait`）、還原 repo 內固定的 local tools（`dotnet tool restore`，包含 `dotnet-ef`、`nswag.consolecore` 與 `refitter`；單獨執行 `task codegen-api` 前亦須先執行 `dotnet tool restore`）、執行 EF Core Migration（`task ef-database-update`），最後以 `--local` 啟動 WebAPI（`env/local.env` 已排除於版控外）。

   <details>
   <summary>未安裝 <code>task</code> 時的等效指令</summary>

   <!-- quickstart:no-task:start -->
   ```bash
   [ -f env/local.env ] || cp env/local.env.example env/local.env
   docker compose --env-file env/local.env up -d --wait
   dotnet tool restore
   dotnet build src/be/JobBank1111.Job.Management.sln
   (cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef database update --context MemberDbContext)
   dotnet run --project src/be/JobBank1111.Job.WebAPI --no-build -- --local
   ```
   <!-- quickstart:no-task:end -->

   </details>

   > **SQL Server 2022 提醒**：既有本機 SQL Server 2019 volume 升級為 2022 後會被自動升級且不能降回。

   > **覆寫埠號**：`docker-compose.yml` 支援以 `SQL_PORT`（預設 `1433`）、`REDIS_PORT`（預設 `6379`）、`REDIS_ADMIN_PORT`（預設 `8006`）、`SEQ_PORT`（預設 `5341`）與 `API_PORT`（預設 `9527`）覆寫對外埠號。修改 `env/local.env` 的埠號時，請一併更新同一檔案相鄰的 `SYS_DATABASE_CONNECTION_STRING`、`SYS_REDIS_URL`、`SYS_SEQ_URL` 與 `ASPNETCORE_URLS`（或直接以 shell 環境變數覆寫，環境變數優先於 `env/local.env`）。

3. **驗證健康檢查與 API**
   ```bash
   # 程式活著（Liveness）-> 200 {"status":"Healthy"}
   curl http://localhost:9527/health/live

   # 相依服務可用（Readiness，檢查 SQL Server 與 Redis）-> 200 {"status":"Healthy","checks":{"sqlserver":{"status":"Healthy"},"redis":{"status":"Healthy"}}}
   curl http://localhost:9527/health/ready

   # OpenAPI 規格（Development 環境）
   curl http://localhost:9527/openapi/v1.json

   # 新增與查詢會員（POST 回傳 204 No Content）
   curl -i -X POST http://localhost:9527/api/v2/members \
     -H "Content-Type: application/json" \
     -d '{"email":"alice@example.com","name":"Alice","age":25}'

   curl "http://localhost:9527/api/v2/members:offset" \
     -H "x-page-size: 10" \
     -H "x-page-index: 0"
   ```

4. **執行測試**
   ```bash
   dotnet test src/be/JobBank1111.Job.Management.sln   # 執行所有單元與整合測試
   ```

   於儲存庫根目錄執行本機與 CI 共用的完整檢查（連結、`-warnaserror` 編譯、單元測試、漏洞檢查、整合測試與 quickstart）：
   ```bash
   ./scripts/check.sh all   # 僅跑快速檢查（不需 Docker）可改用 ./scripts/check.sh fast
   ```

   > **Docker 連線設定（`DOCKER_HOST`）**：Testcontainers 預設會自動偵測本機 Docker socket／named pipe。若環境僅開放 TCP（例如 `tcp://127.0.0.1:2375`）或使用遠端 Docker，請於執行測試前設定環境變數 `DOCKER_HOST=tcp://<host>:2375`（或於 `~/.testcontainers.properties` 設定 `docker.host`）。

## 📁 目錄結構

```
api.template/
├── .claude/
│   └── skills/
│       └── project-init/             # 建立新專案的 skill（可單獨安裝）
│
├── dotnet-project-template/          # 主要 .NET 專案（即產出專案的內容）
│   ├── CLAUDE.md                     # 產出專案的 AI 助理規則
│   ├── CODING_STANDARDS.md           # 程式審查標準
│   ├── .claude/skills/               # 8 個開發 skill
│   ├── src/be/                       # 後端程式碼
│   │   ├── JobBank1111.Infrastructure/    # 共用基礎設施（快取、日誌、TraceContext）
│   │   ├── JobBank1111.Job.Contract/      # API 契約 & 自動生成的 Client
│   │   ├── JobBank1111.Job.DB/            # EF Core DbContext & Entity
│   │   ├── JobBank1111.Job.WebAPI/        # API Controller 與中介軟體
│   │   ├── JobBank1111.Job.Test/          # 單元測試 (Xunit)
│   │   └── JobBank1111.Job.IntegrationTest/ # 整合測試 (Reqnroll/BDD)
│   │
│   ├── doc/                          # API 規格文檔
│   │   └── openapi.yml               # OpenAPI 規格（Swagger）
│   │
│   ├── env/                          # 環境配置
│   │   └── local.env.example         # 本機環境變數範例檔（複製為 local.env 使用）
│   │
│   ├── k8s/                          # Kubernetes 部署配置
│   ├── docker-compose.yml            # 本機開發環境（SQL Server、Redis、Seq）
│   └── Taskfile.yml                  # 常用任務（dev、建置、測試、Migration）
│
├── scripts/                          # 本機與 CI 共用的檢查
├── CLAUDE.md                         # 在本 repo 工作的規則
├── tree.md                           # 完整檔案清單
└── .archive/                         # 已完成的計畫文檔（用於參考）
```

## 🏗️ 核心架構

### 分層設計

```
HTTP Request
     ↓
[ Middleware Layer ]      # 日誌、認證、TraceContext、錯誤處理
     ↓
[ Controller Layer ]      # HTTP 路由與請求驗證（MemberController.cs）
     ↓
[ Handler Layer ]         # 業務邏輯（MemberHandler.cs）
     ↓
[ Repository Layer ]      # 資料存取抽象（MemberRepository）
     ↓
[ EF Core DbContext ]     # ORM 實現
     ↓
[ Database ]              # SQL Server / PostgreSQL
```

### 核心概念

#### 1. **API 開發方式**

根據專案階段選擇合適的開發方式（**必須擇一，不得混用**）：

| 方式 | 何時使用 | 代表檔案 |
|------|--------|--------|
| **API First** | API 規格已確定，自動產生 Controller | `MemberV1ControllerImpl.cs` |
| **Code First** | 直接實作 Controller，無規格自動生成 | `MemberController.cs` |

👉 兩種流程的做法：[api-development](./dotnet-project-template/.claude/skills/api-development/SKILL.md)

#### 2. **其他核心概念**

寫法與範例以各指南為準：

- Result Pattern 與錯誤回應：[error-handling](./dotnet-project-template/.claude/skills/error-handling/SKILL.md)
- TraceContext（請求追蹤）與日誌：[middleware](./dotnet-project-template/.claude/skills/middleware/SKILL.md)
- 分層與 Repository：[handler](./dotnet-project-template/.claude/skills/handler/SKILL.md)、[repository-design](./dotnet-project-template/.claude/skills/repository-design/SKILL.md)
- 非同步 I/O：[handler 的非同步一節](./dotnet-project-template/.claude/skills/handler/SKILL.md#非同步)

#### 3. **登入驗證（範本未內建）**

- 範本**沒有內建登入驗證**：假登入（`Signin`）只在 `Development` 環境有效；其他環境（如 `Production`）在加上真正的登入驗證前，未登入請求（含未知路徑）一律回傳 `401`（標記 `AllowAnonymous` 的端點如 `/health/live`、`/health/ready` 除外）。
- **替換位置**：上線前請在 [`TraceContextMiddleware.cs`](./dotnet-project-template/src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs) 替換 `Signin` 為真實的驗證機制（例如 JWT Bearer 或 Cookie Authentication）。

## 🛠️ 開發工作流

### 典型的 API 端點實現流程

在產出的專案（或於 `dotnet-project-template/` 目錄開啟 Claude Code）中使用這些 skill。假設要實作「取得會員列表」端點：

1. **選擇開發方式**（API First 或 Code First）
   ```bash
   /api-development
   ```

2. **設計資料存取層**
   ```bash
   /repository-design
   ```

3. **實作業務邏輯層**
   ```bash
   /handler
   ```

4. **實作 Controller**
   ```bash
   /api-development
   ```

5. **實作 BDD 測試**
   ```bash
   /bdd-testing
   ```

6. **檢查完整性**
   ```bash
   dotnet test
   dotnet build
   ```

## 📖 進階指南

| 工作項 | 文件 |
|--------|------|
| 在本 repo 改範本 | [CLAUDE.md](./CLAUDE.md) |
| 產出專案的開發規則 | [dotnet-project-template/CLAUDE.md](./dotnet-project-template/CLAUDE.md) |
| 設計 API 端點、Controller | [api-development](./dotnet-project-template/.claude/skills/api-development/SKILL.md) |
| 撰寫整合測試 | [bdd-testing](./dotnet-project-template/.claude/skills/bdd-testing/SKILL.md) |
| 快取設計 | [caching-strategy](./dotnet-project-template/.claude/skills/caching-strategy/SKILL.md) |
| 安全檢查（不帶進產出專案） | [.claude/skills/](./.claude/skills/) 的 `security-*` |
| 程式審查標準 | [CODING_STANDARDS.md](./CODING_STANDARDS.md) |
| BDD/Gherkin 寫法 | [reqnroll-best-practices.md](./dotnet-project-template/docs/development/reqnroll-best-practices.md) |

## 🔧 常用命令

```bash
# 開發
task dev                                                         # 一鍵啟動（compose + Migration + API）
dotnet build src/be/JobBank1111.Job.Management.sln               # 編譯整個解決方案
dotnet run --project src/be/JobBank1111.Job.WebAPI -- --local    # 讀取 env/local.env 啟動 API 伺服器
dotnet watch run --project src/be/JobBank1111.Job.WebAPI -- --local  # 熱重載模式

# 測試
dotnet test src/be/JobBank1111.Job.Management.sln                # 執行所有測試（單元 + 整合）
dotnet test src/be/JobBank1111.Job.Management.sln --filter FullyQualifiedName~Member # 執行特定測試

# 資料庫遷移（透過 Taskfile 使用 repo 內固定的 dotnet-ef 與 MemberDbContextFactory）
task ef-migration-add MIGRATION_NAME=AddMemberTable
task ef-database-update

# Docker
docker compose --env-file env/local.env up -d --wait             # 啟動本機開發環境
docker compose down                                              # 關閉開發環境
docker compose logs -f                                           # 查看容器日誌
```

## 🎯 開發政策

### 必須遵守

- ✅ **分層架構**：Controller → Handler → Repository → DbContext
- ✅ **不可變物件**：使用 record 與 init 屬性
- ✅ **異步操作**：所有 I/O 都使用 async/await
- ✅ **Result Pattern**：統一的成功/失敗型態
- ✅ **TraceContext**：每個請求攜帶 TraceId
- ✅ **BDD 測試**：整合測試使用 Gherkin/Reqnroll

### 禁止

- ❌ 混用 API First 和 Code First 開發方式
- ❌ 跳過 async/await（同步 I/O 會阻塞執行緒）
- ❌ 直接在 Controller 撰寫業務邏輯（違反分層設計）
- ❌ Mock 資料庫（任何測試都一樣；需要資料庫時用真實 Docker 容器）

## 🏗️ 架構決策

**移除 Swagger 套件，改用 .NET 10 原生 OpenAPI** (commit 15bcdf5)
- 已移除：Swashbuckle.AspNetCore、Swashbuckle.AspNetCore.ReDoc、Scalar.AspNetCore  
- 改用：Microsoft.AspNetCore.OpenApi（.NET 10 內置支援）
- Program.cs 更新：`app.MapOpenApi()` 用於原生 OpenAPI 端點
- 優勢：更簡潔、依賴更少、框架原生整合

## 📞 疑問與支援

- 在本 repo 工作：查閱 [CLAUDE.md](./CLAUDE.md)
- 開發決策與技術問題：查閱[產出專案的 CLAUDE.md](./dotnet-project-template/CLAUDE.md) 與各 skill

---

**版本**: api.template v1.0  
**最後更新**: 2026-12-29  
**文件用途**: 適合人類與 AI Agent 閱讀
