@member
Feature: 會員查詢與新增

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: offset 各頁回傳各自的資料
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

    Scenario: offset 改變每頁筆數回傳對應筆數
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

    Scenario Outline: offset 分頁標示是否有前後頁
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 3  | yao@9529 | yao3 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | <Size>      | <Index>      |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "<Ids>"
        Then 預期回傳內容中路徑 "$.hasPreviousPage" 的"布林值等於" "<Prev>"
        Then 預期回傳內容中路徑 "$.hasNextPage" 的"布林值等於" "<Next>"

        Examples:
            | Ver | Size | Index | Ids   | Prev  | Next  |
            | v2  | 1    | 0     | 1     | false | true  |
            | v2  | 1    | 1     | 2     | true  | true  |
            | v2  | 1    | 2     | 3     | true  | false |
            | v2  | 3    | 0     | 1,2,3 | false | false |
            | v1  | 1    | 1     | 2     | true  | true  |
            | v1  | 1    | 2     | 3     | true  | false |

    Scenario Outline: offset 依 cache-control 使用或略過快取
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
        Given 資料庫直接將會員 "1" 的姓名改為 "changed"
        Given 調用端已準備 Header 參數
            | cache-control |
            | <Cache>       |
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容為
        """
        {
          "items": [
            { "id": "1", "name": "<Name>", "age": 18, "email": "yao@9527" },
            { "id": "2", "name": "yao2", "age": 18, "email": "yao@9528" }
          ],
          "pageIndex": 0, "totalPages": 2, "hasPreviousPage": false, "hasNextPage": true
        }
        """

        Examples:
            | Cache    | Name    |
            | false    | yao1    |
            | no-cache | changed |
            | true     | changed |
            # no-cache 須放在後面：測試的 HttpClient 會重排指示詞，這樣才驗得到去空白
            | no-store, no-cache | changed |

    Scenario: 新增會員後下一次 offset 查詢立即看到新會員
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given Uuid 產生器固定回傳 "2"
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 分頁快取已寫入
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "new@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "204"
        Given 調用端已準備 Body 參數(Json)
        """
        """
        When 調用端發送 "GET" 請求至 "api/v2/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "1,2"

    Scenario: Redis 失效時新增會員仍回 204
        Given 測試伺服器連不上 Redis
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "new@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "204"
        Then 預期資料庫中 Email 為 "new@example.com" 的會員筆數為 1

    Scenario: v1 新增會員回傳 200 與新增的會員資料
        Given Uuid 產生器固定回傳 "v1-member-001"
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "v1-new@example.com", "name": "v1user", "age": 22 }
        """
        When 調用端發送 "POST" 請求至 "api/v1/members"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.id" 的"字串等於" "v1-member-001"
        Then 預期回傳內容中路徑 "$.email" 的"字串等於" "v1-new@example.com"
        Then 預期回傳內容中路徑 "$.name" 的"字串等於" "v1user"
        Then 預期回傳內容中路徑 "$.age" 的"數值等於" "22"
        Then 預期回傳內容中路徑 "$.createdBy" 的"字串等於" "yao"
        Then 預期回傳內容中路徑 "$.createdAt" 的"時間等於" "2000-01-01T00:00:00+00:00"

    Scenario: v1 新增會員本文無效時回 400 ValidationError
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "a@b.com", "name": "n", "age": "not-a-number" }
        """
        When 調用端發送 "POST" 請求至 "api/v1/members"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "ValidationError"

    Scenario: 重複 Email 新增會員回 409
        Given 資料庫已存在 Member 資料
            | Id         | Email    | Name | Age |
            | member-001 | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "other", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "409"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "DuplicateEmail"
        Then 預期回傳內容沒有 data
        Then 預期資料庫中 Email 為 "yao@9527" 的會員筆數為 1

    # 前提：資料庫定序不分大小寫（測試容器的預設值）
    Scenario: Email 只有大小寫不同也視為重複
        Given 資料庫已存在 Member 資料
            | Id         | Email    | Name | Age |
            | member-001 | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "YAO@9527", "name": "other", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "409"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "DuplicateEmail"
        Then 預期回傳內容沒有 data
        Then 預期資料庫中 Email 為 "yao@9527" 的會員筆數為 1

    Scenario Outline: Email 檢查後被其他請求搶先寫入時回 409
        Given 資料庫的 Member Email 有唯一<Kind>
        Given 另一個請求在 Email 檢查之後搶先寫入會員 "competitor"，Email 為 "yao@9527"
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "late", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 搶先寫入確實發生
        Then 預期得到 HttpStatusCode 為 "409"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "DuplicateEmail"
        Then 預期回傳內容沒有 data
        Then 預期資料庫中 Email 為 "yao@9527" 的會員筆數為 1

        Examples:
            | Kind     |
            | 索引     |
            | 條件約束 |

    Scenario: 唯一鍵衝突保留原始例外
        Given 資料庫的 Member Email 有唯一索引
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        When 直接以 MemberRepository 新增 Email "yao@9527"
        Then Repository 失敗代碼為 "DuplicateEmail" 且保留 SQL 錯誤 2601

    Scenario: 主鍵衝突不回報為 Email 重複
        Given 資料庫的 Member Email 有唯一索引
        Given 資料庫已存在 Member 資料
            | Id              | Email    | Name | Age |
            | UX_Member_Email | yao@9527 | yao1 | 18  |
        Given Uuid 產生器固定回傳 "UX_Member_Email"
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "new@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"
        Then 預期資料庫中 Email 為 "new@example.com" 的會員筆數為 0

    Scenario: 不相關的唯一索引衝突不回報為 Email 重複
        Given 資料庫的 Member Name 有唯一索引
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name      | Age |
            | 1  | yao@9527 | same-name | 18  |
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "other@example.com", "name": "same-name", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"
        Then 預期資料庫中 Email 為 "other@example.com" 的會員筆數為 0

    Scenario Outline: cursor 最後一頁沒有下一頁令牌
        Given 資料庫依序新增 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 3  | yao@9529 | yao3 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size |
            | 2           |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期回傳的會員 Id 依序為 "1,2"
        Given 調用端已準備 Header 參數
            | x-next-page-token   |
            | {{next-page-token}} |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "3"
        Then 預期回傳內容中路徑 "$.nextPageToken" 的"字串等於" ""

        Examples:
            | Ver |
            | v1  |
            | v2  |

    Scenario Outline: cursor 依寫入順序逐頁取得全部會員
        Given 資料庫依序新增 Member 資料
            | Id | Email    | Name | Age |
            | 3  | yao@9529 | yao3 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
            | 1  | yao@9527 | yao1 | 18  |
        When 調用端以每頁 <Size> 筆依令牌取得各頁直到沒有令牌
        Then 各頁的會員 Id 為 "<Pages>"

        Examples:
            | Size | Pages |
            | 1    | 3;2;1 |
            | 2    | 3,2;1 |

    Scenario Outline: cursor 令牌格式錯誤回 400
        Given 調用端已準備 Header 參數
            | x-next-page-token |
            | <Token>           |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "ValidationError"
        Then 預期回傳內容沒有 data

        # v2 依序：非 Base64、非 JSON、非物件、缺序號、序號為文字、序號為 null、
        # 序號 0、序號 -1、屬性名稱含不成對代理字元、屬性名稱重複
        Examples:
            | Ver | Token                                                |
            | v2  | not-base64!                                          |
            | v2  | bm90LWpzb24=                                         |
            | v2  | W10=                                                 |
            | v2  | e30=                                                 |
            | v2  | eyJsYXN0SWQiOiIxIiwibGFzdFNlcXVlbmNlSWQiOiJhYmMifQ== |
            | v2  | eyJsYXN0SWQiOiIxIiwibGFzdFNlcXVlbmNlSWQiOm51bGx9     |
            | v2  | eyJsYXN0U2VxdWVuY2VJZCI6MH0=                         |
            | v2  | eyJsYXN0U2VxdWVuY2VJZCI6LTF9                         |
            | v2  | eyJcdWQ4MDAiOjEsImxhc3RTZXF1ZW5jZUlkIjoxfQ==         |
            | v2  | eyJsYXN0U2VxdWVuY2VJZCI6MSwibGFzdFNlcXVlbmNlSWQiOjJ9 |
            | v1  | not-base64!                                          |

    Scenario: 新增會員時的非預期例外交給 ExceptionHandlingMiddleware
        Given 測試伺服器的 Uuid 產生器會拋出非預期例外
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "new@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"

    Scenario Outline: 非預期例外由全域處理回應
        Given 資料庫的 Member 資料表暫時無法使用
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "private@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "<Method>" 請求至 "<Url>"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"
        Then 預期回應內容不包含 "private@example.com"

        Examples:
            | Method | Url                   |
            | POST   | api/v2/members        |
            | GET    | api/v2/members:offset |
            | GET    | api/v2/members:cursor |

    Scenario: 寫入失敗的錯誤回應不帶出個人資料
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "private@example.com", "name": "姓名超過資料庫欄位長度上限的測試用會員名稱字串", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "500"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "Unknown"
        Then 預期回應內容不包含 "private@example.com"
        Then 預期回應內容不包含 "姓名超過"

    Scenario Outline: 資料庫 Email 為 NULL 時 v1 與 v2 offset 皆回傳 null
        Given 資料庫已存在 Member 資料
            | Id | Name | Age |
            | 1  | yao1 | 18  |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容為
        """
        {
          "items": [
            { "id": "1", "name": "yao1", "age": 18 }
          ],
          "pageIndex": 0, "totalPages": 1, "hasPreviousPage": false, "hasNextPage": false
        }
        """

        Examples:
            | Ver |
            | v1  |
            | v2  |

    Scenario Outline: 資料庫 Email 為 NULL 時 v1 與 v2 cursor 皆回傳 null
        Given 資料庫已存在 Member 資料
            | Id | Name | Age |
            | 1  | yao1 | 18  |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容為
        """
        {
          "items": [
            { "id": "1", "name": "yao1", "age": 18 }
          ]
        }
        """

        Examples:
            | Ver |
            | v1  |
            | v2  |
