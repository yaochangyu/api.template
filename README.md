# api.template — .NET WebAPI Development Template

**Language**: English | [繁體中文](./README.zh-TW.md)

A comprehensive .NET WebAPI development template implementing **Clean Architecture**, **layered architecture**, and **Result Pattern** best practices.

## 📋 Quick Start

### Prerequisites
- .NET 8+ SDK
- Docker & Docker Compose (for database and cache test environments)
- Git

### Basic Steps

1. **Clone the project**
   ```bash
   git clone https://github.com/yaochangyu/api.template.git
   cd api.template/dotnet-project-template
   ```

2. **Configure environment variables**
   ```bash
   cp env/local.env .env
   # Edit .env to set local database connection strings, Redis address, etc.
   ```

3. **Start development environment**
   ```bash
   docker-compose up -d      # Start SQL Server, Redis, etc.
   dotnet build               # Build the solution
   dotnet run --project src/be/JobBank1111.Job.WebAPI
   ```

4. **Verify API is running**
   ```bash
   curl http://localhost:9527/openapi/v1.json
   ```

5. **Run tests**
   ```bash
   dotnet test                # Execute all unit and integration tests
   ```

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
│   │   └── local.env                 # Local environment variables
│   │
│   ├── k8s/                          # Kubernetes deployment configuration
│   ├── docker-compose.yml            # Local development environment (DB, Redis)
│   └── Taskfile.yml                  # Common tasks (build, test, deploy)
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
dotnet build                                    # Build the entire solution
dotnet run --project src/be/JobBank1111.Job.WebAPI   # Start API server
dotnet watch run --project src/be/JobBank1111.Job.WebAPI  # Hot reload mode

# Testing
dotnet test                                     # Execute all tests (unit + integration)
dotnet test --filter FullyQualifiedName~Member # Run specific test

# Database migrations (via Taskfile; needs a design-time DbContext factory, not yet provided, see #3)
task ef-migration-add MIGRATION_NAME=CreateMemberTable
task ef-database-update

# Docker
docker-compose up -d                            # Start local development environment
docker-compose down                             # Stop development environment
docker-compose logs -f                          # View container logs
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
