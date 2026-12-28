# 程式審查標準

適用於 .NET Web API（Controller → Handler → Repository、EF Core）。其他專案以固定路徑引用本頁：`CODING_STANDARDS.md`。

用法：審查者只看 diff（L、V 類另看變更說明），逐條判定「符合／不符合／不適用」。回報時引用編號。寫法與範例在各節的「細節」連結，本頁不重複。

## 分層（A）

- **A1** Controller 只取參數、呼叫 Handler、轉回應，不含業務判斷，也不使用 DbContext 或 Repository。理由：業務規則只有一個位置。
- **A2** Handler 不使用 HTTP 型別（`HttpContext`、`IActionResult`、狀態碼），也不使用 DbContext。理由：業務邏輯不綁定傳輸與儲存方式。
- **A3** Repository 不做輸入驗證或業務規則判斷，交易內必須一起判斷的條件除外。理由：規則散在兩層會各改各的。
- **A4** 工具自動產生的檔案不手動修改。理由：重新產生時會被覆蓋。

細節：[分層架構](./.claude/development-rules.md#分層架構)

## 錯誤處理（E）

- **E1** 預期的業務失敗以回傳值表示，不 `throw`。理由：呼叫端從簽章就知道要處理。
- **E2** 只 `catch` 指名的預期例外型別（可加 `when`），不寫 `catch (Exception)` 或空 `catch`；全域例外處理與沒有全域處理的進入點（背景工作、程式啟動）除外。理由：攔下未知例外會讓它失去統一記錄。
- **E3** 把例外轉成錯誤物件時保留原始例外。理由：否則查不到根因。
- **E4** 不在 `catch` 裡記錄後又重拋。理由：同一個錯誤只記錄一次。
- **E5** 開發環境以外回給用戶端的錯誤，不含例外訊息、堆疊、SQL、請求原始內容或查到的資料紀錄。理由：避免洩漏內部細節與他人個資。
- **E6** 錯誤回應帶追蹤識別碼。理由：用來對回伺服器日誌。
- **E7** 新增的錯誤碼同時定義 HTTP 狀態碼對應。理由：漏掉會落到預設值（通常是 500）。

細節：[錯誤處理](./.claude/skills/error-handling/SKILL.md#捕捉例外的規則)

## 資料存取與交易（T）

- **T1** 以 `IDbContextFactory` 建立 DbContext 並用 `await using` 釋放，不直接注入 DbContext。理由：生命週期由使用它的方法控制。
- **T2** 要一起成功或失敗的多表寫入，放在同一個 Repository 方法、使用同一個 DbContext；提交超過一次時以交易包住。理由：另一個 DbContext 的寫入不受該交易保護。
- **T3** Controller 與 Handler 不開交易。理由：它們不持有實際寫入用的連線。
- **T4** 交易範圍內不呼叫外部服務。理由：無法回滾，且拉長鎖定時間。
- **T5** 先查再寫的唯一性檢查，必須另有資料庫唯一索引，並處理唯一鍵衝突。理由：併發請求會同時通過查詢。

細節：[DbContextFactory](./.claude/skills/ef-core/SKILL.md#1-dbcontextfactory-模式)、[交易](./.claude/skills/ef-core/SKILL.md#4-交易管理)

## 查詢（Q）

- **Q1** 回傳實體的唯讀查詢加 `AsNoTracking()`（投影成非實體型別不需要）。理由：省去變更追蹤。
- **Q2** 迴圈內不執行查詢。理由：N+1。
- **Q3** 筆數隨資料成長的清單查詢要分頁，且每頁筆數有伺服器端上限。理由：避免一次載入整張表。
- **Q4** 分頁查詢有 `OrderBy`，游標分頁依游標欄位排序。理由：沒有排序時頁與頁會重複或遺漏。
- **Q5** SQL 使用參數，不拼接字串。理由：SQL Injection。
- **Q6** 只在特定資料庫成立的語法或提示，在註解標明適用的資料庫。理由：換資料庫時會失效。

細節：[查詢最佳化](./.claude/skills/ef-core/references/query-optimization.md)

## 非同步（S）

- **S1** 有非同步版本的 I/O 一律用非同步版本。理由：同步呼叫佔住執行緒。
- **S2** 不用 `.Result`、`.Wait()`、`GetAwaiter().GetResult()`。理由：可能死結或耗盡執行緒。
- **S3** 非同步方法接收 `CancellationToken`，並傳給每個支援它的下游呼叫。理由：請求取消後停止耗用資源。
- **S4** 回傳的 `Task` 一律 `await`。理由：否則例外遺失、完成時間不可知。

細節：[非同步優化](./.claude/decision-framework.md#非同步優化)

## Repository 劃分（R）

- **R1** 不新增泛型 Repository（`Repository<T>`）。理由：只是再包一層 DbContext。
- **R2** Repository 的公開方法不回傳 `IQueryable`，也不接收任意查詢條件（`Expression`）。理由：查詢邏輯會散到呼叫端。
- **R3** 多表寫入的方法放在以業務操作命名的 Repository，不拆到各資料表的 Repository。理由：同 T2。

細節：[Repository 劃分](./.claude/skills/repository-design/SKILL.md#決策檢查清單)

## Migration（M）

- **M1** 已套用到任何共用環境的 Migration 不修改，另建新的。理由：各環境的結構會分岔。
- **M2** `Down()` 能還原 `Up()`；無法還原時在註解說明。理由：部署失敗要能退回。
- **M3** 不對既有資料表直接新增沒有預設值的 `NOT NULL` 欄位。理由：既有資料列會讓 Migration 失敗。
- **M4** 欄位改名、改型別、刪除，分成「先加新、搬資料、後移除舊」多次部署。理由：新舊版程式會同時存在。
- **M5** 應用程式啟動時不自動對正式環境套用 Migration。理由：結構變更需要先審查與備份。

細節：[Migration 策略](./.claude/skills/ef-core/references/migration-strategy.md)

## 日誌與敏感資料（L）

- **L1** Controller、Handler、Repository 不寫日誌；請求與未捕捉例外由中介軟體記錄，沒有全域處理的背景工作可自行記錄。理由：避免重複與漏遮罩。
- **L2** 日誌（含請求本文、標頭、SQL 參數與查詢標籤）不含密碼、token、cookie、連線字串與個資（姓名、Email、電話等）。理由：日誌的讀者比資料庫多。
- **L3** 日誌用訊息範本加參數，不用字串內插。理由：才能結構化查詢。
- **L4** `EnableSensitiveDataLogging()` 這類開關只在開發環境啟用。理由：會把參數值寫進日誌。
- **L5** 機密不寫進版控內的程式或設定檔。理由：進了歷史就收不回。

細節：[日誌規則](./.claude/skills/middleware/references/middleware-architecture.md#日誌規則)

## 測試（V）

- **V1** 需要資料庫的測試用 Testcontainers 啟動的真實資料庫，不用 InMemory 或 SQLite 代替。理由：行為不同。
- **V2** 不 mock Repository 或 DbContext，替身只用於外部服務。理由：mock 驗不到查詢與交易。
- **V3** 新增或變更端點行為時附上走完整 HTTP 管線的整合測試；決定不寫時在變更說明註明。理由：審查者才分得出是遺漏還是決定。
- **V4** 不直接實例化 Controller 做測試。理由：繞過路由、驗證與中介軟體。
- **V5** 每個測試自行準備資料，不依賴執行順序。理由：單獨重跑要得到相同結果。

細節：[測試替身規則](./.claude/skills/bdd-testing/SKILL.md#測試替身規則)
