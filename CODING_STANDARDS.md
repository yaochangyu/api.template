# 程式審查標準（指向本文）

本檔不是條文，未讀到本文前不得審查。

本文：[dotnet-project-template/CODING_STANDARDS.md](./dotnet-project-template/CODING_STANDARDS.md)

其他專案以固定路徑引用時，先取得審查當下的 commit SHA，用它讀本文，並在審查報告記下這個 SHA，之後才查得到依據哪一版判斷：

```bash
gh api repos/yaochangyu/api.template/commits/main --jq .sha
gh api "repos/yaochangyu/api.template/contents/dotnet-project-template/CODING_STANDARDS.md?ref=<SHA>" --jq .content | base64 -d
```

本文搬移前的舊 SHA，根目錄的 `CODING_STANDARDS.md` 仍是全文。
