# SmartSupport AI — Development Roadmap

| Phase | Scope | Status |
|---|---|---|
| 1 | Architecture, ER design, API specification, folder structures, roadmap | ✅ Delivered (`docs/`) |
| 2 | Backend foundation: solution, EF Core + SQL Server, Identity, JWT + refresh rotation, organizations, tenant isolation, team invitations, Super Admin basics | ✅ Code delivered — **build & test run pending** (see Phase 2 report) |
| 3a | Tickets (numbering, SLA, assignment, replies, internal notes, attachments, tags, history, CSAT), notifications (in-app + email), categories/tags/SLA admin, team directory and availability, dashboard analytics, demo tickets; matching screens | ✅ Code delivered (see Phase 3a report) |
| 3b | Live chat (SignalR), live notifications, team performance, billing and usage (mock payment provider) | ✅ Code delivered (see Phase 3b report) |
| 4 | AI: OpenAI client + labelled dev mock, document upload & validation, text extraction (PDF/DOCX/TXT/MD), chunking, embeddings, pgvector store, tenant-filtered retrieval, grounded streaming answers with citations, prompt-injection defences, handoff, chat-to-ticket, token usage & limits, AI analytics jobs | ✅ Code delivered (see Phase 4 report). Background sentiment/summary jobs moved to Phase 7 |
| 5 | React frontend: design system (Tailwind + shadcn/ui), auth & onboarding, dashboard, tickets, chat, knowledge base, team, analytics, notifications, billing, settings, Super Admin, customer portal | 🟡 Started early: design system, auth, onboarding, dashboard, team, settings, profile, Super Admin and customer portal screens are built on the live APIs; module screens follow each backend phase |
| 6 | Integration: all screens on real APIs, SignalR (chat, typing, presence, ticket updates, notifications), loading/empty/error states, workflow validation | ⏳ |
| 7 | Testing & security: unit/integration expansion, tenant-isolation suite for every module, AI retrieval tests, frontend component tests (Vitest + Testing Library), Playwright E2E, performance checks | ⏳ |
| 8 | Deployment: frontend Dockerfile, full compose, CI/CD (build, test, image push), Azure Container Apps + Azure SQL + Azure Cache for Redis + Azure Database for PostgreSQL (pgvector) + Key Vault, deployment guide | ⏳ (backend Dockerfile, compose and CI already in place) |

---

## Phase 4 report (3 Dec 2026)

**Backend**
* `IAiClient` with two providers: `OpenAiClient` (REST: chat completions with streaming, embeddings, one retry on 429/5xx, errors never expose the key) and `DevelopmentMockAiClient` (labelled; lexical hashed embeddings and extractive, cited answers) selected when `OpenAI:ApiKey` is empty.
* `IVectorStore`: `PgVectorStore` (Npgsql, cosine distance, HNSW index, schema created if missing) when `ConnectionStrings:VectorDb` is set, otherwise `SqlVectorStore` (vectors on the chunk rows, in-memory cosine; development fallback). Every call takes the organization explicitly; results are re-checked against SQL Server for tenant, visibility and status.
* Knowledge base: upload (PDF/DOCX/TXT/MD, magic numbers, 10 MB, SHA-256 duplicates, plan document and storage limits), Markdown articles written in the app, edit visibility/category, re-index, delete (vectors and chunks first), categories, download, stats.
* Indexing: `TextExtractor` (PdfPig per page; DOCX XML with heading styles, DTD prohibited, size guard), `TextChunker` (~350 tokens, headings, sentence splitting, overlap), batched embeddings, background `DocumentIndexingWorker` with a channel queue and re-queue of unfinished documents at startup; failures stored on the document.
* `AssistantService` (RAG): question embedding, threshold, up to 5 sources, numbered citations, `NO_ANSWER` handling, streaming over SSE, reply suggestions for agents (public + internal documents).
* Prompt-injection defences in `PromptSafety` (sanitising, instruction-line stripping in sources, delimiters, fixed system rules, detection logging).
* Chat assistant: new chats start with the bot when enabled; it answers with citations or hands off (no answer, customer asks for a person, AI unavailable or quota used up) with an `AiHandoff` notification to online agents; customers rate answers; closing a bot chat counts as resolved by AI; `bot` inbox view.
* `AiUsageService`: every call logged (tokens, latency, success, cost estimate), monthly plan allowance enforced (429), usage summary with assistant outcomes.
* AI rate-limit policy (20 requests/min/user by default) on ask, stream, chat start, chat messages and suggestions.
* Demo knowledge for both demo tenants (one internal runbook for Acme), indexed on first start.

