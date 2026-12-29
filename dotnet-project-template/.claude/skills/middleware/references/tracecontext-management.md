# TraceContext 管理與生命週期

`TraceContext` 是不可變的 record，保存單一請求的追蹤資訊。定義見 [TraceContext.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/TraceContext.cs)，欄位只有 `TraceId` 與 `UserId`（都是 `string`）。

## 存取介面

不直接注入 `TraceContext`，用介面存取：

- [IContextSetter&lt;T&gt;](../../../../dotnet-project-template/src/be/JobBank1111.Infrastructure/TraceContext/IContextSetter.cs)：`void Set(T value)`，只在中介軟體使用
- [IContextGetter&lt;T&gt;](../../../../dotnet-project-template/src/be/JobBank1111.Infrastructure/TraceContext/IContextGetter.cs)：`T? Get()`，回傳可能是 `null`
- [ContextAccessor&lt;T&gt;](../../../../dotnet-project-template/src/be/JobBank1111.Infrastructure/TraceContext/ContextAccessor.cs)：以 `AsyncLocal` 實作上面兩個介面

註冊為 singleton，見 [ServiceCollectionExtension.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/ServiceCollectionExtension.cs) 的 `AddContextAccessor`。

## 生命週期

```
HTTP Request
  → TraceContextMiddleware：取得 TraceId、UserId，IContextSetter.Set(...)，回寫 x-trace-id 標頭
  → Controller → Handler → Repository：IContextGetter.Get()
```

## 使用方式

```csharp
public class MemberHandler(
    MemberRepository repository,
    IContextGetter<TraceContext> traceContextGetter)
{
    public Task<Result<PaginatedList<GetMemberResponse>, Failure>> GetAsync(
        int pageIndex, int pageSize, CancellationToken cancel = default)
    {
        var traceContext = traceContextGetter.Get(); // 在方法內取得
        ...
    }
}
```

用途是填 `Failure.TraceId`、`CreatedBy` 之類的資料。Handler 與 Repository 不寫日誌，見[日誌規則](./middleware-architecture.md#日誌規則)。

## 常見錯誤

- 在中介軟體以外自行建立 `TraceContext`。
- 在建構函式就呼叫 `Get()` 存成欄位；要在方法執行時取得。
- 回傳 `Failure` 時漏填 `TraceId`。
- 整合測試沒有設定身分：用 [ServiceCollectionExtension.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/ServiceCollectionExtension.cs) 的 `AddFakeContextAccessor`；非 `Development` 環境（如 `Testing`、`Production`）還需搭配 [TestAuthStartupFilter.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.IntegrationTest/TestAuthStartupFilter.cs) 注入測試身分，否則會被 `UnauthorizedCheckMiddleware` 回 401。
