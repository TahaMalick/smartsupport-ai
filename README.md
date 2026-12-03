# SmartSupport AI

**Smarter Support. Faster Solutions. Happier Customers.**

An enterprise-style, multi-tenant, AI-powered customer support SaaS platform: ticketing with SLAs, a RAG chatbot grounded in each organization's own knowledge base, live agent chat, team management, analytics and subscription billing.

> **Status:** architecture, backend foundation (auth, tenancy, organizations, team, platform admin) and the matching React screens are in place. See [docs/ROADMAP.md](docs/ROADMAP.md) for progress and verification status.

## Tech stack

| Layer | Technology |
|---|---|
| API | ASP.NET Core 10, C#, Clean Architecture, EF Core 10, SQL Server, ASP.NET Core Identity, JWT + rotating refresh tokens, FluentValidation, Serilog, Swagger, rate limiting, SignalR (Phase 6) |
| AI (Phase 4) | OpenAI (chat + embeddings), RAG, PostgreSQL + pgvector, Semantic Kernel where useful, document pipeline (PDF / DOCX / TXT / MD) |
| Frontend (Phase 5) | React, TypeScript, Vite, Tailwind CSS, shadcn/ui, TanStack Query, React Hook Form + Zod, Recharts, Axios |
| Infra | Docker, Docker Compose, Redis, GitHub Actions, Azure (Container Apps, Azure SQL, Cache for Redis, PostgreSQL, Key Vault) |

## Highlights

* **Tenant isolation in depth** — tenant comes only from the signed JWT; EF Core global query filters (fail closed), a SaveChanges interceptor that blocks cross-tenant writes, defence-in-depth service checks, and 404 for other tenants' resources. Proven by API-level and database-level tests.
* **Secure sessions** — 15-minute access tokens, httpOnly SameSite=Strict refresh cookie, rotation with reuse detection, immediate revocation through a Redis deny-list, lockout, audit log.
* **SaaS-ready** — plans with seat / ticket / AI-token / document limits enforced at the use case; Super Admin console for tenants.
* **Consistent API** — one response envelope, field-level validation errors, whitelisted sorting, pagination, trace ids.

## Run it locally (Visual Studio + VS Code)

**Prerequisites:** Visual Studio 2026 (or 2022 17.14+ with the .NET 10 SDK) with the *ASP.NET and web development* workload, SQL Server LocalDB (installed with Visual Studio) or any SQL Server instance, Node.js 20+, VS Code.

### 1. Backend API (Visual Studio)

1. Open `SmartSupport.sln` in Visual Studio.
2. Right-click **SmartSupport.API** → *Set as Startup Project*, pick the **http** profile, press **F5**.
3. Swagger opens at http://localhost:5080/swagger.

On first start the API creates the `SmartSupport` database in LocalDB and seeds roles, plans, a Super Admin and two demo organizations. No Docker or Redis is needed in Development (an in-memory cache is used).

To use a full SQL Server instance instead of LocalDB, change `ConnectionStrings:DefaultConnection` in `src/SmartSupport.API/appsettings.Development.json`, for example:

```json
"DefaultConnection": "Server=.;Database=SmartSupport;Trusted_Connection=True;TrustServerCertificate=True"
```

Run the tests from **Test Explorer** (or `dotnet test`). They use their own in-memory database.

### 2. Frontend (VS Code)

```bash
cd frontend
npm install
npm run dev
```

Open http://localhost:5173. The Vite dev server proxies `/api` to the API on port 5080, so keep the API running. Sign in with a demo account (listed below, also one-click on the dev login page).

### Docker alternative

```bash
cp .env.example .env            # change every CHANGE_ME value
docker compose up -d --build
```

API & Swagger: http://localhost:8080/swagger. Emails (verification, reset, invitations) are written to the API log in Development: `docker compose logs -f api`. In Visual Studio they appear in the *Output* / console window.

### Database migrations

```bash
scripts/add-migration.sh InitialCreate               # Windows: ./scripts/add-migration.ps1 -Name InitialCreate
dotnet ef database update --project src/SmartSupport.Infrastructure --startup-project src/SmartSupport.API
```

Until the first migration exists, Development creates the schema automatically. Details and the ER diagram: [docs/DATABASE.md](docs/DATABASE.md).

## Demo credentials

Seeded when `Database:SeedDemoData=true` (Development / docker default). Password for all accounts: `Demo@12345`.

| Role | Email | Organization |
|---|---|---|
| Super Admin | superadmin@smartsupport.demo | — (platform) |
| Business Admin | admin@acme.demo | Acme Cloud (`acme`, Professional plan) |
| Support Agent | sarah@acme.demo, mike@acme.demo | Acme Cloud |
| Customer | customer@acme.demo, emma.customer@acme.demo | Acme Cloud |
| Business Admin | admin@globex.demo | Globex Retail (`globex`, Starter plan) |
| Support Agent | agent@globex.demo | Globex Retail |
| Customer | customer@globex.demo | Globex Retail |

