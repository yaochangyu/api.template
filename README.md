# api.template — .NET WebAPI Development Template

**Language**: English | [繁體中文](./README.zh-TW.md)

A comprehensive .NET WebAPI development template implementing **Clean Architecture**, **layered architecture**, and **Result Pattern** best practices.

## 🧩 Use as a `dotnet new` Template

Generate a clean project with your chosen database (`sqlserver` / `postgres`) and Redis option (`true` / `false`). Unselected database packages, migrations, compose services, and Redis code are excluded from the generated output.

> **Important**: Installing from a local folder creates a path reference. Do **not** delete or move `~/.cache/api-template` (`$HOME\.cache\api-template`), or `dotnet new` will fail (exit code `103`).

### Install (latest)

**macOS / Linux (bash / zsh)**
```bash
git clone --depth 1 https://github.com/yaochangyu/api.template.git ~/.cache/api-template && dotnet new install ~/.cache/api-template/dotnet-project-template
```

**Windows (PowerShell)**
```powershell
git clone --depth 1 https://github.com/yaochangyu/api.template.git "$HOME\.cache\api-template"
dotnet new install "$HOME\.cache\api-template\dotnet-project-template"
```

### Pin a Specific Version (tag or commit)

**macOS / Linux (bash / zsh)**
```bash
git clone --depth 1 --branch v1.0.0 https://github.com/yaochangyu/api.template.git ~/.cache/api-template && dotnet new install ~/.cache/api-template/dotnet-project-template
```

**Windows (PowerShell)**
```powershell
git clone --depth 1 --branch v1.0.0 https://github.com/yaochangyu/api.template.git "$HOME\.cache\api-template"
dotnet new install "$HOME\.cache\api-template\dotnet-project-template"
```

### Generate a Project

```bash
# Default (SQL Server + Redis)
dotnet new api-template -n Acme.Shop-Api

# PostgreSQL without Redis
dotnet new api-template -n Acme.Shop-Api --database postgres --redis false
```

- `--database`: `sqlserver` (default) or `postgres`
- `--redis`: `true` (default) or `false`
- **Project name (`-n`) rules**: ASCII letters, digits, `.`, `-`, and `_` only, at least one letter, starting and ending with a letter or digit, no consecutive `..`, max 45 characters, no spaces, no C# keywords (e.g., `class`, `namespace`), and first segment must not conflict with BCL/core packages (e.g., `System`, `Microsoft`). Valid examples: `Acme.Shop`, `my-app`, `my_app`, `Acme.Shop-Api`, `123App`.

### Update

**macOS / Linux (bash / zsh)**
```bash
git -C ~/.cache/api-template pull --ff-only && dotnet new install ~/.cache/api-template/dotnet-project-template --force
```

**Windows (PowerShell)**
```powershell
git -C "$HOME\.cache\api-template" pull --ff-only
dotnet new install "$HOME\.cache\api-template\dotnet-project-template" --force
```

### Uninstall

**macOS / Linux (bash / zsh)**
```bash
dotnet new uninstall ~/.cache/api-template/dotnet-project-template
```

**Windows (PowerShell)**
```powershell
dotnet new uninstall "$HOME\.cache\api-template\dotnet-project-template"
```

## 📋 Quick Start

