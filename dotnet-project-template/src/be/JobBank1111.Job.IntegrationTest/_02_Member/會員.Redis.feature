@member @redis
Feature: 會員 Redis 快取容錯
    驗證 Redis 失效時新增會員仍可正常寫入資料庫

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: Redis 失效時新增會員仍回 204
        Given 測試伺服器連不上 Redis
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "new@example.com", "name": "new", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 預期得到 HttpStatusCode 為 "204"
        Then 預期資料庫中 Email 為 "new@example.com" 的會員筆數為 1
