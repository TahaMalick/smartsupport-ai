# SmartSupport AI — Solution Architecture

> Smarter Support. Faster Solutions. Happier Customers.

## 1. Requirements analysis (summary)

| Area | Key requirement | Architectural consequence |
|---|---|---|
| Multi-tenancy | Organizations fully isolated; never trust a tenant id from the client | Shared database, `OrganizationId` on every tenant row, tenant resolved **only** from the signed JWT, enforced by EF Core global query filters (reads) **and** a SaveChanges interceptor (writes) |
| Identity | 4 roles, JWT + refresh rotation, email verification, invitations, sessions | ASP.NET Core Identity (`AddIdentityCore`), short-lived JWT (15 min), opaque refresh tokens stored hashed with family-based reuse detection, httpOnly cookie transport |
| AI / RAG | Grounded answers from each tenant's documents with citations, no cross-tenant leakage | Document pipeline → chunks in SQL Server, vectors in pgvector with mandatory `organization_id` filter; OpenAI behind an interface with a labelled dev mock |
| Real-time | Live chat, typing, presence, notifications | SignalR hubs, JWT via `access_token` query string, tenant-scoped groups (`org:{id}`), Redis backplane for scale-out |
| SaaS | Plans, limits, usage, billing history | `Plans` / `Subscriptions` / `BillingRecords` / `AIUsageLogs`; `IPlanLimitService` enforces limits at the use case; billing provider behind an interface (mock first) |
| Ops | Docker, Azure, CI/CD, observability | Stateless API container, Serilog structured logs with TenantId/UserId/TraceId, health checks, GitHub Actions |

## 2. System architecture

```mermaid
flowchart LR
    subgraph Clients
        SPA[React SPA<br/>Vite + TS + Tailwind + shadcn/ui]
        Portal[Customer portal &<br/>help center]
        Widget[Embeddable chat widget]
    end

    subgraph Azure["Azure (Container Apps)"]
        API[SmartSupport.API<br/>ASP.NET Core 10<br/>REST + SignalR]
        Worker[Document processing<br/>background service]
    end

    subgraph Data
        SQL[(Azure SQL / SQL Server<br/>relational + tenant data)]
        PG[(PostgreSQL + pgvector<br/>chunk embeddings)]
        Redis[(Redis<br/>cache, session deny-list,<br/>SignalR backplane, rate limits)]
        Blob[(Blob storage<br/>attachments, documents)]
    end

    OpenAI[[OpenAI API<br/>chat + embeddings]]
    Mail[[Email provider<br/>SMTP / SendGrid / ACS]]
    Pay[[Payment provider<br/>sandbox / mock]]

    SPA & Portal & Widget -- HTTPS JWT --> API
    SPA & Portal & Widget <-- WebSocket SignalR --> API
    API --> SQL
    API --> Redis
    API --> PG
    API --> Blob
    Worker --> Blob
    Worker --> SQL
    Worker --> PG
    API & Worker --> OpenAI
    API --> Mail
    API --> Pay
```

## 3. Clean Architecture layers

```mermaid
flowchart TB
    API["SmartSupport.API<br/>controllers, hubs, middleware, auth wiring"] --> APP
    API --> INFRA
    INFRA["SmartSupport.Infrastructure<br/>EF Core, Identity, JWT, email, Redis, OpenAI, pgvector"] --> APP
    APP["SmartSupport.Application<br/>use-case services, DTOs, validators, interfaces"] --> DOMAIN
    APP --> SHARED
    DOMAIN["SmartSupport.Domain<br/>entities, enums, invariants"]
    SHARED["SmartSupport.Shared<br/>ApiResponse, paging, role/claim constants"]
    TESTS["SmartSupport.Tests"] -.-> API
```

| Project | Responsibility | Depends on |
|---|---|---|
| **Domain** | Entities, enums, small invariants (`RefreshToken.Revoke`, `Invitation.IsUsable`). No EF, no ASP.NET. | Identity.Stores (base classes only) |
| **Shared** | Contracts used by every layer and mirrored in the frontend: `ApiResponse<T>`, `PagedResult<T>`, `PageQuery`, role/claim/policy names. | — |
| **Application** | One service per feature (`AuthService`, `UserService`, …), request/response records, FluentValidation validators, interfaces for everything external (`IApplicationDbContext`, `ITokenService`, `IEmailSender`, …). | Domain, Shared, EF Core abstractions |
| **Infrastructure** | `AppDbContext`, entity configurations, interceptors, migrations, seeding, Identity, JWT, Redis, email providers, (Phase 4) OpenAI + pgvector. | Application |
| **API** | Thin controllers, JWT/authorization policies, rate limiting, global exception handling, Swagger, Serilog, CORS, security headers, (Phase 6) SignalR hubs. | Application, Infrastructure |

