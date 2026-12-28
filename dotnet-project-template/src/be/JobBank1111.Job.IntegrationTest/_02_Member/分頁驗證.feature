@member @paging
Feature: 分頁參數驗證與預設值
    v1 與 v2 的 offset 與 cursor 分頁皆須驗證每頁筆數、頁碼、乘積溢位與非數字輸入，
    無效時回傳 400 ValidationError；未帶 Header 時維持預設值行為。

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario Outline: offset 未帶分頁 Header 時使用預設值
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳內容中路徑 "$.pageIndex" 的"數值等於" "0"
        Then 預期回傳的會員 Id 依序為 "1,2"

        Examples:
            | Ver |
            | v1  |
            | v2  |

    Scenario Outline: offset 每頁筆數等於上限 100 時成功
        Given 資料庫已存在 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | 100         | 0            |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "1"

        Examples:
            | Ver |
            | v1  |
            | v2  |

    Scenario Outline: offset 乘積剛好不溢位的最大合法邊界成功
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | <Size>      | <Index>      |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:offset"
        Then 預期得到 HttpStatusCode 為 "200"

        Examples:
            | Ver | Size | Index      |
            | v1  | 10   | 214748364  |
            | v1  | 1    | 2147483647 |
            | v2  | 10   | 214748364  |
            | v2  | 1    | 2147483647 |

    Scenario Outline: offset 分頁參數無效或溢位時回 400 ValidationError
        Given 資料庫的 Member 資料表暫時無法使用
        Given 調用端已準備 Header 參數
            | x-page-size | x-page-index |
            | <Size>      | <Index>      |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:offset"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "ValidationError"
        Then 預期回傳內容中路徑 "$.traceId" 不為空
        Then 預期回傳內容沒有 data
        Then 分頁快取不應被寫入

        Examples:
            | Ver | Size | Index     |
            | v1  | 0    | 0         |
            | v1  | -1   | 0         |
            | v1  | 101  | 0         |
            | v1  | abc  | 0         |
            | v1  |      | 0         |
            | v1  | 10   | -1        |
            | v1  | 10   | abc       |
            | v1  | 10   |           |
            | v1  | 10   | 214748365 |
            | v2  | 0    | 0         |
            | v2  | -1   | 0         |
            | v2  | 101  | 0         |
            | v2  | abc  | 0         |
            | v2  |      | 0         |
            | v2  | 10   | -1        |
            | v2  | 10   | abc       |
            | v2  | 10   |           |
            | v2  | 10   | 214748365 |

    Scenario Outline: cursor 未帶分頁 Header 時使用預設值
        Given 資料庫依序新增 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
            | 2  | yao@9528 | yao2 | 18  |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "1,2"

        Examples:
            | Ver |
            | v1  |
            | v2  |

    Scenario Outline: cursor 每頁筆數等於上限 100 時成功
        Given 資料庫依序新增 Member 資料
            | Id | Email    | Name | Age |
            | 1  | yao@9527 | yao1 | 18  |
        Given 調用端已準備 Header 參數
            | x-page-size |
            | 100         |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期得到 HttpStatusCode 為 "200"
        Then 預期回傳的會員 Id 依序為 "1"

        Examples:
            | Ver |
            | v1  |
            | v2  |

    Scenario Outline: cursor 每頁筆數無效時回 400 ValidationError
        Given 資料庫的 Member 資料表暫時無法使用
        Given 調用端已準備 Header 參數
            | x-page-size |
            | <Size>      |
        When 調用端發送 "GET" 請求至 "api/<Ver>/members:cursor"
        Then 預期得到 HttpStatusCode 為 "400"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "ValidationError"
        Then 預期回傳內容中路徑 "$.traceId" 不為空
        Then 預期回傳內容沒有 data
        Then 分頁快取不應被寫入

        Examples:
            | Ver | Size |
            | v1  | 0    |
            | v1  | -1   |
            | v1  | 101  |
            | v1  | abc  |
            | v1  |      |
            | v2  | 0    |
            | v2  | -1   |
            | v2  | 101  |
            | v2  | abc  |
            | v2  |      |
