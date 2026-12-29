---
name: caching-strategy
description: 新增快取、改分頁查詢或寫入會影響清單時用：現有的分頁快取、版本鍵失效、快取鍵與不可快取的資料。
---

# 快取

## 現有做法

[MemberRepository.cs](../../../src/be/JobBank1111.Job.WebAPI/Member/MemberRepository.cs) 直接用 `IDistributedCache`，只快取 offset 分頁；cursor 分頁與單筆查詢不快取。只有一層快取。
<!--#if (USE_REDIS)-->

`IDistributedCache` 的實作是 Redis（環境變數 `SYS_REDIS_URL`），多個執行個體共用。
<!--#else-->

`IDistributedCache` 的實作是記憶體版（`AddDistributedMemoryCache`），每個執行個體各自一份：部署多台時，快取與失效不會互相同步。
<!--#endif-->

| 項目 | 值 |
|------|----|
| 分頁鍵 | `MemberData:{版本}:{pageIndex}:{pageSize}`（[CacheKeys.cs](../../../src/be/JobBank1111.Job.WebAPI/CacheKeys.cs)） |
| 版本鍵 | `MemberData:version`，沒有時視為 `0` |
| 分頁 TTL | 5 分鐘 |
| 版本 TTL | 分頁 TTL 的 2 倍 |
| 略過快取 | 請求標頭 `cache-control: no-cache`（`GetNoCache`）；略過讀取，查到的結果仍寫回 |

## 失效：換版本

分頁組合無法逐一列舉，寫入成功後把版本鍵換成新的 GUID，舊分頁自然過期。新增任何改變清單內容的寫入，都要呼叫 `InvalidatePagesAsync()`。

三個順序不可顛倒：

- 讀取時**先取版本、再查資料庫**，查詢期間有人寫入時，舊資料只會落在舊版本的鍵。
- 寫入時**先存資料庫、再換版本**。
- 換版本用 `CancellationToken.None`：資料已寫入，請求取消也要完成失效。
<!--#if (USE_REDIS)-->

Redis 失效時：寫入端捕捉 `RedisException`、`RedisTimeoutException`，記一次警告，不讓新增失敗（[會員.Redis.feature](../../../src/be/JobBank1111.Job.IntegrationTest/_02_Member/會員.Redis.feature)）；分頁最多舊 5 分鐘。讀取端沒有攔截，Redis 連不上時 offset 查詢回 500。
<!--#endif-->

## 新增快取時

- 先確認讀取頻率高、資料可以容忍延遲。
- 鍵用 `nameof(CacheKeys.X)` 開頭，加上區分結果的每個參數。
- 鍵與值不放密碼、token；鍵不放 Email 等個資（鍵會出現在快取監看與日誌）。
- 一定設 `AbsoluteExpirationRelativeToNow`。
- 寫出失效方式，並加整合測試：寫入後下一次查詢看得到（[會員.feature](../../../src/be/JobBank1111.Job.IntegrationTest/_02_Member/會員.feature)）。

[CacheProviderFactory.cs](../../../src/be/JobBank1111.Infrastructure/Caching/CacheProviderFactory.cs) 提供 `ICacheProvider` 抽象，已註冊但會員功能沒有使用；`DEFAULT_CACHE_EXPIRATION` 只影響它。
