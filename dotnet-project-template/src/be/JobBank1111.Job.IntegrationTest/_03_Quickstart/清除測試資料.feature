@clear-failure
Feature: 清除測試資料中途失敗
    清資料腳本失敗時，資料庫結構要回到原狀並保留原始錯誤

    Background:
        Given 初始化測試伺服器
            | Now                       | UserId |
            | 2000-01-01T00:00:00+00:00 | yao    |

    Scenario: 清除第一張資料表就失敗時外鍵維持啟用且受信任
        Given 資料庫另有參照 Member 的子資料表與時態資料表
        Given 清除 "Member" 資料表時會發生錯誤
        When 清除全部測試資料並記錄錯誤
        Then 預期保留原始的清除錯誤
        Then 預期所有外鍵為啟用且受信任
        Then 預期時態資料表維持啟用

    Scenario: 清除途中留下孤兒資料時外鍵仍重新啟用
        Given 資料庫另有參照 Member 的子資料表與時態資料表
        Given 清除 "MemberClearChild" 資料表時會發生錯誤
        When 清除全部測試資料並記錄錯誤
        Then 預期保留原始的清除錯誤
        Then 預期子資料表的父資料依清除結果留存
        Then 預期所有外鍵為啟用
        Then 預期時態資料表維持啟用
