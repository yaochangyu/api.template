# JobBank1111

**語言**: [English](./README.md) | 繁體中文

採用 Clean Architecture、分層架構與 Result Pattern 的 .NET 10 WebAPI 專案。

## 前置需求

- .NET 10 SDK
<!--#if (USE_POSTGRES)-->
<!--#if (USE_REDIS)-->
- Docker & Docker Compose（`docker compose`，用於啟動 PostgreSQL、Redis 與 Seq）
<!--#else-->
- Docker & Docker Compose（`docker compose`，用於啟動 PostgreSQL 與 Seq）
<!--#endif-->
<!--#else-->
<!--#if (USE_REDIS)-->
- Docker & Docker Compose（`docker compose`，用於啟動 SQL Server、Redis 與 Seq）
<!--#else-->
- Docker & Docker Compose（`docker compose`，用於啟動 SQL Server 與 Seq）
<!--#endif-->
<!--#endif-->
- [go-task](https://taskfile.dev/installation/)（`task`，選用 — 下方亦附不裝 `task` 的等效指令）

## 快速開始

1. **準備本機設定並啟動（`task dev`）**

   <!-- quickstart:commands:start -->
   ```bash
   [ -f env/local.env ] || cp env/local.env.example env/local.env
   task dev
   ```
   <!-- quickstart:commands:end -->

   > `env/local.env.example` 與 `docker-compose.yml` 中的密碼**只供本機開發使用**，切勿用於正式環境。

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

<!--#if (USE_POSTGRES)-->
   > **PostgreSQL 18 資料保存**：`docker-compose.yml` 依官方 `postgres:18-alpine` 映像將資料掛載於 `pg_data:/var/lib/postgresql`，容器重建後資料仍會保留。
   >
   > **時間精度**：PostgreSQL 的 `timestamp with time zone` 只存到微秒（6 位小數），新增當下回傳的時間可能比資料庫內的值多一位；本專案不做截斷。

<!--#else-->
   > **SQL Server 2022 提醒**：若沿用舊版 SQL Server 2019 的本機 volume，升級為 2022 後資料檔會自動升級且無法降回。

<!--#endif-->
   > **覆寫埠號**：`docker-compose.yml` 支援以
<!--#if (USE_POSTGRES)-->
   > `POSTGRES_PORT`（預設 `5432`）、
<!--#else-->
   > `SQL_PORT`（預設 `1433`）、
<!--#endif-->
<!--#if (USE_REDIS)-->
   > `REDIS_PORT`（預設 `6379`）、`REDIS_ADMIN_PORT`（預設 `8006`）、
<!--#endif-->
   > `SEQ_PORT`（預設 `5341`）與 `API_PORT`（預設 `9527`）覆寫對外埠號。
   > 修改 `env/local.env` 的埠號時，請同步更新同一檔案中的 `SYS_DATABASE_CONNECTION_STRING`、
<!--#if (USE_REDIS)-->
   > `SYS_REDIS_URL`、
<!--#endif-->
   > `SYS_SEQ_URL` 與 `ASPNETCORE_URLS`（或直接以 shell 環境變數覆寫）。

2. **驗證健康檢查與 API**
   ```bash
   # 程式活著（Liveness）-> 200 {"status":"Healthy"}
   curl http://localhost:9527/health/live

   # 相依服務可用（Readiness）-> 200
   curl http://localhost:9527/health/ready

   # OpenAPI 規格（Development 環境）
   curl http://localhost:9527/openapi/v1.json

   # 新增與查詢會員
   curl -i -X POST http://localhost:9527/api/v2/members \
     -H "Content-Type: application/json" \
     -d '{"email":"alice@example.com","name":"Alice","age":25}'

   curl "http://localhost:9527/api/v2/members:offset" \
     -H "x-page-size: 10" \
     -H "x-page-index: 0"
   ```

3. **執行測試**
   ```bash
   dotnet test src/be/JobBank1111.Job.Test/JobBank1111.Job.Test.csproj
   dotnet test src/be/JobBank1111.Job.IntegrationTest/JobBank1111.Job.IntegrationTest.csproj
   ```

## 資料庫 Migration

修改實體後（例如在 `src/be/JobBank1111.Job.DB/Entities/Member.cs` 加上 `public string? Phone { get; set; }`），新增 Migration 並套用：

```bash
task ef-migration-add MIGRATION_NAME=AddMemberPhone
task ef-database-update
```

未安裝 `task` 時（先執行過 `dotnet tool restore`，且 `env/local.env` 已存在）：

<!-- migration:add:start -->
```bash
(cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef migrations add AddMemberPhone --context MemberDbContext)
(cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef database update --context MemberDbContext)
```
<!-- migration:add:end -->

<!--#if (!USE_REDIS)-->
## 快取

快取只存在單一執行個體的記憶體內。部署多個執行個體時，快取內容與分頁失效不會互相同步；擴充多台前請改用各執行個體共享的分散式快取。

<!--#endif-->
## 安全性提醒

本專案**預設沒有內建登入驗證**：假登入（`Signin`）僅於 `Development` 環境啟用。正式上線前，請於 `src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs` 將 `Signin` 替換為真實的驗證機制（例如 JWT Bearer 或 Cookie Authentication）。
