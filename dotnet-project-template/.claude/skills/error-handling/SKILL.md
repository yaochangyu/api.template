---
name: error-handling
description: 處理失敗與例外時用：Failure、錯誤碼與 HTTP 狀態碼對應、哪些例外可以捕捉、唯一鍵衝突。
---

# 錯誤處理

## Failure 與錯誤碼

預期的業務失敗以 `Result<T, Failure>` 回傳，不拋例外。

- [Failure.cs](../../../src/be/JobBank1111.Job.WebAPI/Failure.cs)：`Code`、`Message`、`Data`、`TraceId`、`Exception`（不序列化）、`Details`。`Data` 會回給呼叫端，不放請求內容或資料庫查到的資料。
- [FailureCode.cs](../../../src/be/JobBank1111.Job.WebAPI/FailureCode.cs)：`Code` 用 `nameof(FailureCode.X)`。
- [FailureCodeMapper.cs](../../../src/be/JobBank1111.Job.WebAPI/FailureCodeMapper.cs)：錯誤碼對 HTTP 狀態碼。

## 新增錯誤碼

兩處都要改；只改列舉的話會落到 500。

1. `FailureCode` 加成員：

```csharp
MemberNotFound,
```

2. `FailureCodeMapper` 的 `CodeMapping` 加對照：

```csharp
[nameof(FailureCode.MemberNotFound)] = HttpStatusCode.NotFound,
```

## 捕捉例外的規則

條文是 [CODING_STANDARDS.md](../../../CODING_STANDARDS.md) 的 E2～E4，做法：

1. 只捕捉預期的例外（並行衝突、唯一鍵重複），轉成 `Failure`，原始例外放進 `Failure.Exception`。帶 `Exception` 的失敗會由 `ActionResult` 記一次 Warning（錯誤碼、例外型別、TraceId），不必自己記。
2. 其他例外不捕捉（不寫 `catch (Exception)` 或沒有型別的 `catch`），交給 [ExceptionHandlingMiddleware.cs](../../../src/be/JobBank1111.Job.WebAPI/ExceptionHandlingMiddleware.cs) 記錄一次並回 500。
3. 沒有全域處理的進入點（背景工作、程式啟動）可捕捉並記錄。
4. 清理後以 `throw;` 原樣重拋可以；不在 `catch` 裡記錄後又重拋。
5. 附帶工作（失敗也不改變主操作結果或回應，例如寄信成功後的斷線、記錄請求參數）可捕捉所有例外，但必須記錄；`try` 只包附帶工作，不得包住主操作。
6. `catch (Exception ex) when (ex is A or B)` 視同指名型別；`when` 只看旗標或訊息、用 `is not`、用 `||` 接其他條件都不算。

實例是 [MemberRepository.cs](../../../src/be/JobBank1111.Job.WebAPI/Member/MemberRepository.cs) 的 `InsertAsync`：

- `DbUpdateConcurrencyException` → `DbConcurrency`。它繼承 `DbUpdateException`，兩個都要捕捉時寫在前面。
<!--#if (USE_POSTGRES)-->
- `DbUpdateException` 且 `InnerException` 是 `PostgresException`、`SqlState` 為唯一鍵衝突、`ConstraintName` 是 `UX_Member_Email` → `DuplicateEmail`。比對限制名稱，其他唯一鍵衝突才不會被誤報。
<!--#else-->
- `DbUpdateException` 且 `InnerException` 是 `SqlException`、號碼 2601 或 2627、訊息含 `'UX_Member_Email'`（含單引號）→ `DuplicateEmail`。主鍵重複也是 2627，重複的鍵值也會出現在訊息裡，所以要比對帶引號的索引名稱。依賴英文或繁體中文的訊息格式，其他語言在連線字串指定 `Current Language=us_english`。
<!--#endif-->

先查再寫擋不住併發請求：唯一性一定要有資料庫唯一索引，並處理衝突（T5）。

## 分層錯誤處理

| 層 | 做什麼 |
|----|--------|
| Repository | 把預期的例外轉成 `Failure` |
| Handler | 回傳業務失敗、轉發 Repository 的 `Failure`；不捕捉主操作的例外 |
| Controller | `result.ToActionResult()`（成功回 200 與值）或 `result.ToFailureResult()`（[ActionResult.cs](../../../src/be/JobBank1111.Job.WebAPI/ActionResult.cs)） |
| Middleware | 記錄未捕捉的例外並回 500（`Unknown`）；非 Development 不回例外原文 |

要回 200 以外的成功狀態，在 Controller 成功分支自己回（例如 `NoContentResult`）。
