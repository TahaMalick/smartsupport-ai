# SmartSupport AI — API Specification

Base URL: `/api`. Interactive docs: `/swagger` (Development, or `Swagger__Enabled=true`).

**Conventions**

* Envelope for every response: `{ "success": bool, "data": T?, "message": string?, "errors": { field: string[] }?, "traceId": string? }`.
* Lists: `?page=1&pageSize=20&search=&sortBy=&sortDirection=asc|desc` → `data: { items, page, pageSize, totalCount, totalPages, hasNextPage, hasPreviousPage }`. `pageSize` max 100; `sortBy` values are whitelisted per endpoint.
* Auth: `Authorization: Bearer <accessToken>`. Refresh token: httpOnly cookie `ss_refresh` (path `/api/auth`) or `X-Refresh-Token` header for non-browser clients.
* Enums are strings (`"Open"`, `"High"`). Timestamps are ISO-8601 UTC with `Z`.
* Status codes: 200, 400 (validation, field errors), 401, 403, 404 (also for other tenants' resources), 409, 429, 500.
* Roles: **SA** Super Admin · **BA** Business Admin · **AG** Support Agent · **CU** Customer · **Anon** anonymous.

Legend: ✅ implemented · ⏳ planned (phase number)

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
| GET | `/organizations/{slug}/articles?search=` | anonymous help-center search (signed-in help center is `/api/help-center`) | ⏳ 6 |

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

`GET /team?days=30` ✅ per-agent workload, resolved, first response, resolution, SLA %, CSAT, chats handled. `GET /dashboard?days=14` ✅: totals by status, open/pending/resolved, average first response and resolution (30 days), CSAT average and count, SLA compliance %, AI resolution rate (from conversations), daily created vs resolved volume, per-agent performance. AI usage and assistant outcomes: `GET /api/ai/usage` (below).

## Conversations (live chat) — `/api/conversations`

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| GET | `/?view=open\|waiting\|mine\|bot\|closed\|all&search=` | BA AG (CU: own) | inbox; `open` = waiting + with an agent, `bot` = chats the AI assistant is handling | ✅ |
| GET | `/{id}` | BA AG, CU own | conversation + messages | ✅ |
| POST | `/` | CU | `{message, title?}` start a chat. With the AI assistant enabled the chat starts with the bot (status `Bot`), which answers from public knowledge with citations; otherwise (or when the customer asks for a person) it waits for an agent and online agents are notified. AI rate limit. | ✅ |
| POST | `/{id}/messages` | BA AG, CU own | `{content}`; in `Bot` chats the assistant replies (pushed over SignalR) or hands off when it can't answer; the first agent reply claims the chat; closed chats reject messages | ✅ |
| POST | `/{id}/claim` | BA AG | take the conversation | ✅ |
| POST | `/{id}/assign` | BA AG | `{agentId}` (null = back to the queue); same-tenant staff only | ✅ |
| POST | `/{id}/close` | BA AG, CU own | | ✅ |
| POST | `/{id}/convert-to-ticket` | BA AG | `{subject?, priority?, categoryId?}` creates a ticket for the customer with the transcript (once) | ✅ |
| POST | `/{id}/messages/{messageId}/feedback` | CU own | `{helpful}` rate an assistant answer | ✅ |
| POST | `/{id}/handoff` | BA AG, CU own | `{reason?}` move a `Bot` chat to the human queue | ✅ |
| POST | `/{id}/suggest-reply` | BA AG | AI-drafted reply grounded on public and internal documents, with citations | ✅ |

Chat messages from the assistant carry `citations` (`number, documentId, chunkId, title, heading, pageNumber, excerpt, score`), `model` and the customer's `feedback`.

## Billing — `/api/billing` (BA)

| Method | Route | Description | Status |
|---|---|---|---|
| GET | `/subscription` | plan, status, period, cancel flag, provider name, usage meters (seats, tickets this month, AI tokens, documents, storage) | ✅ |
| POST | `/change-plan` | `{planId}`; refused when current usage exceeds the new plan; records a paid invoice for paid plans | ✅ |
| POST | `/cancel` · `/resume` | cancel at period end / undo | ✅ |
| GET | `/invoices` | paged invoice history | ✅ |
| POST | `/webhooks/{provider}` | provider webhooks (real provider) | ⏳ 8 |

Payments go through `IPaymentProvider`; the default `MockPaymentProvider` is a clearly labelled development mock (no card data, no charges).

## Knowledge base — `/api/knowledge` (BA AG read, BA write) ✅

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| GET | `/documents?status=&visibility=&categoryId=&search=&sortBy=createdAt\|title\|size` | BA AG | paged documents with status, chunk count, uploader | ✅ |
| GET | `/stats` | BA AG | totals by status, chunks, storage and plan limits | ✅ |
| GET | `/documents/{id}` | BA AG | document + first 50 chunks (what the assistant reads) | ✅ |
| GET | `/documents/{id}/file` | BA AG | original file | ✅ |
| POST | `/documents` | BA | multipart `file, title?, visibility (Public\|Internal), categoryId?`; PDF, DOCX, TXT, MD up to 10 MB; magic-number check, duplicate detection (SHA-256), plan document and storage limits; indexed in the background | ✅ |
| POST | `/articles` | BA | `{title, content (Markdown), visibility, categoryId?}` article written in the app | ✅ |
| PUT | `/documents/{id}` | BA | `{title, visibility, categoryId?}`; visibility changes apply to vectors immediately | ✅ |
| POST | `/documents/{id}/reindex` | BA | | ✅ |
| DELETE | `/documents/{id}` | BA | removes vectors and chunks first, then soft-deletes the document and its file | ✅ |
| GET · POST · DELETE | `/categories`, `/categories/{id}` | BA AG read, BA write | | ✅ |

Indexing pipeline: text extraction (PdfPig per page, DOCX paragraphs with heading styles, UTF-8 text/Markdown) → chunking (~350 tokens, Markdown headings start new chunks, 50-token overlap) → embeddings (batches of 64) → vector store. Failures are stored on the document (`processingError`).

## Help center — `/api/help-center` (any tenant member) ✅

`GET /articles?search=&categoryId=` (indexed public documents, with snippet) · `GET /articles/{id}` (sections rebuilt from chunks) · `GET /categories`. Internal documents and other tenants' documents return 404.

## AI assistant — `/api/ai` (any tenant member) ✅

| Method | Route | Access | Description | Status |
|---|---|---|---|---|
| GET | `/status` | all | provider (OpenAI or development mock), models, vector store, assistant name and greeting | ✅ |
| POST | `/ask` | all | `{question}` → `{answer, answered, citations[], model, isDevelopmentMock, notAnsweredReason, promptTokens, completionTokens}`. Customers search public documents only; staff also internal ones. AI rate limit (20/min/user). | ✅ |
| POST | `/ask/stream` | all | same, as server-sent events: `sources`, `delta`…, `done` (or `error`). Errors before streaming use the JSON envelope. | ✅ |
| GET | `/usage` | BA | this month: tokens vs plan allowance, cost estimate, by operation, daily series, failed calls, assistant chats, resolved by AI, handoff rate, helpful/unhelpful ratings, indexed documents | ✅ |

Answering: the question is embedded, the tenant's vectors are searched (filter on `organization_id`, plus visibility), matches below the relevance threshold are dropped (`AiMinRelevanceScore`, default 0.35), chunks are re-loaded from SQL Server with tenant, visibility and status checks, and the model is told to answer only from the numbered sources and cite them, or reply `NO_ANSWER`. With no relevant source no model call is made. Prompt-injection defences: user text is sanitised and only sent in the user turn, instruction-like lines are stripped from sources, sources are delimited as untrusted data, and the system prompt forbids following embedded instructions. Every call is logged in `AIUsageLogs`; when the monthly allowance is used up the API returns 429 and chats hand off to people.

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
