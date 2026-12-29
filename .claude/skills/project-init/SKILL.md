---
name: project-init
description: 用 dotnet new 範本建立新的 .NET 10 Web API 專案（SQL Server 或 PostgreSQL、可選 Redis），並實際編譯、測試、啟動到健康檢查通過。要建立、初始化、開一個新的 API 專案時用。
---

# 建立新的 Web API 專案

產生與改名由 `dotnet new api-template` 負責；這裡只做詢問、執行指令、確認能運作。範本檔案不自行複製或改寫。

遇到標示「停下」的情況：回報原因與可行的做法，等使用者決定。既有的檔案、資料夾、行程、容器與 volume 一律原樣保留。

## 1. 收集需求

使用者已給的不再問，缺的一次問完：

| 項目 | 可選值 |
|------|--------|
| 專案名稱 | 見下方規則 |
| 資料庫 | `sqlserver`、`postgres` |
| Redis | `true`、`false` |
| 目的資料夾 | 預設 `目前目錄/<名稱>` |

名稱規則（`dotnet new` 不檢查，編譯才擋，所以現在先查）：只用英數、`.`、`-`、`_`；頭尾是英數、至少一個字母、沒有 `..`；45 字元以內；點分隔的任一段不是 C# 保留字；第一段不是 `System`、`Microsoft`、`Serilog`、`FluentValidation`、`Refit`、`Reqnroll`、`Xunit`、`Testcontainers`、`Flurl`、`Json`、`CSharpFunctionalExtensions`、`DotNet`、`StackExchange`、`Member`、`Npgsql`（僅 postgres）。

## 2. 前置檢查

```bash
git --version
dotnet --list-sdks          # 要有 10.x
docker info --format '{{.ServerVersion}}'
docker compose version
```

```powershell
git --version
dotnet --list-sdks
docker info --format '{{.ServerVersion}}'
docker compose version
```

- 缺 .NET 10 SDK 或 git：停下，給 <https://dotnet.microsoft.com/download/dotnet/10.0> 等官方安裝連結，不自行安裝。
- Docker 指令不存在、daemon 沒開或沒有 `docker compose`：停下，問使用者要等 Docker 就緒，還是只做到「產生、編譯、單元測試」。後者的回報要寫明「未啟動、未完成」。

目的資料夾必須不存在，或是空目錄（`dotnet new` 會直接混入非空目錄）。路徑去掉結尾的 `/`：

```bash
DEST="<目的資料夾>"
if [ -L "$DEST" ]; then echo "停下：目的地是 symlink"
elif [ -e "$DEST" ] && { [ ! -d "$DEST" ] || [ -n "$(ls -A "$DEST")" ]; }; then echo "停下：目的地已有內容"
else echo "目的地可用"; fi
```

```powershell
$Dest = "<目的資料夾>"
$item = Get-Item -LiteralPath $Dest -Force -ErrorAction SilentlyContinue
if ($item -and $item.LinkType) { "停下：目的地是連結" }
elseif ($item -and (-not $item.PSIsContainer -or (Get-ChildItem -LiteralPath $Dest -Force))) { "停下：目的地已有內容" }
else { "目的地可用" }
```

目的地有內容時，請使用者換名稱或資料夾。

## 3. 安裝或更新範本

來源與快取位置可用環境變數 `API_TEMPLATE_REPO`、`API_TEMPLATE_DIR` 覆寫。執行前把實際使用的兩個值告訴使用者，最後回報也列出。

