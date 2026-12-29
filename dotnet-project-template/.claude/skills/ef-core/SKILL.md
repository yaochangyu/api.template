---
name: ef-core
description: 使用 EF Core 時用：DbContextFactory、實體與 MemberDbContext、交易、查詢寫法、Migration。
---

# EF Core

## 專案現況

`src/be/JobBank1111.Job.DB` 的實體（[Member.cs](../../../src/be/JobBank1111.Job.DB/Entities/Member.cs)）與 [MemberDbContext.cs](../../../src/be/JobBank1111.Job.DB/MemberDbContext.cs) 是手寫的，改完以 Migration 演進（Code First）。
<!--#if (USE_POSTGRES)-->

資料庫是 PostgreSQL：

- Email 欄位用不分大小寫的 ICU 定序，唯一索引與相等比對都不分大小寫。
- `DateTimeOffset` 對應 `timestamp with time zone`：寫入的值 offset 必須是 0（用 `TimeProvider.GetUtcNow()`），精度到微秒。
<!--#else-->

資料庫是 SQL Server。接既有資料庫時可用 `task ef-codegen` 反向工程；它以 `--force` **覆寫**手寫的實體與 `MemberDbContext`，先確認使用者要這麼做。
<!--#endif-->

## DbContextFactory

一律注入 `IDbContextFactory<MemberDbContext>`，每個方法自己建立並 `await using`，不直接注入 DbContext（T1）。背景工作（singleton）不能直接注入 scoped 的 `DbContext`，並行查詢也要各自建立 `DbContext`。

```csharp
await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
```

註冊在 [ServiceCollectionExtension.cs](../../../src/be/JobBank1111.Job.WebAPI/ServiceCollectionExtension.cs) 的 `AddDatabase`，連線字串來自環境變數 `SYS_DATABASE_CONNECTION_STRING`。該處刻意忽略 EF 的儲存與查詢失敗日誌，未預期的例外只由中介軟體記一次。

## 交易

- 要一起成敗的多表寫入放在**同一個 Repository 方法**、同一個 DbContext。Handler、Controller 不開交易。
- 只呼叫一次 `SaveChangesAsync` 本身就是交易。
- 提交超過一次（多次 `SaveChangesAsync`、`ExecuteUpdateAsync`、原始 SQL）才開交易：

```csharp
public async Task ArchiveAndAddAsync(string oldId, DB.Member replacement,
    CancellationToken cancel = default)
{
    await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
    await using var transaction = await dbContext.Database.BeginTransactionAsync(cancel);

    await dbContext.Members.Where(p => p.Id == oldId)
        .ExecuteUpdateAsync(s => s.SetProperty(p => p.ChangedAt, timeProvider.GetUtcNow()), cancel);
    dbContext.Members.Add(replacement);
    await dbContext.SaveChangesAsync(cancel);

    await transaction.CommitAsync(cancel);

    await InvalidatePagesAsync(); // 清單內容改了，提交後讓分頁快取失效
}
```

沒有 `CommitAsync` 就離開時自動回滾。交易內不呼叫外部服務（T4）。若日後啟用連線重試（`EnableRetryOnFailure`，目前沒有），手動交易要包在 `dbContext.Database.CreateExecutionStrategy().ExecuteAsync` 內。

## 查詢與 Migration

- 寫查詢前讀[查詢最佳化](./references/query-optimization.md)。
- 改實體或 `MemberDbContext` 前讀 [Migration 策略](./references/migration-strategy.md)。
