---
name: repository-design
description: Repository 設計指導技能，協助開發者根據業務需求選擇最合適的 Repository 設計策略（資料表導向 vs 需求導向 vs 混合模式）。
---

### ⚠️ 前置條件
本 SKILL 須搭配閱讀：
- [開發規則](../../development-rules.md)
- [決策框架 - 資料庫選擇](../../decision-framework.md#資料庫選擇決策)

# Repository Design Skill

## 描述
Repository 設計指導技能，協助開發者根據業務需求選擇最合適的 Repository 設計策略（資料表導向 vs 需求導向）。

## 職責
- 分析業務需求複雜度
- 建議設計策略（資料表導向/需求導向/混合）
- 提供決策檢查清單
- 產生 Repository 程式碼範本

## 能力

### 1. 設計策略分析
- 評估業務邏輯複雜度
- 判斷是否需要跨表操作
- 識別交易需求

### 2. 互動式決策引導
透過結構化問答幫助選擇設計策略

### 3. 程式碼範本產生
- 資料表導向 Repository 範本
- 需求導向 Repository 範本

## 設計策略

### 策略 A：資料表導向（適合小型專案）
- 一個 Repository 對應一個資料表
- 簡單 CRUD 操作
- 適合：< 10 個資料表、1-3 人團隊

### 策略 B：需求導向（推薦中大型專案）
- 一個 Repository 封裝完整業務操作
- 跨表操作、交易管理
- 適合：> 10 個資料表、複雜業務邏輯

### 策略 C：混合模式（本專案採用）
- 簡單主檔用資料表導向
- 複雜業務用需求導向
- 靈活調整

## 決策檢查清單

本節是 Repository 劃分的唯一判斷標準。

**先看交易**：有多表寫入要一起成功或失敗（主表與其明細表除外）→ 一定用需求導向，放在同一個 Repository 方法（寫法見[交易管理](../ef-core/SKILL.md#4-交易管理)）。

否則看下面四項，**2 個以上為「是」建議用需求導向**，不然用資料表導向：

- [ ] 涉及 3 個以上資料表？
- [ ] 業務邏輯需要多步驟協調？
- [ ] 多個 API 端點共用此業務邏輯？
- [ ] 預期會擴展更多相關功能？

只隨主表存在的明細表（如 OrderItem）不另建 Repository，由主表的 Repository 處理。

命名：資料表導向 `{TableName}Repository`；需求導向 `{BusinessDomain}Repository`。

## 參考文件
- [Repository 實作規則](./references/repository-pattern-best-practices.md)

## 實作參考

取得真實 Repository 實作範例（透過 FileResolver）：

**資料表導向（簡單操作）**：
```bash
node .claude/skills/shared/FileResolver.js get-content \
  dotnet-project-template/src/be/JobBank1111.Job.WebAPI/Member/MemberRepository.cs
```

範本沒有需求導向的實例。範本的會員程式有部分寫法尚未符合指南，衝突時以指南與[審查標準](../../../CODING_STANDARDS.md)為準。