**Frontend**
* Knowledge base page (stats, try-the-assistant box, filters, upload with progress, Markdown article editor, edit, re-index, delete, categories; polling while indexing) and document page (passages, details, download).
* Help center (streamed cited answers, category filter, article list) and article page.
* Chat: assistant messages with citation links, development-AI label, helpful/not helpful, "looking this up" indicator, "Talk to a person"; agents get "Draft reply with AI" and a "With AI" inbox tab with "Take over from AI".
* AI insights page (tokens vs allowance, daily chart, by operation, cost estimate, assistant chats, handoff rate, helpful answers).

**Tests added:** `KnowledgeAssistantTests` (14 API tests: indexing, uploads and duplicates, permissions, grounded cited answers, unanswerable questions, internal documents never reach customers, cross-tenant isolation of documents and answers, deletion, SSE streaming, bot answers and feedback, handoff, asking for a person, reply suggestions, usage per tenant) and `KnowledgeAiUnitTests` (chunker, prompt safety, development provider, DOCX/text extraction, cost estimates).

**Verification:** frontend type-check (with library stubs) passes for all new code. The backend has not been compiled here (no .NET SDK in this environment); build and run the tests in Visual Studio before merging the `phase-4-ai` branch.

## Phase 3b report (3 Dec 2026)

**Backend**
* SignalR `SupportHub` at `/hubs/support` (JWT auth, per-user and per-tenant-staff groups, typing indicators with database access checks) and `IRealtimeNotifier`; optional Redis backplane.
* `ConversationService`: customers start chats, agents claim/assign/close, first agent reply takes the chat, closed chats are read-only, system lines for joins/closures, convert to ticket with full transcript (once), real-time push of every change, online agents notified of waiting customers.
* Notifications are now pushed live (`NotificationReceived`) in addition to the stored record and email.
* `AnalyticsService.GetTeamPerformanceAsync`: per person workload, assigned/resolved, first response, resolution, SLA %, CSAT, chats handled.
* `BillingService` + `IPaymentProvider` (`MockPaymentProvider`, labelled development mock): subscription details, usage meters, plan change with limit checks and invoice, cancel/resume, invoice history. No card data anywhere.
* Demo data: four chats per demo organization (waiting, active, closed) and three past invoices for paid plans.

**Frontend**
* Real-time provider (one SignalR connection per session, cache updates, reconnect catch-up), agent inbox (Waiting / Mine / All open / Closed, claim, assign, close, create ticket, live typing indicators, waiting count in the sidebar), customer chat page, team performance page with chart and per-person table, billing page (plan, usage meters, plan cards, cancel/resume, invoices, development-billing notice).

**Tests added:** `ChatBillingTests` (10 API tests: chat waiting/claim flow, chat privacy across customers and tenants, role restrictions, closed chats, convert to ticket once, team performance figures, subscription usage, upgrade invoice and blocked downgrade, billing admin-only and tenant-scoped, cancel/resume).

**Verification:** backend static checks, frontend esbuild bundle and stubbed type-check pass here. Phases 3a and 3b have not yet been compiled or tested on the development machine.

## Phase 3a report (2 Dec 2026)

**Backend**
* `TicketService`: per-tenant sequential numbers (atomic counter row), SLA due dates from the organization's policies, derived SLA state (on track / at risk / breached / met) and `nextDueAt`, staff vs customer visibility, internal notes, replies with status transitions, first-response tracking, assignment to active staff only, tags, archive, admin-only soft delete, CSAT feedback, change history, monthly ticket limit per plan, optional auto-assignment (online agent with the lowest load).
* Attachments: `IFileStorage` (local disk now, Azure Blob later), extension allow-list, 10 MB / 5 files, magic-number content check, sanitized names, random storage keys, authorized downloads.
* `NotificationService` (in-app rows + email), `TaxonomyService` (categories, tags, SLA targets), `TeamDirectoryService` (agents, customers, availability), `AnalyticsService` (dashboard KPIs, volume, status mix, agent performance).
* Controllers: tickets (multipart create/reply), taxonomy, team directory, notifications, analytics.
* Demo data: 28 Acme and 14 Globex tickets over two weeks with replies, notes, tags, SLA outcomes and ratings (also back-filled into databases seeded earlier).

**Frontend**
* Tickets list (views: active, mine, unassigned, SLA breached, all; filters; sort; paging), ticket detail (thread, reply/internal-note composer with attachments, properties panel, tags, history, archive/delete, customer close and rating), new ticket (customer picker for staff), notifications bell and page, availability switch, settings tabs for categories/tags and SLA targets, dashboard with real KPIs and charts, customer home with their requests.

**Tests added:** `TicketWorkflowTests` (12 API tests: numbering, per-tenant numbering, customer-only visibility, cross-tenant read/write/assign blocked, internal notes, first response + notifications + reopen, staff on-behalf creation, attachment upload/download and rejection, internal-note attachments hidden, resolution/feedback/history rules, admin-only delete, analytics) and `TicketRulesTests` (SLA states, upload validation, file-name sanitizing).