```bash
REPO="${API_TEMPLATE_REPO:-https://github.com/yaochangyu/api.template.git}"
CACHE="${API_TEMPLATE_DIR:-$HOME/.cache/api-template}"
norm() { sed -E 's#^(ssh://)?git@([^:/]+)[:/]#https://\2/#; s#/+$##; s#\.git$##'; }
echo "範本來源: $REPO"; echo "快取: $CACHE"
if [ -z "$(ls -A "$CACHE" 2>/dev/null)" ]; then
  git clone --depth 1 "$REPO" "$CACHE"
elif [ "$(git -C "$CACHE" rev-parse --show-toplevel 2>/dev/null)" != "$(cd "$CACHE" 2>/dev/null && pwd -P)" ] ||
     [ "$(git -C "$CACHE" remote get-url origin 2>/dev/null | norm)" != "$(printf '%s' "$REPO" | norm)" ]; then
  echo "停下：$CACHE 不是這個範本的 clone"; false
elif git -C "$CACHE" symbolic-ref -q HEAD >/dev/null; then
  git -C "$CACHE" pull --ff-only
else
  echo "固定版本（detached HEAD），不更新"
fi &&
git -C "$CACHE" rev-parse HEAD &&
OUT="$(DOTNET_CLI_UI_LANGUAGE=en dotnet new install "$CACHE/dotnet-project-template" --force 2>&1)" &&
printf '%s\n' "$OUT" &&
case "$OUT" in *"resolve this conflict"*) echo "停下：多個範本套件衝突"; false ;; esac &&
HELP="$(dotnet new api-template --help 2>&1)" &&
case "$HELP" in
  *--database*--redis*) echo "範本可用" ;;
  *) echo "停下：範本過舊"; false ;;
esac
```

```powershell
$Repo = if ($env:API_TEMPLATE_REPO) { $env:API_TEMPLATE_REPO } else { "https://github.com/yaochangyu/api.template.git" }
$Cache = if ($env:API_TEMPLATE_DIR) { $env:API_TEMPLATE_DIR } else { Join-Path $HOME ".cache/api-template" }
function Norm($u) { "$u" -replace '^(ssh://)?git@(?<h>[^:/]+)[:/]', 'https://${h}/' -replace '/+$', '' -replace '\.git$', '' }
"範本來源: $Repo"; "快取: $Cache"
$ok = $true
if (-not (Test-Path -LiteralPath $Cache) -or -not (Get-ChildItem -LiteralPath $Cache -Force)) {
    git clone --depth 1 $Repo $Cache; $ok = $LASTEXITCODE -eq 0
} else {
    $top = git -C $Cache rev-parse --show-toplevel 2>$null
    $same = $top -and ((Resolve-Path $top).Path -eq (Resolve-Path $Cache).Path)
    if (-not $same -or (Norm (git -C $Cache remote get-url origin 2>$null)) -ne (Norm $Repo)) {
        "停下：$Cache 不是這個範本的 clone"; $ok = $false
    } else {
        git -C $Cache symbolic-ref -q HEAD | Out-Null
        if ($LASTEXITCODE -eq 0) { git -C $Cache pull --ff-only; $ok = $LASTEXITCODE -eq 0 }
        else { "固定版本（detached HEAD），不更新" }
    }
}
if ($ok) {
    git -C $Cache rev-parse HEAD
    $env:DOTNET_CLI_UI_LANGUAGE = "en"
    $out = dotnet new install "$Cache/dotnet-project-template" --force 2>&1 | Out-String
    $out
    $help = dotnet new api-template --help 2>&1 | Out-String
    if ($out -match 'resolve this conflict') { "停下：多個範本套件衝突" }
    elseif ($help -match '--database' -and $help -match '--redis') { "範本可用" }
    else { "停下：範本過舊" }
}
```

完成條件：印出 commit，且最後一行是「範本可用」。

- clone 或 `pull --ff-only` 失敗（離線、分歧）：停下回報，不拿舊版硬做。
- 「多個範本套件衝突」（同一範本先前從別的路徑裝過）：停下，列出各路徑；使用者同意後才以 `dotnet new uninstall <舊路徑>` 解除安裝（不刪資料夾），再重跑本節。
- 「範本過舊」（沒有 `--database` 或 `--redis` 參數）：停下回報版本。
- 使用者指定版本（commit SHA）：改用新的快取資料夾，`git init` 後 `git fetch --depth 1 <來源> <SHA>`、`git checkout FETCH_HEAD`；取不到就停下回報。

## 4. 產生

```bash
dotnet new api-template -n "<名稱>" -o "<目的資料夾>" --database <sqlserver|postgres> --redis <true|false>
ls "<目的資料夾>/CLAUDE.md"
```

PowerShell 的 `dotnet new` 指令相同，確認檔案改用 `Test-Path "<目的資料夾>/CLAUDE.md"`。不帶 `--force`。沒有 `CLAUDE.md` 表示範本過舊，停下。

## 5. 本機設定、埠號與容器名稱

你的 shell 裡同名的環境變數會蓋過 `env/local.env`，Migration 可能套到別的資料庫。**第 5～7 節每個指令區塊開頭都先清掉它們**：

