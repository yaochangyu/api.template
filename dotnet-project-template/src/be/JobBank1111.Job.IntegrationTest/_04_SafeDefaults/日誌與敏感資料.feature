@member @logging
Feature: 日誌安全與例外記錄規則
    以記憶體 sink 收集整個請求的所有日誌，驗證敏感資料不入日誌、
    預期例外只記一次 Warning、未預期例外只記一次 Error、用戶端取消不記 Error。

    Background:
        Given 初始化附帶記憶體日誌的測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: 正向確認記憶體日誌 sink 能收到請求日誌
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 清空記憶體日誌
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 記憶體日誌應包含 EF Core SQL 指令日誌與 Serilog 請求日誌

    Scenario: 一般請求的日誌不含 Email、姓名與 SQL 參數值
        Given 資料庫已存在 Member 資料
            | Id | Email                 | Name       | Age |
            | 1  | db-secret@example.com | 資料庫機密姓名 | 18  |
        Given 清空記憶體日誌
        Given 調用端已準備 Header 參數
            | Authorization            | Cookie                     |
            | Bearer secret-token-9527 | session=secret-cookie-9527 |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "post-secret@example.com", "name": "請求機密姓名", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "204"
        Then 記憶體日誌應包含 EF Core SQL 指令日誌與 Serilog 請求日誌
        Then 所有記憶體日誌（含例外與屬性）不應包含 "post-secret@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "請求機密姓名"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "db-secret@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "資料庫機密姓名"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "secret-token-9527"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "secret-cookie-9527"

    Scenario: 驗證失敗的日誌不含 Email 與姓名
        Given 調用端已準備 Header 參數
            | x-next-page-token |
            | not-base64!       |
        Given 調用端已準備 Query 參數
            | email                      | name     |
            | invalid-secret@example.com | 驗證失敗姓名 |
        When 調用端發送 "GET" 請求至 "api/v2/members:cursor"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 記憶體日誌至少應有 1 筆記錄
        Then 所有記憶體日誌（含例外與屬性）不應包含 "invalid-secret@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "驗證失敗姓名"

    Scenario: JSON 本文驗證失敗的日誌不含 Email、姓名與敏感標頭
        Given 調用端已準備 Header 參數
            | Authorization            | Cookie                     |
            | Bearer secret-token-9527 | session=secret-cookie-9527 |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "invalid-body@example.com", "name": "本文驗證失敗姓名", "age": "not-a-number" }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 記憶體日誌應包含 Serilog 請求日誌
        Then 所有記憶體日誌（含例外與屬性）不應包含 "invalid-body@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "本文驗證失敗姓名"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "secret-token-9527"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "secret-cookie-9527"

    Scenario: 屬性驗證失敗的日誌不含 Email、姓名與敏感標頭
        Given 調用端已準備 Header 參數
            | Authorization            | Cookie                     |
            | Bearer secret-token-9527 | session=secret-cookie-9527 |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "attribute-invalid@example.com", "name": "超過長度限制的機密姓名超過長度限制的機密姓名", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 記憶體日誌應包含 Serilog 請求日誌
        Then 所有記憶體日誌（含例外與屬性）不應包含 "attribute-invalid@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "超過長度限制的機密姓名"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "secret-token-9527"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "secret-cookie-9527"

    # 規則允許記完整未預期例外，本情境驗證請求本文與 SQL 參數不入日誌
    Scenario: 未預期例外只記一次 Error 且日誌不含 Email 與姓名
        Given 附帶日誌的測試伺服器 Uuid 產生器會拋出非預期例外
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "error-secret@example.com", "name": "例外機密姓名", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 記憶體日誌中 Error 等級記錄應恰好有 1 筆
        Then 所有記憶體日誌（含例外與屬性）不應包含 "error-secret@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "例外機密姓名"

    Scenario: 預期例外只記一次 Warning 且含錯誤碼、例外型別與 TraceId，不含完整例外訊息
        Given 資料庫的 Member Email 有唯一索引
        Given 附帶日誌的測試伺服器發生 Email 檢查後搶先寫入會員 "competitor"，Email 為 "dup-secret@example.com"
        Given 調用端已準備 Header 參數
            | x-trace-id     |
            | trace-warn-001 |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "dup-secret@example.com", "name": "重複姓名", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "409"
        Then 記憶體日誌中 Warning 等級記錄應恰好有 1 筆
        Then 記憶體日誌中 Error 等級記錄應恰好有 0 筆
        Then 該筆 Warning 日誌應包含 "DuplicateEmail"
        Then 該筆 Warning 日誌應包含 "DbUpdateException"
        Then 該筆 Warning 日誌應包含 "trace-warn-001"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "dup-secret@example.com"
        Then 所有記憶體日誌（含例外與屬性）不應包含 "重複姓名"

    Scenario: 未預期資料庫例外仍由全域處理記一次 Error
        Given 資料庫的 Member 資料表暫時無法使用
        Given 清空記憶體日誌
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 記憶體日誌中 Error 等級記錄應恰好有 1 筆

    Scenario: 用戶端取消請求時不記 Error 且不回 500
        When 調用端發送 "GET" 請求至 "/api/v2/members:offset" 並在伺服器處理期間取消連線
        Then 用戶端取消後的伺服器狀態碼應為 "499"
        Then 記憶體日誌中 Error 等級記錄應恰好有 0 筆

    Scenario: 伺服器處理期間發生 OperationCanceledException 但用戶端未取消時應記一次 Error 並回 500
        When 調用端發送 "GET" 請求至 "/api/v2/members:offset" 並在伺服器處理期間發生非用戶端取消例外
        Then 預期得到 HttpStatusCode 為 "500"
        Then 記憶體日誌中 Error 等級記錄應恰好有 1 筆
