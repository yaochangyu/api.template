@migration
Feature: 資料庫 Migration 與索引
    確保資料庫由 EF Core Migration 建立，具備必要唯一索引且模型與 Migration 一致

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: 整合測試資料庫應存在 EF Core Migration 紀錄
        When 查詢資料庫的 Migration 紀錄
        Then 資料庫至少已套用 1 個 Migration

    Scenario: 模型與 Migration 沒有未產生的差異
        Then MemberDbContext 模型與 Migration 沒有未產生的差異

    Scenario: 由 Migration 建立的資料庫有 UX_Member_Email 與 SequenceId 唯一索引
        Then 資料表 "Member" 應有名為 "UX_Member_Email" 的唯一索引涵蓋欄位 "Email"
        Then 資料表 "Member" 應有涵蓋欄位 "SequenceId" 的唯一索引

    Scenario: Migration 建立的資料庫在併發寫入重複 Email 時回 409
        Given 另一個請求在 Email 檢查之後搶先寫入會員 "competitor"，Email 為 "yao@9527"
        Given 調用端已準備 Body 參數(Json)
        """
        { "email": "yao@9527", "name": "late", "age": 20 }
        """
        When 調用端發送 "POST" 請求至 "api/v2/members"
        Then 搶先寫入確實發生
        Then 預期得到 HttpStatusCode 為 "409"
        Then 預期回傳內容中路徑 "$.code" 的"字串等於" "DuplicateEmail"
        Then 預期資料庫中 Email 為 "yao@9527" 的會員筆數為 1

    Scenario: 存在參照 Member 的外鍵資料表時仍可清除全部測試資料
        Given 資料庫存在參照 Member 的外鍵子表與資料
        When 清除全部測試資料
        Then Member 與外鍵子表皆應清空且不發生錯誤
