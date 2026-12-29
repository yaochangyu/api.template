# Migration 策略

條文是 [CODING_STANDARDS.md](../../../../CODING_STANDARDS.md) 的 M1～M5。

## 指令

需要 `env/local.env`（範例是 `env/local.env.example`）與 `dotnet tool restore`。

```bash
task ef-migration-add MIGRATION_NAME=AddMemberPhone
task ef-database-update
```

沒有 `task` 時：

```bash
(cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef migrations add AddMemberPhone --context MemberDbContext)
(cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef database update --context MemberDbContext)
```

套用或回滾到指定的 Migration：在上面的 `database update` 後面加 Migration 名稱（`0` 代表全部回滾）。

環境變數 `SYS_DATABASE_CONNECTION_STRING` 優先於 `env/local.env`。執行 `database update` 前確認它指向哪個資料庫。

<!--#if (USE_POSTGRES)-->
產生的檔案在 `src/be/JobBank1111.Job.DB/Migrations/Postgres`。
<!--#else-->
產生的檔案在 `src/be/JobBank1111.Job.DB/Migrations/SqlServer`。
<!--#endif-->

## 產生後檢查

- 看 `Up()`／`Down()` 是否只含預期的變更；`Down()` 還原不了時寫註解。
- 三個檔案（Migration、Designer、ModelSnapshot）一起提交。
- 已合併的 Migration 不改；改錯就另建一個。還沒套用、也沒合併的可用 `dotnet tool run dotnet-ef migrations remove` 移除。
- 多個分支的 Migration 衝突：刪掉本分支尚未合併的 Migration，`ModelSnapshot` 改採主分支版本，再重新 `migrations add`；已合併的不動。
- 整合測試啟動時以 `MigrateAsync` 套用（[DbContextExtensions.cs](../../../../src/be/JobBank1111.Job.IntegrationTest/DbContextExtensions.cs)），跑一次即可驗證。

## 既有資料表的變更

- 新增欄位：可為 null，或給預設值。要 NOT NULL 就分三步：加可為 null 欄位 → 回填 → 改 NOT NULL。
- 改名、改型別、刪欄位：先加新、搬資料、下一次部署才移除舊的。尚未上線時可直接改，在變更說明註明。
<!--#if (USE_POSTGRES)-->
- 大表建索引用 `CREATE INDEX CONCURRENTLY`，不能在交易內：`migrationBuilder.Sql("...", suppressTransaction: true)`。
<!--#else-->
- 大表建索引考慮 `WITH (ONLINE = ON)`（以 `migrationBuilder.Sql` 撰寫，需支援線上索引作業的 SQL Server 版本）。
<!--#endif-->

應用程式啟動時不自動套用 Migration。正式環境由人審查並備份後套用。
