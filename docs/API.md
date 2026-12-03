# SmartSupport AI — API Specification

Base URL: `/api`. Interactive docs: `/swagger` (Development, or `Swagger__Enabled=true`).

**Conventions**

* Envelope for every response: `{ "success": bool, "data": T?, "message": string?, "errors": { field: string[] }?, "traceId": string? }`.
* Lists: `?page=1&pageSize=20&search=&sortBy=&sortDirection=asc|desc` → `data: { items, page, pageSize, totalCount, totalPages, hasNextPage, hasPreviousPage }`. `pageSize` max 100; `sortBy` values are whitelisted per endpoint.
* Auth: `Authorization: Bearer <accessToken>`. Refresh token: httpOnly cookie `ss_refresh` (path `/api/auth`) or `X-Refresh-Token` header for non-browser clients.
* Enums are strings (`"Open"`, `"High"`). Timestamps are ISO-8601 UTC with `Z`.
* Status codes: 200, 400 (validation, field errors), 401, 403, 404 (also for other tenants' resources), 409, 429, 500.
* Roles: **SA** Super Admin · **BA** Business Admin · **AG** Support Agent · **CU** Customer · **Anon** anonymous.

Legend: ✅ implemented (Phase 2) · ⏳ planned (phase number)

## Auth — `/api/auth` (rate limited: 10/min/IP)

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| POST | `/register-organization` | Anon | `{organizationName, organizationSlug, firstName, lastName, email, password}` → creates tenant (Free plan, default settings and SLAs) + Business Admin; returns `AuthResponse` + refresh cookie; sends verification email | ✅ |
| POST | `/register-customer` | Anon | `{organizationSlug, firstName, lastName, email, password}` → Customer of that portal | ✅ |
| POST | `/login` | Anon | `{email, password}` → `AuthResponse`; lockout after 5 failures for 15 min | ✅ |
| POST | `/refresh` | Anon (cookie) | rotates refresh token; replay of a rotated token revokes the session | ✅ |
| POST | `/logout` | Anon/any | revokes the session, clears cookie, deny-lists the access token | ✅ |
| POST | `/forgot-password` | Anon | `{email}`; always 200 (no account enumeration) | ✅ |
| POST | `/reset-password` | Anon | `{email, token, newPassword}`; revokes all sessions | ✅ |
| POST | `/confirm-email` | Anon | `{userId, token}` | ✅ |
| GET | `/invitations/{token}` | Anon | preview `{organizationName, email, role, expiresAt}` | ✅ |
| POST | `/accept-invitation` | Anon | `{token, firstName, lastName, password}` → account in inviting org + `AuthResponse` | ✅ |

`AuthResponse = { accessToken, accessTokenExpiresAt, user: { id, email, firstName, lastName, fullName, avatarUrl, jobTitle, timeZone, emailConfirmed, roles[], organizationId, organizationName, organizationSlug, onboardingCompleted } }`

## Profile — `/api/profile` (any signed-in user)

| Method | Route | Description | Status |
|---|---|---|---|
| GET | `/` | current user | ✅ |
| PUT | `/` | `{firstName, lastName, jobTitle?, timeZone?, avatarUrl?}` | ✅ |
| POST | `/change-password` | `{currentPassword, newPassword}`; signs out other sessions | ✅ |
| GET | `/sessions` | active sessions `{id, ipAddress, userAgent, createdAt, lastUsedAt, expiresAt, isCurrent}` | ✅ |
| DELETE | `/sessions/{id}` | sign out one session | ✅ |
| POST | `/sessions/revoke-others` | sign out everywhere else | ✅ |
| POST | `/resend-verification` | re-send the email verification link | ✅ |
| POST | `/avatar` | multipart image upload | ⏳ 3 |

## Organization — `/api/organization` (caller's tenant; no id in route)

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| GET | `/` | BA AG CU | organization + subscription summary | ✅ |
| PUT | `/` | BA | name, website, logoUrl, industry, companySize | ✅ |
| POST | `/onboarding` | BA | industry, size, website, support email, time zone, assistant name; marks onboarding complete | ✅ |
| GET | `/settings` | BA AG | | ✅ |
| PUT | `/settings` | BA | branding, ticket prefix, AI settings, help-center / signup toggles | ✅ |

## Public — `/api/public` (anonymous)

| Method | Route | Description | Status |
|---|---|---|---|
| GET | `/organizations/{slug}` | portal branding + feature flags | ✅ |
| GET | `/plans` | active plans with limits | ✅ |
| GET | `/organizations/{slug}/articles?search=` | help-center search (public docs only) | ⏳ 4 |
| GET | `/organizations/{slug}/articles/{id}` | article | ⏳ 4 |

## Team — `/api/users`, `/api/invitations` (BA)

| Method | Route | Description | Status |
|---|---|---|---|
| GET | `/users?role=&isActive=&search=&sortBy=name\|email\|createdAt\|lastLoginAt` | paged members | ✅ |
| GET | `/users/{id}` | member | ✅ |
| PUT | `/users/{id}/role` | `{role}` (BusinessAdmin, SupportAgent, Customer); seat limit checked; sessions revoked | ✅ |
| POST | `/users/{id}/deactivate` · `/activate` | | ✅ |
| POST | `/invitations` | `{email, role}` (staff roles); plan seat limit enforced | ✅ |
| GET | `/invitations?status=` | paged | ✅ |
| POST | `/invitations/{id}/resend` | rotates token | ✅ |
| DELETE | `/invitations/{id}` | revoke | ✅ |

## Platform — `/api/platform` (SA)

| Method | Route | Description | Status |
|---|---|---|---|
| GET | `/stats` | orgs, users, tickets, conversations, AI tokens this month | ✅ |
| GET | `/organizations?status=&search=` | paged tenants with plan + counts | ✅ |
| GET | `/organizations/{id}` | | ✅ |
| PUT | `/organizations/{id}/status` | `{status: Active\|Suspended, reason}`; suspension signs out all users | ✅ |
| PUT | `/organizations/{id}/subscription` | change plan / status | ⏳ 3 |
| GET/PUT | `/plans` | manage plans | ⏳ 3 |

## Tickets — `/api/tickets` (BA, AG; CU own tickets only)

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| GET | `/` | all | filters: `view=active`, `status`, `priority`, `categoryId`, `tagId`, `mine`, `unassigned`, `assignedAgentId`, `customerId`, `slaBreached`, `includeArchived`, `search` (subject, number, customer); sort: `updatedAt` (default), `createdAt`, `priority`, `number`, `due`. Customers only ever get their own tickets | ✅ |
| POST | `/` | all | **multipart/form-data**: `subject`, `description`, `priority`, `categoryId`, `customerId` (staff only, required for staff), `tagIds[]` (staff), `files[]` (max 5 × 10 MB, allow-listed types, content checked). Allocates the per-tenant number, applies SLA targets, enforces the plan's monthly ticket limit, auto-assigns when enabled, notifies | ✅ |
| GET | `/{id}` | all (CU own) | ticket, description, messages (internal notes hidden from customers), attachments, feedback | ✅ |
| PUT | `/{id}` | BA AG | `{subject, priority, status, categoryId}`; priority change recomputes open SLA clocks; history + notifications | ✅ |
| POST | `/{id}/assign` | BA AG | `{agentId}` (null = unassign); assignee must be active staff of the same tenant | ✅ |
| POST | `/{id}/messages` | all | **multipart**: `body`, `isInternalNote` (staff only), `files[]`. Staff reply records first response, assigns if unassigned, Open → In progress; customer reply on Pending/Resolved → Open | ✅ |
| PUT | `/{id}/tags` | BA AG | `{tagIds}` | ✅ |
| POST | `/{id}/close` | all (CU own) | close | ✅ |
| POST | `/{id}/archive` · `/{id}/unarchive` | BA AG | | ✅ |
| DELETE | `/{id}` | BA | soft delete, audited | ✅ |
| POST | `/{id}/feedback` | CU own | `{rating 1-5, comment}` once Resolved/Closed | ✅ |
| GET | `/{id}/history` | BA AG | change log | ✅ |
| GET | `/{id}/attachments/{attachmentId}` | participants | download (always as attachment; internal-note files hidden from customers) | ✅ |

## Categories, tags, SLA — `/api/organization`

| Method | Route | Access | Status |
|---|---|---|---|
| GET | `/categories` | everyone in the tenant | ✅ |
| POST · PUT `/{id}` · DELETE `/{id}` | `/categories` | BA (soft delete) | ✅ |
| GET | `/tags` | BA AG | ✅ |
| POST · PUT `/{id}` · DELETE `/{id}` | `/tags` | BA | ✅ |
| GET · PUT | `/sla-policies` | GET BA AG, PUT BA: `{policies:[{priority, firstResponseMinutes, resolutionMinutes}]}` | ✅ |

## Team directory — `/api/team` (BA, AG)

`GET /agents` (assignable staff with availability and active load) ✅ · `GET /customers?search=` (paged) ✅ · `PUT /availability/me` `{status: Online|Away|Busy|Offline}` ✅ · `GET /performance` ⏳ 3b (per-agent figures are already in `/api/analytics/dashboard`).

## Notifications — `/api/notifications` (signed-in user)

`GET /?unreadOnly=` (paged) ✅ · `GET /unread-count` ✅ · `POST /{id}/read` ✅ · `POST /read-all` ✅. Created for: new ticket, assignment, customer/agent reply, internal note (assignee), status change; emailed through `IEmailSender` where useful. Real-time push on `/hubs/notifications` ⏳ Phase 6.

## Analytics — `/api/analytics` (BA, AG)

`GET /team?days=30` ✅ per-agent workload, resolved, first response, resolution, SLA %, CSAT, chats handled. `GET /dashboard?days=14` ✅: totals by status, open/pending/resolved, average first response and resolution (30 days), CSAT average and count, SLA compliance %, AI resolution rate (from conversations), daily created vs resolved volume, per-agent performance. `GET /ai/insights` ⏳ Phase 4.

## Conversations (live chat) — `/api/conversations`

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| GET | `/?view=open\|waiting\|mine\|closed\|all&search=` | BA AG (CU: own) | inbox with last message preview, assignee, linked ticket | ✅ |
| GET | `/{id}` | BA AG, CU own | conversation + messages | ✅ |
| POST | `/` | CU | `{message, title?}` start a chat (status WaitingForAgent; Bot once the AI assistant ships); notifies online agents | ✅ |
| POST | `/{id}/messages` | BA AG, CU own | `{content}`; the first agent reply claims the chat; closed chats reject messages | ✅ |
| POST | `/{id}/claim` | BA AG | take the conversation | ✅ |
| POST | `/{id}/assign` | BA AG | `{agentId}` (null = back to the queue); same-tenant staff only | ✅ |
| POST | `/{id}/close` | BA AG, CU own | | ✅ |
| POST | `/{id}/convert-to-ticket` | BA AG | `{subject?, priority?, categoryId?}` creates a ticket for the customer with the transcript (once) | ✅ |
| POST | `/{id}/messages/{messageId}/feedback` | CU | rate an AI answer | ⏳ 4 |
| POST | `/{id}/handoff` | CU | ask the AI assistant for a person | ⏳ 4 |

## Billing — `/api/billing` (BA)

| Method | Route | Description | Status |
|---|---|---|---|
| GET | `/subscription` | plan, status, period, cancel flag, provider name, usage meters (seats, tickets this month, AI tokens, documents, storage) | ✅ |
| POST | `/change-plan` | `{planId}`; refused when current usage exceeds the new plan; records a paid invoice for paid plans | ✅ |
| POST | `/cancel` · `/resume` | cancel at period end / undo | ✅ |
| GET | `/invoices` | paged invoice history | ✅ |
| POST | `/webhooks/{provider}` | provider webhooks (real provider) | ⏳ 8 |

Payments go through `IPaymentProvider`; the default `MockPaymentProvider` is a clearly labelled development mock (no card data, no charges).

## Knowledge base — `/api/knowledge` ⏳ Phase 4

| Method | Route | Access | Description |
|---|---|---|---|
| POST | `/documents` | BA | multipart upload (PDF, DOCX, TXT, MD), validated type/size/plan limit; queued for processing |
| GET | `/documents?status=&categoryId=&search=` | BA AG | |
| GET/PUT/DELETE | `/documents/{id}` | BA | metadata, visibility, category; delete removes vectors |
| POST | `/documents/{id}/reindex` | BA | |
| GET | `/documents/{id}/chunks` | BA | inspect indexing |
| GET | `/search?q=` | BA AG | semantic search within tenant |
| CRUD | `/categories` | BA | |

## Real-time — SignalR hub `/hubs/support` ✅

Authenticated with the same JWT (sent as `access_token` for WebSockets); tenant members only. On connect a client joins `user:{id}` and, for staff, `org:{id}:staff`.

| Client → server | Description |
|---|---|
| `JoinConversation(conversationId)` / `LeaveConversation(id)` | subscribe to typing indicators (access re-checked against the database) |
| `Typing(conversationId, isTyping)` | broadcast to the other participants |

| Server → client | Audience | Payload |
|---|---|---|
| `ConversationMessage` | org staff + the conversation's customer | `ChatMessageDto` |
| `ConversationUpdated` | org staff + the conversation's customer | `ConversationSummaryDto` |
| `Typing` | conversation group (others) | `{conversationId, userId, name, isStaff, isTyping}` |
| `NotificationReceived` | the recipient | `NotificationDto` |

A Redis backplane is enabled automatically when `ConnectionStrings:Redis` is set (multi-instance deployments).

## Health

`GET /health` (Anon) — database connectivity.
