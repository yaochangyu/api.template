# 中介軟體架構與設計

## 管線順序

以 [Program.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Program.cs) 為準：

```csharp
app.UseHttpsRedirection();
app.UseMiddleware<TraceContextMiddleware>();          // ① 追蹤與身分
app.UseMiddleware<MeasurementMiddleware>();           // ② 計時
app.UseMiddleware<ExceptionHandlingMiddleware>();     // ③ 全域例外處理
app.UseMiddleware<RequestParameterLoggerMiddleware>();// ④ 請求參數日誌
app.UseRouting();
app.UseAuthorization();
app.UseSerilogRequestLogging();
```

③ 只接得到它之後拋出的例外；①、② 拋出的例外不經過它。

## 各中介軟體職責

| 中介軟體 | 做什麼 |
|----------|--------|
| [TraceContextMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs) | 取 `x-trace-id` 標頭（沒有就用 `HttpContext.TraceIdentifier`）、模擬登入、設定 `TraceContext`、開 log scope、回寫回應標頭；未登入回 401 |
| [MeasurementMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/MeasurementMiddleware.cs) | 記錄每個請求的耗時 |
| [ExceptionHandlingMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/ExceptionHandlingMiddleware.cs) | 捕捉未處理的例外、記錄一次、回 500（`Code = Unknown`）；非 Development 不回傳例外原文 |
| [RequestParameterLoggerMiddleware](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/RequestParameterLoggerMiddleware.cs) | 回應為 2xx 或 4xx 時記錄請求參數；記錄失敗只寫警告，不影響回應 |

請求資訊的擷取與敏感標頭排除清單在 [RequestInfoExtractor.cs](../../../../dotnet-project-template/src/be/JobBank1111.Job.WebAPI/RequestInfoExtractor.cs)。

## 日誌規則

本節是日誌的唯一說明處。

- Controller、Handler、Repository 不寫日誌。請求由中介軟體記錄，未捕捉的例外由 `ExceptionHandlingMiddleware` 記錄一次。
- 背景工作沒有全域處理，可自行記錄。
- 預期的失敗（`Result`）不寫錯誤日誌。`Failure.Exception` 不會回傳給用戶端，全域處理也不會記到它。
- 日誌不含密碼、token、cookie、連線字串與個資（姓名、Email、電話等），包含請求本文、標頭、SQL 參數值與查詢標籤。
- `EnableSensitiveDataLogging()` 只在開發環境啟用。
- 用訊息範本加參數（`"... {TraceId}"`），不用字串內插。

範本目前只排除敏感標頭，請求本文沒有遮罩；新增含敏感欄位的端點時要一併處理。

## 新增中介軟體時

- 只處理跨領域關注點（追蹤、日誌、例外），不放業務邏輯。
- 不重複記錄其他中介軟體已記錄的資訊。
- 依它需要的資訊決定位置：需要 `TraceContext` 就排在 ① 之後；要讓它的例外被全域處理接住就排在 ③ 之後。
