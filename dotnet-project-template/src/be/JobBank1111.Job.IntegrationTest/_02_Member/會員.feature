@member
Feature: 會員 API 缺陷重現（#2）

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: offset 第 2 頁不可拿到第 1 頁的快取
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 3  | yao@9529 | yao3 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | 2           | 0            |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 分頁快取已寫入
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | 2           | 1            |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.pageIndex" 的"數值等於" "1"
        Then 預期回傳的會員 Id 依序為 "3"

    Scenario: offset 改變每頁筆數不可拿到舊筆數的快取
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 3  | yao@9529 | yao3 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | 2           | 0            |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 分頁快取已寫入
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | 3           | 0            |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "1,2,3"

    Scenario: offset 快取命中要回傳相同的內容
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 3  | yao@9529 | yao3 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | 2           | 0            |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 分頁快取已寫入
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "1,2"
        Then 預期回傳內容中路徑 "$.totalPages" 的"數值等於" "2"

    Scenario: 重複 Email 新增會員回 409
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "other", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "409"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "DuplicateEmail"
        Then 預期資料庫中 Email 為 "yao@9527" 的會員筆數為 1

    Scenario: 重複 Email 且姓名相同也回 409
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "yao1", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "409"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "DuplicateEmail"

    Scenario: 資料庫有 Email 唯一索引時重複 Email 回 409
        Given 資料庫的 Member Email 有唯一索引
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "other", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "409"

    Scenario Outline: FailureCode 對應的 HTTP 狀態碼
        Given 測試伺服器提供回傳指定 FailureCode 的端點
        When 調用端發送 "GET" 請求至 "api/v1/tests:failure?code=<Code>"
        Then 預期得到 HttpStatusCode 為 "<Status>"

        Examples:
            | Code                | Status |
            | Unauthorized        | 401    |
            | DbError             | 500    |
            | DuplicateEmail      | 409    |
            | DbConcurrency       | 409    |
            | ValidationError     | 400    |
            | InvalidOperation    | 400    |
            | Timeout             | 408    |
            | InternalServerError | 500    |
            | Unknown             | 500    |

    Scenario: cursor 分頁依 SequenceId 接續且不遺漏
        Given 資料庫依序新增 Member 資料
            | Id | Email    | Name | Age |
            | 3  | yao@9529 | yao3 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 1  | yao@9527 | yao1 | 18  |
        When 調用端以每頁 1 筆逐頁取得全部會員
        Then 逐頁取得的會員 Id 依序為 "3,2,1"

    Scenario: 新增會員時的非預期例外交給 ExceptionHandlingMiddleware
        Given 測試伺服器的 Uuid 產生器會拋出非預期例外
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "new@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"

    Scenario: cursor 令牌格式錯誤不可回報為資料庫錯誤
        Given 調用端已準備 Header 參數
            | x-next-page-token |
            | not-base64!       |
        When 調用端發送 "GET" 請求至 "api/v2/members:cursor"
        Then 預期回傳內容的 code 不是 "DbError"

    Scenario: 重複資料的錯誤回應不帶出既有會員資料
        Given 資料庫已存在 Member 資料
            | Id         | Email    | Name | Age |
            | member-001 | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "yao1", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期回應內容不包含 "member-001"

    Scenario: 寫入失敗的錯誤回應不帶出個人資料
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "private@example.com", "name": "姓名超過資料庫欄位長度上限的測試用會員名稱字串", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回應內容不包含 "private@example.com"

    Scenario: 查詢 Email 失敗的錯誤回應不帶出 Email
        Given 資料庫的 Member 資料表暫時無法使用
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "private@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回應內容不包含 "private@example.com"