### Design decisions

* **No generic repository.** `DbSet<T>` is already a repository and `DbContext` a unit of work. Services use `IApplicationDbContext` directly, which keeps queries expressive (projections, `ExecuteUpdate`) and testable with SQLite.
* **CQRS where it adds value.** Reads are projections straight to DTOs (`Select(...)`), writes go through services that load aggregates. A mediator library is not used (MediatR became commercial in 2025 and adds indirection without benefit at this size).
* **Mapping.** Explicit projections/`ToDto` methods instead of AutoMapper (commercial since v15, and explicit mapping is visible to the reviewer and EF-translatable).
* **Standard envelope.** Every response is `{ success, data, message, errors, traceId }`, including 401/403/404/429/500 — produced by `GlobalExceptionHandler`, JWT events, rate-limiter and `InvalidModelStateResponseFactory`.
* **Secure by default.** A fallback authorization policy requires authentication everywhere; anonymous endpoints opt out explicitly.

## 4. Multi-tenancy

```mermaid
sequenceDiagram
    participant C as Client
    participant A as API (JWT bearer)
    participant U as CurrentUserService
    participant D as AppDbContext
    participant S as SQL Server
    C->>A: GET /api/users (Authorization: Bearer ...)
    A->>A: validate signature, lifetime, session not revoked
    A->>U: claims → org_id (server-issued)
    D->>U: TenantId?
    D->>S: SELECT ... WHERE OrganizationId = @tenant  (global query filter)
    Note over D: On SaveChanges the interceptor stamps OrganizationId on inserts<br/>and throws TenantViolationException for cross-tenant writes
```

Isolation is enforced in four independent places:

1. **Token** — `org_id` is written by the server at sign-in; routes never contain an organization id (`/api/organization`, not `/api/organizations/{id}`).
2. **Read filter** — named EF Core 10 query filter `Tenant` on every `ITenantEntity`. With *no* tenant in scope those tables return **no rows**, so a forgotten check fails closed. Bypassing requires an explicit `IgnoreQueryFilters([QueryFilters.Tenant])`, used only in Super Admin and token-lookup code paths.
3. **Write guard** — `AuditableEntityInterceptor` rejects inserts for another tenant, updates/deletes of another tenant's rows (even if loaded with filters bypassed), and any change of `OrganizationId`.
4. **Defence in depth in services** — e.g. `UserService` additionally filters `u.OrganizationId == orgId`; cross-tenant ids return **404** (existence is not revealed).
5. **Vector search (Phase 4)** — every pgvector query includes `organization_id = @tenant` from the same provider; retrieval tests assert this.

## 5. Authentication & session design

```mermaid
sequenceDiagram
    participant B as Browser
    participant API
    participant DB
    B->>API: POST /api/auth/login
    API->>DB: verify password (Identity, lockout after 5 failures)
    API->>DB: INSERT RefreshToken(hash, familyId=sessionId)
    API-->>B: { accessToken (15 min, sid=familyId) } + Set-Cookie ss_refresh (httpOnly, SameSite=Strict, Path=/api/auth)
    Note over B: access token kept in memory only
    B->>API: POST /api/auth/refresh (cookie)
    API->>DB: atomic UPDATE ... SET RevokedAt WHERE Id=@id AND RevokedAt IS NULL
    API->>DB: INSERT next token (same family)
    API-->>B: new access token + rotated cookie
    B->>API: replay of an old refresh token
    API->>DB: revoke whole family
    API->>Redis: deny-list sid (access tokens die immediately)
    API-->>B: 401
```

* Refresh tokens: 64 random bytes, stored as SHA-256 only, rotated on every use, reuse ⇒ family revoked (theft detection).
* Revocation is immediate: revoked session ids go to a Redis deny-list checked in `OnTokenValidated`. Logout, password change/reset, role change, deactivation and tenant suspension all use it.
* Email verification, password reset and invitations use single-purpose tokens (Identity Data Protection tokens / hashed random tokens) delivered via `IEmailSender`.

## 6. Security controls map

