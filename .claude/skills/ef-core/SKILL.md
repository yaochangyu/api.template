---
name: ef-core
description: EF Core 操作與最佳化技能，協助開發者正確使用 Entity Framework Core，包含 DbContextFactory 模式、查詢最佳化、Migration 管理與反向工程。
---

### ⚠️ 前置條件
本 SKILL 須搭配閱讀：[開發規則](../../development-rules.md)

# EF Core Skill

## 描述
EF Core 操作與最佳化技能，協助開發者正確使用 Entity Framework Core，包含 DbContextFactory 模式、查詢最佳化、Migration 管理等。

## 職責
- DbContextFactory 使用指導
- 查詢最佳化（AsNoTracking、Include）
- Migration 管理
- 反向工程（Database First）

## 注意事項

### EF Core 與 API 開發流程無關

Entity Framework Core 是資料存取基礎設施，不受「API First vs Code First」選擇影響：
- **API First**：自動產生的 Handler 使用 Repository 存取 EF Core 實體
- **Code First**：手動實作的 Handler 使用 Repository 存取 EF Core 實體
- **結果**：EF Core 操作與最佳化代碼完全相同

因此本 SKILL 未區分 API 開發流程，所有 EF Core 實作指導均適用於兩種方式。

👉 **API 開發流程選擇** → 參考 [`/api-development` SKILL](../api-development/SKILL.md)

## 核心原則

### 1. DbContextFactory 模式

一律用 `IDbContextFactory`，不直接注入 `DbContext`。本節是唯一說明處。

```csharp
// ✅ 正確：使用 Factory 模式
public class MemberRepository(IDbContextFactory<MemberDbContext> dbContextFactory)
{
    public async Task<int> CountAsync(CancellationToken cancel = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
        return await dbContext.Members.CountAsync(cancel);
    }
}

// ❌ 錯誤：直接注入 DbContext
public class MemberRepository(MemberDbContext dbContext) // 生命週期問題
```

背景工作（singleton）不能直接注入 scoped `DbContext`；並行查詢也需要各自的 `DbContext`。

註冊方式見 [ServiceCollectionExtension.cs](../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/ServiceCollectionExtension.cs) 的 `AddDatabase`。

### 2. 查詢最佳化
- **AsNoTracking**：唯讀查詢使用
- **Include/ThenInclude**：避免 N+1 查詢
- **Select 投影**：只取需要的欄位
- **分頁查詢**：大量資料使用 Skip/Take

### 3. Migration 管理
```bash
# 建立 Migration
task ef-migration-add MIGRATION_NAME=AddMemberTable

# 更新資料庫
task ef-database-update

# 反向工程（僅 SQL Server，串接既有資料庫時選用）
task ef-codegen
```

`JobBank1111.Job.DB` 已提供 `MemberDbContextFactory`（實作 `IDesignTimeDbContextFactory<MemberDbContext>`）與 repo 內固定的 `dotnet-ef` local tool，執行 `task` 前請先確保已執行過 `dotnet tool restore` 並備妥 `env/local.env`。

### 4. 交易管理

本節是交易的唯一說明處。

- 要一起成功或失敗的多表寫入，放在**同一個 Repository 方法**，用同一個 `DbContext`，交易由該方法負責。Handler、Controller 不開交易：各 Repository 自己建立 `DbContext`，外層交易保護不到它們。
- 只呼叫一次 `SaveChangesAsync` 時 EF Core 本身就是一個交易，不需要另外開。
- 提交超過一次（多次 `SaveChangesAsync`、`ExecuteUpdateAsync`、原始 SQL）時才開交易。
- 啟用連線重試（`EnableRetryOnFailure`）時，手動交易要包在 `Database.CreateExecutionStrategy().ExecuteAsync` 內。

```csharp
// OrderRepository（示意，範本沒有訂單資料表）
public async Task<Result<Guid, Failure>> CreateWithStockAsync(Order order, Guid productId, int quantity,
    CancellationToken cancel = default)
{
    await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
    await using var transaction = await dbContext.Database.BeginTransactionAsync(cancel);

    var affected = await dbContext.Products
        .Where(p => p.Id == productId && p.Stock >= quantity)
        .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock - quantity), cancel);
    if (affected == 0)
    {
        // 未 Commit 就離開，transaction 釋放時自動回滾
        return Result.Failure<Guid, Failure>(new Failure
        {
            // 範本對應 400；要回 409 時另外新增錯誤碼並加對照
            Code = nameof(FailureCode.InvalidOperation),
            Message = "庫存不足",
            TraceId = contextGetter.Get()?.TraceId
        });
    }

    dbContext.Orders.Add(order);
    await dbContext.SaveChangesAsync(cancel);
    await transaction.CommitAsync(cancel);
    return Result.Success<Guid, Failure>(order.Id);
}
```

例外的處理見[捕捉例外的規則](../error-handling/SKILL.md#捕捉例外的規則)。

## 參考文件
- [查詢最佳化](./references/query-optimization.md)
- [Migration 策略](./references/migration-strategy.md)

## 實作範例

開發者應參考專案內的實際代碼：

**DbContext 與 Repository 範例**：
```bash
node .claude/skills/shared/FileResolver.js get-content \
  dotnet-project-template/src/be/JobBank1111.Job.DB/MemberDbContext.cs

node .claude/skills/shared/FileResolver.js get-content \
  dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Member/MemberRepository.cs
```

範本的會員程式有部分寫法尚未符合本指南，衝突時以指南與[審查標準](../../../CODING_STANDARDS.md)為準。