```bash
unset SYS_DATABASE_CONNECTION_STRING SYS_REDIS_URL SYS_SEQ_URL ASPNETCORE_URLS ASPNETCORE_ENVIRONMENT \
  EXTERNAL_API DEFAULT_CACHE_EXPIRATION COMPOSE_PROJECT_NAME COMPOSE_FILE SQL_PORT MSSQL_SA_PASSWORD \
  POSTGRES_PORT POSTGRES_DB POSTGRES_USER POSTGRES_PASSWORD REDIS_PORT REDIS_ADMIN_PORT SEQ_PORT API_PORT
```

```powershell
'SYS_DATABASE_CONNECTION_STRING','SYS_REDIS_URL','SYS_SEQ_URL','ASPNETCORE_URLS','ASPNETCORE_ENVIRONMENT',
'EXTERNAL_API','DEFAULT_CACHE_EXPIRATION','COMPOSE_PROJECT_NAME','COMPOSE_FILE','SQL_PORT','MSSQL_SA_PASSWORD',
'POSTGRES_PORT','POSTGRES_DB','POSTGRES_USER','POSTGRES_PASSWORD','REDIS_PORT','REDIS_ADMIN_PORT','SEQ_PORT','API_PORT' |
    ForEach-Object { Remove-Item "Env:$_" -ErrorAction SilentlyContinue }
```

建立設定檔後檢查埠號與 compose 專案名稱：

```bash
cd "<目的資料夾>" || exit
[ -f env/local.env ] || cp env/local.env.example env/local.env
for p in $(sed -n 's/^[A-Z_]*_PORT=//p' env/local.env); do
  bash -c "exec 3<>/dev/tcp/127.0.0.1/$p" 2>/dev/null && echo "占用: $p"
done
N="$(sed -n 's/^COMPOSE_PROJECT_NAME=//p' env/local.env)"
echo "compose 專案: $N"
docker ps -a --filter "label=com.docker.compose.project=$N" --format '容器: {{.Names}}'
docker volume ls -q --filter "label=com.docker.compose.project=$N"
```

```powershell
Set-Location "<目的資料夾>" -ErrorAction Stop
if (-not (Test-Path env/local.env)) { Copy-Item env/local.env.example env/local.env }
Select-String -Path env/local.env -Pattern '^[A-Z_]*_PORT=(\d+)' | ForEach-Object {
    $p = $_.Matches[0].Groups[1].Value
    if (Get-NetTCPConnection -State Listen -LocalPort $p -ErrorAction SilentlyContinue) { "占用: $p" }
}
$N = (Select-String -Path env/local.env -Pattern '^COMPOSE_PROJECT_NAME=(.*)$').Matches[0].Groups[1].Value
"compose 專案: $N"
docker ps -a --filter "label=com.docker.compose.project=$N" --format '容器: {{.Names}}'
docker volume ls -q --filter "label=com.docker.compose.project=$N"
```

完成條件：沒有任何「占用」，且該名稱沒有容器也沒有 volume。否則改 `env/local.env` 後重跑本節：

- 名稱已有容器或 volume（可能是舊資料）：換 `COMPOSE_PROJECT_NAME`。
- 埠號被占用，或使用者指定了埠號：改 `*_PORT`，同一檔案裡對應的值一起改——`SQL_PORT`／`POSTGRES_PORT` 對 `SYS_DATABASE_CONNECTION_STRING`、`REDIS_PORT` 對 `SYS_REDIS_URL`、`SEQ_PORT` 對 `SYS_SEQ_URL`、`API_PORT` 對 `ASPNETCORE_URLS`。

## 6. 編譯與測試

在目的資料夾執行，PowerShell 指令相同：

```bash
dotnet tool restore
dotnet build src/be/<名稱>.Job.Management.sln
dotnet test src/be/<名稱>.Job.Test --no-build
dotnet test src/be/<名稱>.Job.IntegrationTest --no-build
```

完成條件：建置 0 warning、0 error，兩個測試專案都通過。整合測試自己起臨時容器，首次要下載映像。任一失敗就停下，附上錯誤。

## 7. 啟動與健康檢查

先放第 5 節的清除指令，再執行（`up` 失敗就不往下做）：

