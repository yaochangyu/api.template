# JobBank1111

**Language**: English | [繁體中文](./README.zh-TW.md)

A .NET 10 WebAPI service built with Clean Architecture, layered design, and the Result Pattern.

## Prerequisites

- .NET 10 SDK
<!--#if (USE_POSTGRES)-->
<!--#if (USE_REDIS)-->
- Docker & Docker Compose (`docker compose`, for PostgreSQL, Redis, and Seq)
<!--#else-->
- Docker & Docker Compose (`docker compose`, for PostgreSQL and Seq)
<!--#endif-->
<!--#else-->
<!--#if (USE_REDIS)-->
- Docker & Docker Compose (`docker compose`, for SQL Server, Redis, and Seq)
<!--#else-->
- Docker & Docker Compose (`docker compose`, for SQL Server and Seq)
<!--#endif-->
<!--#endif-->
- [go-task](https://taskfile.dev/installation/) (`task`, optional — equivalent commands without `task` are provided below)

## Quick Start

1. **Prepare local configuration and start (`task dev`)**

   <!-- quickstart:commands:start -->
   ```bash
   [ -f env/local.env ] || cp env/local.env.example env/local.env
   task dev
   ```
   <!-- quickstart:commands:end -->

   > Passwords in `env/local.env.example` and `docker-compose.yml` are **for local development only** — never use them in production.

   <details>
   <summary>Without <code>task</code> (equivalent commands)</summary>

   <!-- quickstart:no-task:start -->
   ```bash
   [ -f env/local.env ] || cp env/local.env.example env/local.env
   docker compose --env-file env/local.env up -d --wait
   dotnet tool restore
   dotnet build src/be/JobBank1111.Job.Management.sln
   (cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef database update --context MemberDbContext)
   dotnet run --project src/be/JobBank1111.Job.WebAPI --no-build -- --local
   ```
   <!-- quickstart:no-task:end -->

   </details>

<!--#if (USE_POSTGRES)-->
   > **PostgreSQL 18 Data Persistence**: `docker-compose.yml` mounts `pg_data:/var/lib/postgresql` per the official `postgres:18-alpine` image layout so data persists across container recreations.
   >
   > **Timestamp precision**: PostgreSQL `timestamp with time zone` stores microseconds (6 decimals), so a time returned right after insert may carry one more digit than the stored value. It is not truncated.

<!--#else-->
   > **SQL Server 2022 Volume Note**: Upgrading an existing SQL Server 2019 volume to 2022 upgrades the database files in-place and cannot be downgraded.

<!--#endif-->
   > **Port Overrides**: `docker-compose.yml` supports overriding host ports via
<!--#if (USE_POSTGRES)-->
   > `POSTGRES_PORT` (default `5432`),
<!--#else-->
   > `SQL_PORT` (default `1433`),
<!--#endif-->
<!--#if (USE_REDIS)-->
   > `REDIS_PORT` (default `6379`), `REDIS_ADMIN_PORT` (default `8006`),
<!--#endif-->
   > `SEQ_PORT` (default `5341`), and `API_PORT` (default `9527`).
   > When changing ports in `env/local.env`, update the adjacent `SYS_DATABASE_CONNECTION_STRING`,
<!--#if (USE_REDIS)-->
   > `SYS_REDIS_URL`,
<!--#endif-->
   > `SYS_SEQ_URL`, and `ASPNETCORE_URLS` (or override them via shell environment variables).

2. **Verify Health Checks & API**
   ```bash
   # Liveness -> 200 {"status":"Healthy"}
   curl http://localhost:9527/health/live

   # Readiness -> 200
   curl http://localhost:9527/health/ready

   # OpenAPI (Development)
   curl http://localhost:9527/openapi/v1.json

   # Create & query a member
   curl -i -X POST http://localhost:9527/api/v2/members \
     -H "Content-Type: application/json" \
     -d '{"email":"alice@example.com","name":"Alice","age":25}'

   curl "http://localhost:9527/api/v2/members:offset" \
     -H "x-page-size: 10" \
     -H "x-page-index: 0"
   ```

3. **Run Tests**
   ```bash
   dotnet test src/be/JobBank1111.Job.Test/JobBank1111.Job.Test.csproj
   dotnet test src/be/JobBank1111.Job.IntegrationTest/JobBank1111.Job.IntegrationTest.csproj
   ```

## Database Migrations

After changing an entity (for example adding `public string? Phone { get; set; }` to `src/be/JobBank1111.Job.DB/Entities/Member.cs`), add a migration and apply it:

```bash
task ef-migration-add MIGRATION_NAME=AddMemberPhone
task ef-database-update
```

Without `task` (run `dotnet tool restore` first; `env/local.env` must exist):

<!-- migration:add:start -->
```bash
(cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef migrations add AddMemberPhone --context MemberDbContext)
(cd src/be/JobBank1111.Job.DB && dotnet tool run dotnet-ef database update --context MemberDbContext)
```
<!-- migration:add:end -->

<!--#if (!USE_REDIS)-->
## Caching

The cache lives in the memory of a single instance. With several instances, cache entries and page invalidation are not synchronized between them; switch to a distributed cache shared by all instances before scaling out.

<!--#endif-->
## Security Notice

This project has **no built-in authentication** by default: mock sign-in (`Signin`) is only active in `Development`. Before deploying to production, replace `Signin` in `src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs` with your real authentication mechanism (e.g., JWT Bearer or Cookie Authentication).
