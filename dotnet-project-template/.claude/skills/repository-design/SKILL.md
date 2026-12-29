---
name: repository-design
description: 新增 Repository 或決定查詢、寫入放在哪個 Repository 時用：資料表導向與需求導向的判斷、多表寫入、方法命名。
---

# Repository 設計

Repository 放資料存取與查詢、要一起成敗的寫入與其交易、把預期的資料庫例外轉成 `Failure`。業務規則與外部服務呼叫放 Handler。實例：[MemberRepository.cs](../../../src/be/JobBank1111.Job.WebAPI/Member/MemberRepository.cs)（資料表導向；目前沒有需求導向的實例）。

## 決策檢查清單

**先看交易**：有多表寫入要一起成功或失敗（主表與其明細表除外）→ 需求導向，放在同一個 Repository 方法（[交易](../ef-core/SKILL.md#交易)）。

否則看下面四項，2 個以上為「是」用需求導向，不然用資料表導向：

- [ ] 涉及 3 個以上資料表？
- [ ] 業務邏輯需要多步驟協調？
- [ ] 多個 API 端點共用此邏輯？
- [ ] 預期會擴展更多相關功能？

只隨主表存在的明細表由主表的 Repository 處理。命名：資料表導向 `{資料表}Repository`，需求導向 `{業務領域}Repository`。

從資料表導向改為需求導向的時機：同一段邏輯在多個 Handler 重複、多個 Repository 的寫入必須一起成敗、出現 N+1。

## 規則

- 以 `IDbContextFactory<MemberDbContext>` 建立 DbContext 並 `await using`（[說明](../ef-core/SKILL.md#dbcontextfactory)）。
- 方法名稱表達意圖（`QueryEmailAsync`、`GetMembersCursorAsync`）。不回傳 `IQueryable`，不接收 `Expression` 查詢條件，不建泛型 `Repository<T>`。
- 查詢回傳功能自己的模型（如 [Member.cs](../../../src/be/JobBank1111.Job.WebAPI/Member/Member.cs)、[GetMemberResponse.cs](../../../src/be/JobBank1111.Job.WebAPI/Member/GetMemberResponse.cs)），不回傳 EF 實體。
- 在 [Program.cs](../../../src/be/JobBank1111.Job.WebAPI/Program.cs) 以 `AddScoped` 註冊。
- 寫入會改變清單內容時，要讓分頁快取失效（[caching-strategy](../caching-strategy/SKILL.md)）。

## 寫法

依主鍵更新。查無資料回 `null`，由 Handler 決定是否算失敗：

```csharp
public async Task<Result<Member?, Failure>> RenameAsync(string id, string name,
    CancellationToken cancel = default)
{
    await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancel);
    var entity = await dbContext.Members.FirstOrDefaultAsync(p => p.Id == id, cancel);
    if (entity == null)
    {
        return Result.Success<Member?, Failure>(null);
    }

    entity.Name = name;
    entity.ChangedAt = timeProvider.GetUtcNow();
    entity.ChangedBy = contextGetter.Get()?.UserId;
    await dbContext.SaveChangesAsync(cancel);
    await InvalidatePagesAsync();

    return Result.Success<Member?, Failure>(new Member
    {
        Id = entity.Id,
        Name = entity.Name,
        Age = entity.Age,
        Email = entity.Email,
        CreatedAt = entity.CreatedAt,
        CreatedBy = entity.CreatedBy,
        ChangedAt = entity.ChangedAt,
        ChangedBy = entity.ChangedBy
    });
}
```