**Verification:** backend static checks and the frontend esbuild bundle and stubbed type-check pass here; `dotnet build`, `dotnet test` and `npm run build` must be re-run on the development machine.

## Update — Visual Studio readiness and first UI (2 Dec 2026)

* **Visual Studio:** classic `SmartSupport.sln` added alongside `SmartSupport.slnx`; Development uses SQL Server **LocalDB** and an in-memory cache, so F5 works without Docker or Redis; `http` (5080) and `https` (7080) launch profiles.
* **Backend:** `GET /api/organization/overview` (live dashboard figures and recent activity, staff only, tenant-scoped, with an isolation test); the strict auth rate limit now applies only to credential endpoints (refresh/logout use the global limit).
* **Frontend (`frontend/`):** Vite + React 19 + TypeScript, Tailwind v4 tokens, accessible UI kit, Axios client with in-memory access token and single-flight cross-tab refresh, auth context, role-based routing, and the screens listed in the README.
* **Verification done here:** the whole frontend bundles with esbuild (all internal imports resolve, no syntax errors); every name imported from third-party packages was checked against their public exports; our own modules type-check against real `zod`/`axios` types with the remaining libraries stubbed. A full `npm run build` with real React types and `dotnet build/test` still need to run on a machine with package access.

## Phase 2 report

### What was built

**Solution & cross-cutting**
* .NET 10 Clean Architecture solution (`SmartSupport.slnx`) with central package management, nullable reference types, and no commercial-licence dependencies (no AutoMapper / MediatR / FluentAssertions).
* Standard `ApiResponse` envelope for every outcome, global exception handler, FluentValidation via a global action filter, model-binding errors in the same shape, UTC JSON dates, string enums.
* Serilog structured logging enriched with `UserId`, `TenantId`, `TraceId`; `X-Trace-Id` response header; request logging.
* Swagger/OpenAPI with JWT auth and XML comments.
* Rate limiting: global per user/IP, strict `auth` policy on authentication endpoints, 429 envelope with `Retry-After`.
* Security headers, CORS allow-list with credentials, forwarded headers, secure-by-default fallback authorization policy, `/health`.

**Database**
* All entities from the brief — 28 entity classes including the additions `SlaPolicies`, `Invitations`, `TicketCounters`, `DocumentCategories` — mapped with explicit configurations, indexes, max lengths, check constraint, and opt-in cascades (no multiple cascade paths).
* Named EF Core 10 query filters `Tenant` and `SoftDelete`; tenant tables return nothing without a tenant (fail closed).
* `AuditableEntityInterceptor`: timestamps, tenant stamping, cross-tenant write rejection, immutable `OrganizationId`, soft delete.
* Seeding: roles, 4 plans, Super Admin, two demo tenants (Acme Cloud on Professional, Globex Retail on Starter) with admins, agents, customers, categories, tags, SLA policies, document categories, agent availability.
* pgvector init script and compose service (used in Phase 4).

**Identity & auth**
* Organization registration (tenant + settings + Free subscription + SLA defaults + counter, transactional), customer self-registration per portal, login with lockout, logout.
* Access tokens (15 min, `sub`, `email`, `name`, `role`, `org_id`, `sid`), opaque refresh tokens (SHA-256 at rest, httpOnly SameSite=Strict cookie, rotation with atomic compare-and-set, reuse detection → session revoked).
* Immediate revocation via Redis/memory deny-list checked on every request (logout, password change/reset, role change, deactivation, tenant suspension).
* Email verification, resend, forgot/reset password (no account enumeration), `IEmailSender` with Development (console) and SMTP providers.
* Session management: list sessions, revoke one, revoke all others.

**Organizations, team, platform**
* Current organization read/update, onboarding completion, settings read (staff) / update (admin), public portal branding endpoint, public plans.
* Team: paged/sortable/filterable user list, details, role change (with seat limits and forced re-login), activate/deactivate (no self-lockout).
* Invitations: create (seat limit by plan), list, resend (token rotation), revoke, anonymous preview and acceptance.
* Super Admin: platform stats, tenant list with plan and counts, tenant details, suspend/activate.

### Files