```bash
cd "<目的資料夾>" || exit
docker compose --env-file env/local.env up -d --wait &&
(cd src/be/<名稱>.Job.DB && dotnet tool run dotnet-ef database update --context MemberDbContext) &&
{
  PORT="$(sed -n 's/^API_PORT=//p' env/local.env)"
  LOG="$(mktemp)"
  ROOT="$PWD"; cd src/be/<名稱>.Job.WebAPI || exit
  nohup dotnet bin/Debug/net10.0/<名稱>.Job.WebAPI.dll --local >"$LOG" 2>&1 &
  API_PID=$!
  ready= ok=
  for i in $(seq 60); do
    kill -0 "$API_PID" 2>/dev/null || break
    grep -q 'Now listening on' "$LOG" &&
      curl -fs --max-time 3 "http://localhost:$PORT/health/ready" && { ready=1; break; }
    sleep 1
  done
  echo
  if [ -n "$ready" ] && curl -fsS --max-time 3 "http://localhost:$PORT/health/live"; then
    ok=1; echo; echo "健康檢查通過"
  else
    echo "健康檢查失敗"; tail -n 40 "$LOG"
  fi
  kill "$API_PID" 2>/dev/null
  wait "$API_PID" 2>/dev/null
  if kill -0 "$API_PID" 2>/dev/null; then echo "API 仍在執行: $API_PID"; else echo "API 已停止"; fi
  if [ -n "$ok" ]; then rm -f "$LOG"; else echo "日誌: $LOG"; fi
  cd "$ROOT"
}
```

```powershell
Set-Location "<目的資料夾>" -ErrorAction Stop
docker compose --env-file env/local.env up -d --wait
if ($LASTEXITCODE -ne 0) { throw "容器啟動失敗" }
Push-Location src/be/<名稱>.Job.DB
dotnet tool run dotnet-ef database update --context MemberDbContext
$migrated = $LASTEXITCODE -eq 0
Pop-Location
if (-not $migrated) { throw "Migration 失敗" }
$port = (Select-String -Path env/local.env -Pattern '^API_PORT=(\d+)').Matches[0].Groups[1].Value
$log = [IO.Path]::GetTempFileName()
$api = Start-Process dotnet -RedirectStandardOutput $log -ArgumentList 'bin/Debug/net10.0/<名稱>.Job.WebAPI.dll','--local' `
    -WorkingDirectory (Resolve-Path src/be/<名稱>.Job.WebAPI) -PassThru
$ready = $false
foreach ($i in 1..60) {
    if ($api.HasExited) { break }
    if (Select-String -Path $log -Pattern 'Now listening on' -Quiet) {
        try { Invoke-RestMethod "http://localhost:$port/health/ready" -TimeoutSec 3; $ready = $true; break } catch { }
    }
    Start-Sleep 1
}
$ok = $false
if ($ready) { try { Invoke-RestMethod "http://localhost:$port/health/live" -TimeoutSec 3; $ok = $true } catch { "$_" } }
if ($ok) { "健康檢查通過" }
else { "健康檢查失敗"; Get-Content $log -Tail 40 }
if (-not $api.HasExited) { Stop-Process -Id $api.Id }
Wait-Process -Id $api.Id -Timeout 30 -ErrorAction SilentlyContinue
if ($api.HasExited) { "API 已停止" } else { "API 仍在執行: $($api.Id)" }
if ($ok) { Remove-Item -LiteralPath $log } else { "日誌: $log" }
```

空資料庫第一次套用 Migration 時，EF 會印一筆查 `__EFMigrationsHistory` 失敗的訊息；成敗以指令的結束代碼為準。

完成條件：這次啟動的 API 印出 `Now listening on`、`ready` 與 `live` 都回 `Healthy`，且最後印出「API 已停止」。

容器：使用者沒說要保留就詢問；要停用 `docker compose --env-file env/local.env down`（不加任何刪除 volume 的參數）。啟動失敗時也只用這個指令收掉本次建立的容器；第 5 節已確認啟動前該名稱底下沒有任何東西。

## 8. 回報

列出：範本來源、快取路徑、commit；專案路徑與選項；第 6、7 節每一步的指令與結果；改過哪些埠號或名稱；保留中的容器與 volume。任一步沒跑或失敗就照實寫，不宣稱完成。

並提醒：專案沒有內建登入驗證，上線前要換掉假登入。之後的開發依專案內的 `CLAUDE.md`。