| Requirement | Implementation |
|---|---|
| Password hashing | ASP.NET Core Identity PBKDF2 (v3), strong password policy in Identity **and** FluentValidation |
| JWT validation | Issuer, audience, lifetime, HMAC-SHA256 key ≥ 32 bytes (validated at startup), `ValidAlgorithms` pinned |
| Rotation / revocation | See §5 |
| Tenant authorization | See §4 |
| Input validation | FluentValidation via global action filter; model-binding errors in the same envelope |
| SQL injection | EF Core parameterized queries only; sorting via whitelisted keys (`ApplySort`) |
| XSS | JSON API with `Content-Security-Policy: default-src 'none'`; email templates HTML-encode all values; React escapes by default; no `dangerouslySetInnerHTML` for user content (Phase 5) |
| CORS | Explicit origin allow-list with credentials |
| Rate limiting | Global per-user/IP fixed window + strict `auth` policy for login/registration/recovery; per-tenant AI limits (Phase 4) |
| File uploads (Phase 3-4) | Extension + magic-number checks, size limits per plan, random storage keys, never served from the API origin |
| Audit logging | `AuditLogs` for security-relevant actions (login, failures, token reuse, role changes, suspensions) |
| Secrets | Only via environment variables / Key Vault; `appsettings.json` contains no secrets; dev values isolated in `appsettings.Development.json` |
| Prompt injection (Phase 4) | System prompt isolates retrieved text as quoted, untrusted context; tool-free model calls; answer only from context; refusal + human handoff below relevance threshold |

## 7. Backend folder structure

```
SmartSupport.slnx
├── src/
│   ├── SmartSupport.Domain/
│   │   ├── Common/            BaseEntity, IAuditable, ISoftDelete, ITenantEntity
│   │   ├── Enums/
│   │   └── Entities/          Organizations, Identity, Tickets, Conversations, Knowledge, Platform
│   ├── SmartSupport.Shared/
│   │   ├── Constants/         Roles, Policies, CustomClaims, RateLimitPolicies
│   │   └── Results/           ApiResponse, PagedResult, PageQuery
│   ├── SmartSupport.Application/
│   │   ├── Common/            Exceptions, Interfaces, Validation, Email templates, paging, plan limits
│   │   └── Features/
│   │       ├── Auth/          contracts, validators, AuthService
│   │       ├── Users/         UserService (team), ProfileService (self)
│   │       ├── Organizations/
│   │       ├── Invitations/
│   │       ├── Platform/      Super Admin
│   │       ├── Tickets/       (Phase 3)
│   │       ├── Conversations/ (Phase 3-4)
│   │       ├── Knowledge/     (Phase 4)
│   │       ├── Notifications/ (Phase 3)
│   │       ├── Analytics/     (Phase 3/5)
│   │       └── Billing/       (Phase 3)
│   ├── SmartSupport.Infrastructure/
│   │   ├── Persistence/       AppDbContext, Configurations/, Interceptors/, Migrations/, Seed/
│   │   ├── Identity/          TokenService, JwtOptions, session revocation store
│   │   ├── Email/             Development + SMTP senders
│   │   ├── Services/          AuditService
│   │   ├── AI/                (Phase 4) OpenAI client, mock provider, embeddings, chunker
│   │   └── VectorStore/       (Phase 4) pgvector repository
│   └── SmartSupport.API/
│       ├── Controllers/
│       ├── Hubs/              (Phase 6) SupportHub, NotificationHub
│       ├── Infrastructure/    exception handler, validation filter, JSON, middleware, service wiring
│       └── Services/          CurrentUserService (ICurrentUser + ITenantProvider)
└── tests/SmartSupport.Tests/
    ├── Unit/                  token service, validators, domain, tenant query filters
    └── Integration/           WebApplicationFactory + SQLite: auth flows, tenant isolation, RBAC
```

## 8. Frontend folder structure (Phase 5)

```
frontend/
├── src/
│   ├── components/
│   │   ├── ui/                 shadcn/ui primitives (button, dialog, table, toast, ...)
│   │   ├── common/             DataTable, EmptyState, ErrorState, PageHeader, ConfirmDialog, StatCard
│   │   └── charts/             Recharts wrappers
│   ├── layouts/                AuthLayout, AppLayout (sidebar + topbar), PortalLayout, PlatformLayout
│   ├── pages/                  route-level screens (login, dashboard, tickets, chat, knowledge, ...)
│   ├── features/
│   │   ├── auth/               api.ts, hooks.ts (TanStack Query), schemas.ts (Zod), components/
│   │   ├── tickets/
│   │   ├── chat/
│   │   ├── knowledge/
│   │   ├── team/
│   │   ├── analytics/
│   │   ├── notifications/
│   │   ├── billing/
│   │   ├── settings/
│   │   └── platform/
│   ├── hooks/                  useDebounce, usePagination, useSignalR, usePermissions
│   ├── services/               axios instance (single-flight refresh), signalr connection
│   ├── types/                  api.ts (ApiResponse/PagedResult mirrors), domain types
│   ├── context/                AuthProvider, ThemeProvider
│   ├── utils/                  formatters, cn(), date helpers
│   └── routes/                 router, ProtectedRoute, RoleGuard
```

Access tokens live in memory only; the refresh token is the httpOnly cookie. The axios interceptor performs a **single-flight** refresh on 401 so parallel requests never replay a rotated token (which would trip reuse detection).