```
SmartSupport.slnx, global.json, Directory.Build.props, Directory.Packages.props, .editorconfig, .gitignore, .env.example,
docker-compose.yml, .github/workflows/ci.yml, scripts/{add-migration.sh, add-migration.ps1, vectordb-init.sql}
docs/{ARCHITECTURE.md, DATABASE.md, API.md, ROADMAP.md}, README.md
src/SmartSupport.Shared/      Results/{ApiResponse,PagedResult}.cs, Constants/Roles.cs
src/SmartSupport.Domain/      Common/BaseEntity.cs, Enums/Enums.cs, Entities/{Organizations,Identity,Tickets,Conversations,Knowledge,Platform}.cs
src/SmartSupport.Application/ DependencyInjection.cs, Common/{AppOptions,QueryableExtensions,PlanLimitService}.cs,
                              Common/{Exceptions,Interfaces,Identity,Email,Validation}/*,
                              Features/{Auth,Users,Organizations,Invitations,Platform}/*
src/SmartSupport.Infrastructure/ DependencyInjection.cs, Persistence/{AppDbContext,DesignTimeDbContextFactory}.cs,
                              Persistence/Configurations/* (4 files), Persistence/Interceptors/AuditableEntityInterceptor.cs,
                              Persistence/Seed/{DatabaseInitializer,DemoDataSeeder}.cs, Identity/*, Email/EmailSenders.cs, Services/AuditService.cs
src/SmartSupport.API/         Program.cs, Dockerfile, appsettings*.json, Properties/launchSettings.json,
                              Controllers/{ApiControllerBase,Auth,Profile,Organization(+Public),TeamControllers,Platform}.cs,
                              Infrastructure/{ApiServiceExtensions,GlobalExceptionHandler,ValidationFilter,UtcDateTimeJsonConverter,Middleware}.cs,
                              Services/CurrentUserService.cs
tests/SmartSupport.Tests/     Infrastructure/{SmartSupportApiFactory,ApiTestHelpers}.cs,
                              Unit/{TokenServiceTests,ValidatorAndDomainTests,TenantQueryFilterTests}.cs,
                              Integration/{AuthFlowTests,TenantIsolationApiTests}.cs
```

### Tests written (56 test cases)

| Suite | Cases | Covers |
|---|---|---|
| `TokenServiceTests` | 5 | claims (tenant, session, roles), Super Admin has no tenant claim, expiry, wrong key, opaque token entropy/hashing |
| `ValidatorTests` / `DomainTests` | 19 | password policy, slug rules + reserved words, invitation roles, refresh-token and invitation lifecycle, paging clamps |
| `TenantQueryFilterTests` (SQLite) | 9 | read isolation, id lookup across tenants, fail-closed without tenant, tenant stamping, cross-tenant insert/update/move/user-update rejected, soft delete |
| `AuthFlowTests` (API) | 13 | registration, duplicate slug, validation envelope, login, 401 envelope, refresh rotation + reuse detection, logout, sessions, forgot/reset, unknown email, email verification, tampered token, customer signup |
| `TenantIsolationApiTests` (API) | 10 | cross-tenant user list/read/update/deactivate, invitations invisible and immutable across tenants, org endpoint bound to token, customer & agent RBAC, plan seat limit, Super Admin only platform, suspension, role change revokes sessions |

### Verification status — please read

* The build workspace used for this phase had **no .NET SDK and no package-registry access**, so the solution has **not yet been compiled and the tests have not been run**. Static checks were performed (brace balance, namespace references, interface/implementation coverage, every entity has a DbSet and configuration), and the code was reviewed by hand against the .NET 10 / EF Core 10 APIs.
* Per rule 15, Phase 2 is therefore **code-complete but not verified**. First step on a machine with the .NET 10 SDK:
  ```bash
  dotnet build SmartSupport.slnx
  dotnet test SmartSupport.slnx
  scripts/add-migration.sh InitialCreate
  ```
  Any compile or test failures will be fixed before Phase 3 starts.

### Known issues / decisions to confirm

1. **Migrations not generated yet** (needs `dotnet ef`). Development/docker fall back to `EnsureCreated`; production refuses to start without migrations.
2. **Emails are unique platform-wide.** A person who is a customer of two organizations needs two emails. The alternative (per-tenant uniqueness) requires tenant-aware login (slug + email). Current choice keeps login simple; can be revisited.
3. **API-version assumptions to confirm at first build:** EF Core 10 named query filters (`HasQueryFilter(name, …)`, `IgnoreQueryFilters([…])`), `ForwardedHeadersOptions.KnownIPNetworks` (.NET 10), Swashbuckle 9.0.6 with .NET 10. If the Swashbuckle combination misbehaves, switch to Swashbuckle 10.x (OpenAPI 2.x namespaces) or the built-in `Microsoft.AspNetCore.OpenApi` + Scalar.
4. Refresh rotation is strict: two browser tabs refreshing with the same token at the same instant will sign the user out. The Phase 5 axios client uses a single-flight refresh (and a cross-tab lock) to avoid this.
5. Organization deletion (GDPR tenant purge) is not implemented yet; suspension is.