### Prerequisites
- .NET 10 SDK
- Docker & Docker Compose (`docker compose`, for SQL Server, Redis, and Seq)
- [go-task](https://taskfile.dev/installation/) (`task`, optional — equivalent commands without `task` are provided below)
  - macOS / Linux: `brew install go-task` or `sh -c "$(curl -fsSL https://taskfile.dev/install.sh)" -- -d -b ~/.local/bin`
  - Windows: `winget install Task.Task`
- Git

### Basic Steps

1. **Clone the project**
   ```bash
   git clone https://github.com/yaochangyu/api.template.git
   cd api.template/dotnet-project-template
   ```

2. **Prepare local config and start with a single command (`task dev`)**

   <!-- quickstart:commands:start -->
   ```bash
   [ -f env/local.env ] || cp env/local.env.example env/local.env
   task dev
   ```
   <!-- quickstart:commands:end -->

   `task dev` starts SQL Server, Redis, Redis Admin, and Seq (`docker compose --env-file env/local.env up -d --wait`), restores the repo-local tools (`dotnet tool restore`, including `dotnet-ef`, `nswag.consolecore`, and `refitter`; run `dotnet tool restore` before invoking `task codegen-api` standalone), applies EF Core migrations (`task ef-database-update`), and launches the WebAPI with `--local` (`env/local.env` is gitignored).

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

   > **SQL Server 2022 Volume Note**: Upgrading an existing SQL Server 2019 local volume to 2022 upgrades the database files in-place and cannot be downgraded.

   > **Port Overrides**: `docker-compose.yml` supports `SQL_PORT` (default `1433`), `REDIS_PORT` (default `6379`), `REDIS_ADMIN_PORT` (default `8006`), `SEQ_PORT` (default `5341`), and `API_PORT` (default `9527`). When changing ports in `env/local.env`, update the adjacent `SYS_DATABASE_CONNECTION_STRING`, `SYS_REDIS_URL`, `SYS_SEQ_URL`, and `ASPNETCORE_URLS` in `env/local.env` together (or override them via shell environment variables, which take precedence over `env/local.env`).

3. **Verify health checks & API**
   ```bash
   # Liveness (app is alive) -> 200 {"status":"Healthy"}
   curl http://localhost:9527/health/live

   # Readiness (SQL Server & Redis are reachable) -> 200 {"status":"Healthy","checks":{"sqlserver":{"status":"Healthy"},"redis":{"status":"Healthy"}}}
   curl http://localhost:9527/health/ready

   # OpenAPI specification (Development environment)
   curl http://localhost:9527/openapi/v1.json

   # Create & query a member (POST returns 204 No Content)
   curl -i -X POST http://localhost:9527/api/v2/members \
     -H "Content-Type: application/json" \
     -d '{"email":"alice@example.com","name":"Alice","age":25}'

   curl "http://localhost:9527/api/v2/members:offset" \
     -H "x-page-size: 10" \
     -H "x-page-index: 0"
   ```

4. **Run tests**
   ```bash
   dotnet test src/be/JobBank1111.Job.Management.sln   # Execute all unit and integration tests
   ```

   From the repository root, run the full local/CI check suite (links, `-warnaserror` build, unit tests, vulnerability audit, integration tests, and quickstart):
   ```bash
   ./scripts/check.sh all   # or ./scripts/check.sh fast for quick checks without Docker
   ```

   > **Docker connection (`DOCKER_HOST`)**: Testcontainers auto-detects the local Docker socket / named pipe by default. If your environment only exposes Docker over TCP (e.g., `tcp://127.0.0.1:2375`) or uses a remote Docker daemon, set `DOCKER_HOST=tcp://<host>:2375` before running tests (or configure `docker.host` in `~/.testcontainers.properties`).

## 📁 Directory Structure

```
api.template/
├── .claude/                          # Development tools & AI assistant guides
│   ├── CLAUDE.md                     # AI assistant behavior rules & plan management
│   ├── development-rules.md          # Development rules & best practices
│   ├── decision-framework.md         # Decision logic for API development
│   ├── skills/                       # Development helper skill definitions (16 total)
│   │   ├── api-development/          # API endpoint design & decision logic
│   │   ├── handler/                  # Business logic layer implementation
│   │   ├── repository-design/        # Data access layer design
│   │   ├── error-handling/           # Unified error handling patterns
│   │   ├── middleware/               # HTTP middleware implementation
│   │   ├── ef-core/                  # EF Core optimization guide
│   │   ├── bdd-testing/              # BDD integration tests (Reqnroll/Gherkin)
│   │   └── [9 other skills]
│   └── agents/                       # AI Agent workflows (architecture review, feature development, etc.)
│
├── dotnet-project-template/          # Main .NET project
│   ├── src/be/                       # Backend code
│   │   ├── JobBank1111.Infrastructure/    # Shared infrastructure (caching, logging, TraceContext)
│   │   ├── JobBank1111.Job.Contract/      # API contracts & auto-generated Client
│   │   ├── JobBank1111.Job.DB/            # EF Core DbContext & Entities
│   │   ├── JobBank1111.Job.WebAPI/        # API Controllers & middleware
│   │   ├── JobBank1111.Job.Test/          # Unit tests (Xunit)
│   │   └── JobBank1111.Job.IntegrationTest/ # Integration tests (Reqnroll/BDD)
│   │
│   ├── doc/                          # API specification documents
│   │   └── openapi.yml               # OpenAPI specification (Swagger)
│   │
│   ├── env/                          # Environment configuration
│   │   ├── .template-config.json     # Template configuration
│   │   └── local.env.example         # Local environment variables template (copy to local.env)
│   │
│   ├── k8s/                          # Kubernetes deployment configuration
│   ├── docker-compose.yml            # Local development environment (SQL Server, Redis, Seq)
│   └── Taskfile.yml                  # Common tasks (dev, build, test, migrations)
│
├── CLAUDE.md                         # AI assistant behavior rules & plan management
├── tree.md                           # Complete file listing
└── .archive/                         # Completed plan documents (for reference)
```

## 🏗️ Core Architecture

### Layered Design

```
HTTP Request
     ↓
[ Middleware Layer ]      # Logging, authentication, TraceContext, error handling
     ↓
[ Controller Layer ]      # HTTP routing & request validation (MemberController.cs)
     ↓
[ Handler Layer ]         # Business logic (MemberHandler.cs)
     ↓
[ Repository Layer ]      # Data access abstraction (MemberRepository)
     ↓
[ EF Core DbContext ]     # ORM implementation
     ↓
[ Database ]              # SQL Server / PostgreSQL
```

### Core Concepts

#### 1. **API Development Approach**

Choose the appropriate development approach based on your project stage (**must choose one, do not mix**):

| Approach | When to Use | Example File |
|----------|-----------|----------|
| **API First** | API specification is finalized, auto-generate Controller | `MemberV1ControllerImpl.cs` |
| **Code First** | Implement Controller directly without spec auto-generation | `MemberController.cs` |

👉 Detailed decision logic: see [.claude/decision-framework.md](./.claude/decision-framework.md#api-開發流程決策)

#### 2. **Other Core Concepts**

See the guides for usage and examples (Traditional Chinese):

- Result Pattern and error responses: [/error-handling SKILL](./.claude/skills/error-handling/SKILL.md)
- TraceContext (request tracing): [TraceContext management](./.claude/skills/middleware/references/tracecontext-management.md)
- Immutable objects and layering: [development rules](./.claude/development-rules.md)
- Async I/O: [async guidance](./.claude/decision-framework.md#非同步優化)

#### 3. **Authentication (Not Built-in)**

- This template has **no built-in authentication**: fake sign-in (`Signin`) is only active in the `Development` environment; in all other environments (such as `Production`), unauthenticated requests (including unknown paths) return `401 Unauthorized` until real authentication is added (endpoints marked with `AllowAnonymous`, such as `/health/live` and `/health/ready`, are excluded).
- **Where to replace**: replace `Signin` in [`TraceContextMiddleware.cs`](./dotnet-project-template/src/be/JobBank1111.Job.WebAPI/TraceContextMiddleware.cs) with your real authentication mechanism (e.g., JWT Bearer or Cookie Authentication) before deploying to production.

## 🛠️ Development Workflow

### Typical API Endpoint Implementation Flow

Suppose you need to implement a "Get Member List" endpoint:

1. **Choose development approach** (API First or Code First)
   ```bash
   /api-development
   ```

2. **Design data access layer**
   ```bash
   /repository-design
   ```

3. **Implement business logic layer**
   ```bash
   /handler
   ```

4. **Implement Controller**
   ```bash
   /handler   # Also generates Controller reference
   ```

5. **Implement BDD tests**
   ```bash
   /bdd-testing
   ```

6. **Verify completeness**
   ```bash
   dotnet test
   dotnet build
   ```

## 📖 Advanced Guides

Consult corresponding documentation based on your task:

| Task | Related Document | Location |
|------|---------|----------|
| Understanding development workflow | SKILL usage guide | [CLAUDE.md](./CLAUDE.md) |
| Designing API endpoints | API development decision framework | [.claude/decision-framework.md](./.claude/decision-framework.md) |
| Implementing Controller | Development rules & best practices | [.claude/development-rules.md](./.claude/development-rules.md) |
| Writing integration tests | BDD testing guide | [.claude/skills/bdd-testing/SKILL.md](./.claude/skills/bdd-testing/SKILL.md) |
| Caching design | Caching strategy decision | [.claude/decision-framework.md#caching-strategy](./.claude/decision-framework.md) |
| Security checks | Security scanning tools | [.claude/skills/security-*](./.claude/skills/) |

## 📚 Important Documents

- **[CLAUDE.md](./CLAUDE.md)** — AI assistant behavior rules, plan management, advanced topics index
- **[.claude/development-rules.md](./.claude/development-rules.md)** — Development rules and best practices
- **[CODING_STANDARDS.md](./CODING_STANDARDS.md)** — Code review standards (Traditional Chinese)
- **[dotnet-project-template/docs/development/reqnroll-best-practices.md](./dotnet-project-template/docs/development/reqnroll-best-practices.md)** — BDD/Gherkin testing guide

## 🔧 Common Commands

```bash
# Development
task dev                                                         # One-command start (compose + migrations + API)
dotnet build src/be/JobBank1111.Job.Management.sln               # Build the entire solution
dotnet run --project src/be/JobBank1111.Job.WebAPI -- --local    # Start API server with env/local.env
dotnet watch run --project src/be/JobBank1111.Job.WebAPI -- --local  # Hot reload mode

# Testing
dotnet test src/be/JobBank1111.Job.Management.sln                # Execute all tests (unit + integration)
dotnet test src/be/JobBank1111.Job.Management.sln --filter FullyQualifiedName~Member # Run specific test

# Database migrations (via Taskfile using repo-local dotnet-ef and MemberDbContextFactory)
task ef-migration-add MIGRATION_NAME=AddMemberTable
task ef-database-update

# Docker
docker compose --env-file env/local.env up -d --wait             # Start local development environment
docker compose down                                              # Stop development environment
docker compose logs -f                                           # View container logs
```

## 🎯 Development Policy

### Must Follow

- ✅ **Layered Architecture**: Controller → Handler → Repository → DbContext
- ✅ **Immutable Objects**: Use records and init properties
- ✅ **Async Operations**: All I/O uses async/await
- ✅ **Result Pattern**: Unified success/failure type
- ✅ **TraceContext**: Every request carries a TraceId
- ✅ **BDD Tests**: Integration tests use Gherkin/Reqnroll

### Prohibited

- ❌ Mixing API First and Code First approaches
- ❌ Skipping async/await (synchronous I/O blocks threads)
- ❌ Writing business logic directly in Controllers (violates layering)
- ❌ Mocking databases in any test (use real Docker containers when a database is needed)

## 🏗️ Architecture Decision

**Swagger packages removed in favor of .NET 10 native OpenAPI** (commit 15bcdf5)
- Removed: Swashbuckle.AspNetCore, Swashbuckle.AspNetCore.ReDoc, Scalar.AspNetCore  
- Now using: Microsoft.AspNetCore.OpenApi (built-in .NET 10 support)
- Program.cs updated: `app.MapOpenApi()` for native OpenAPI endpoint
- Simpler, fewer dependencies, native framework integration

## 📞 Questions & Support

- Workflow questions: Consult [CLAUDE.md](./CLAUDE.md) and SKILL documentation
- Development decisions: Refer to [.claude/decision-framework.md](./.claude/decision-framework.md)
- Technical issues: Check [.claude/development-rules.md](./.claude/development-rules.md)

---

**Version**: api.template v1.0  
**Last Updated**: 2026-07-11  
**Purpose**: For both human and AI Agent reading