Sign in as `admin@acme.demo` and `admin@globex.demo` in two browsers to see tenant isolation in action. The customer portals are at http://localhost:5173/portal/acme and http://localhost:5173/portal/globex.

## Screens available now

| Screen | Route | Who |
|---|---|---|
| Sign in, create organization, forgot / reset password, verify email, accept invitation | `/login`, `/register`, ... | everyone |
| Organization onboarding | `/onboarding` | new Business Admin |
| Dashboard: open tickets, response and resolution times, CSAT, SLA compliance, volume and status charts, agent performance, recent tickets and activity | `/` | admins, agents |
| Customer home with recent requests | `/` | customers |
| Tickets: queue views, filters, search, SLA indicators | `/tickets` | everyone (customers see their own) |
| Ticket detail: conversation, replies, internal notes, attachments, assignment, tags, history, rating | `/tickets/:id` | everyone |
| New ticket / request | `/tickets/new` | everyone |
| Notifications (live) | `/notifications` (and the bell) | everyone |
| Live chat inbox: waiting, mine, all open, closed; claim, assign, close, create ticket; typing indicators | `/conversations` | admins, agents |
| Chat with the support team: AI assistant first (cited answers, rate answers, "Talk to a person"), then an agent | `/chat` | customers |
| Help center: ask a question (streamed, cited answer) and browse public articles | `/help` | everyone in an organization |
| Knowledge base: upload PDF / DOCX / TXT / MD, write articles, visibility, categories, re-index, inspect passages, try the assistant | `/knowledge` | admins (agents read-only) |
| AI insights: tokens vs plan allowance, cost estimate, assistant chats, handoff rate, helpful answers | `/ai` | admins |
| Team performance | `/team/performance` | admins, agents |
| Billing: plan, usage, plan changes, invoices (development mock payments) | `/billing` | admins |
| Team: members, roles, deactivate, invitations | `/team` | admins |
| Settings: organization profile, support and AI settings, categories, tags, SLA targets, portal link, plan | `/settings` | admins |
| My profile: details, password, signed-in devices | `/profile` | everyone |
| Super Admin: platform totals, organizations, suspend / reactivate | `/platform` | Super Admin |
| Branded customer portal: sign in / create account | `/portal/:slug` | public |

**AI assistant.** Without an OpenAI key the API uses a clearly labelled *development* provider: it finds passages by keyword and quotes them (answers start with "[Development mock — no OpenAI key configured]"), so the whole flow works offline. To use OpenAI, set the key as an environment variable, never in a file that is committed:

```powershell
# PowerShell, in the terminal that runs the API (or in launchSettings / user secrets)
$env:OpenAI__ApiKey = "sk-..."
dotnet user-secrets set "OpenAI:ApiKey" "sk-..." --project src/SmartSupport.API   # alternative
```

Vectors are stored in SQL Server by default (fine for development). For production, run the `vectordb` service from `docker-compose.yml` (PostgreSQL + pgvector) and set `ConnectionStrings__VectorDb`. The demo organizations come with help articles (Acme: servers, billing, passwords and an internal incident runbook; Globex: shipping, returns, damaged items) that are indexed on first start. Try asking `customer@acme.demo`'s chat "How long do refunds take?" and then "I want to talk to a person".

To try live chat, sign in as `customer@acme.demo` in one browser and `sarah@acme.demo` in another (or a private window). Uploaded attachments are stored under `src/SmartSupport.API/App_Data/uploads` in Development.

## Tests

```bash
dotnet test SmartSupport.slnx
```

The integration tests boot the real API with `WebApplicationFactory` against an in-memory SQLite database and capture outgoing email, so verification, password reset and invitation flows are exercised end to end. See the test inventory in [docs/ROADMAP.md](docs/ROADMAP.md#phase-2-report).

## Project structure

```
src/
  SmartSupport.API/             controllers, auth wiring, middleware, Swagger, (SignalR hubs)
  SmartSupport.Application/     use-case services, DTOs, validators, interfaces
  SmartSupport.Domain/          entities, enums
  SmartSupport.Infrastructure/  EF Core, Identity, JWT, email, Redis, seeding, (OpenAI, pgvector)
  SmartSupport.Shared/          ApiResponse, paging, role/claim constants
tests/SmartSupport.Tests/       unit + integration tests
docs/                           architecture, database, API spec, roadmap
frontend/                       React + TypeScript app (Vite, Tailwind, TanStack Query)
```

## Documentation

* [Architecture](docs/ARCHITECTURE.md) — system & layer diagrams, multi-tenancy, auth design, security map, folder structures
* [Database](docs/DATABASE.md) — ER diagram, indexes, vector storage, setup
* [API specification](docs/API.md) — every endpoint, access rules, implementation status
* [Roadmap & phase reports](docs/ROADMAP.md)

## Security notes

* No secrets in source control; production values come from environment variables or Azure Key Vault.
* The OpenAI key is used only server-side; the frontend never sees it.
* Report vulnerabilities privately to the maintainer rather than opening a public issue.
