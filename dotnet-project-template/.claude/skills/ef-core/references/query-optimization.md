# 查詢最佳化

條文是 [CODING_STANDARDS.md](../../../../CODING_STANDARDS.md) 的 Q1～Q6。實例都在 [MemberRepository.cs](../../../../src/be/JobBank1111.Job.WebAPI/Member/MemberRepository.cs)。

- 唯讀查詢加 `AsNoTracking()`；查完要修改再存的不加。
- 用 `Select` 投影只取需要的欄位（`GetMemberOffsetAsync`）。
- 不在迴圈裡逐筆查詢。需要關聯資料用投影或 `Include`；同時 `Include` 多個集合時加 `AsSplitQuery()`。
- offset 分頁：`OrderBy` 要唯一（最後加主鍵），再 `Skip`／`Take`。
- cursor 分頁：以 `SequenceId` 排序與篩選，多取一筆判斷有沒有下一頁（`GetMembersCursorAsync`）。令牌解碼在 `PagingHeaders`。
- 用 `TagWith($"{nameof(XxxRepository)}.{nameof(...)}")` 標出查詢來源；標籤會進日誌，不放使用者資料。
- 批次寫入用 `AddRange` 加一次 `SaveChangesAsync`；整批更新或刪除用 `ExecuteUpdateAsync`、`ExecuteDeleteAsync`。
- 原始 SQL 用 `FromSql` 的內插（會轉成參數），不拼接字串。
