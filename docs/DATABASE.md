# SmartSupport AI — Database Design

* **Engine:** SQL Server 2022 / Azure SQL for relational data; PostgreSQL 17 + pgvector for embeddings.
* **Keys:** `uniqueidentifier` primary keys generated in the app (`Guid.CreateVersion7()`, time-ordered).
* **Tenancy:** every tenant-owned table has `OrganizationId` (FK → `Organizations`, `ON DELETE NO ACTION`) and is covered by a composite index starting with `OrganizationId`.
* **Timestamps:** `CreatedAt` / `UpdatedAt` (UTC, `datetime2`) set by the SaveChanges interceptor.
* **Soft delete:** `IsDeleted` + `DeletedAt` on Organizations, Users, Tickets, TicketCategories, KnowledgeDocuments; hidden by a named global query filter.
* **Enums** are stored as `nvarchar(32)` strings (readable, reorder-safe).
* **Cascades** are opt-in per aggregate only (ticket → messages/attachments/history/tags, conversation → messages, document → chunks, user → refresh tokens/notifications); everything else is `NO ACTION`, which also avoids SQL Server's multiple-cascade-path errors.

## ER diagram

```mermaid
erDiagram
    Organizations ||--|| OrganizationSettings : has
    Organizations ||--|| Subscriptions : "current plan"
    Organizations ||--|| TicketCounters : numbers
    Organizations ||--o{ SlaPolicies : defines
    Organizations ||--o{ Users : employs
    Organizations ||--o{ Invitations : sends
    Organizations ||--o{ BillingRecords : billed
    Plans ||--o{ Subscriptions : "subscribed to"
    Subscriptions ||--o{ BillingRecords : invoices

    Users ||--o{ UserRoles : has
    Roles ||--o{ UserRoles : grants
    Users ||--o{ RefreshTokens : sessions
    Users ||--o| AgentAvailability : presence
    Users ||--o{ Notifications : receives

    Organizations ||--o{ Tickets : owns
    Users ||--o{ Tickets : "customer of"
    Users |o--o{ Tickets : "assigned to"
    TicketCategories |o--o{ Tickets : categorizes
    Tickets ||--o{ TicketMessages : thread
    Tickets ||--o{ TicketAttachments : files
    TicketMessages |o--o{ TicketAttachments : "attached to"
    Tickets ||--o{ TicketHistory : audit
    Tickets ||--o{ TicketTags : tagged
    Tags ||--o{ TicketTags : labels
    Conversations |o--o{ Tickets : "escalated to"

    Organizations ||--o{ Conversations : owns
    Users |o--o{ Conversations : "customer / agent"
    Conversations ||--o{ ChatMessages : messages

    Organizations ||--o{ KnowledgeDocuments : owns
    DocumentCategories |o--o{ KnowledgeDocuments : groups
    KnowledgeDocuments ||--o{ DocumentChunks : "split into"
    DocumentChunks ||--|| chunk_embeddings : "vector (pgvector)"

    Tickets |o--o{ CustomerFeedback : rated
    Conversations |o--o{ CustomerFeedback : rated
    Organizations ||--o{ AIUsageLogs : consumes
    Organizations |o--o{ AuditLogs : "security trail"

    Organizations {
        uuid Id PK
        string Name
        string Slug UK
        string Status
        datetime OnboardingCompletedAt
        bool IsDeleted
    }
    OrganizationSettings {
        uuid Id PK
        uuid OrganizationId FK,UK
        string TimeZone
        string TicketPrefix
        bool AiChatbotEnabled
        float AiMinRelevanceScore
    }
    Plans {
        uuid Id PK
        string Tier UK
        decimal MonthlyPrice
        int MaxAgents
        int MaxTicketsPerMonth
        bigint MaxAiTokensPerMonth
    }
    Subscriptions {
        uuid Id PK
        uuid OrganizationId FK,UK
        uuid PlanId FK
        string Status
        datetime CurrentPeriodEnd
        string ExternalSubscriptionId
    }
    BillingRecords {
        uuid Id PK
        uuid OrganizationId FK
        uuid SubscriptionId FK
        string InvoiceNumber UK
        decimal Amount
        string Status
    }
    Users {
        uuid Id PK
        uuid OrganizationId FK "null = Super Admin"
        string NormalizedEmail UK
        string PasswordHash
        string FirstName
        bool IsActive
        bool IsDeleted
    }
    Roles {
        uuid Id PK
        string Name UK
    }
    UserRoles {
        uuid UserId PK,FK
        uuid RoleId PK,FK
    }
    RefreshTokens {
        uuid Id PK
        uuid UserId FK
        string TokenHash UK "SHA-256"
        uuid FamilyId "session id"
        datetime ExpiresAt
        datetime RevokedAt
        string ReplacedByTokenHash
    }
    Invitations {
        uuid Id PK
        uuid OrganizationId FK
        string Email
        string Role
        string TokenHash UK
        string Status
        datetime ExpiresAt
    }
    Tickets {
        uuid Id PK
        uuid OrganizationId FK
        int Number "UK with OrganizationId"
        string Subject
        string Status
        string Priority
        uuid CustomerId FK
        uuid AssignedAgentId FK
        uuid CategoryId FK
        uuid SourceConversationId FK
        datetime FirstResponseDueAt
        datetime ResolutionDueAt
        bool SlaBreached
    }
    TicketMessages {
        uuid Id PK
        uuid TicketId FK
        uuid AuthorId FK
        string AuthorType
        string Body
        bool IsInternalNote
    }
    TicketAttachments {
        uuid Id PK
        uuid TicketId FK
        uuid MessageId FK
        string FileName
        string StorageKey
        bigint SizeBytes
    }
    TicketHistory {
        uuid Id PK
        uuid TicketId FK
        uuid ActorId FK
        string Action
        string OldValue
        string NewValue
    }
    Conversations {
        uuid Id PK
        uuid OrganizationId FK
        uuid CustomerId FK
        uuid AssignedAgentId FK
        string Status
        bool ResolvedByAi
    }
    ChatMessages {
        uuid Id PK
        uuid ConversationId FK
        string Role
        string Content
        string CitationsJson
        int PromptTokens
        smallint Feedback
    }
    KnowledgeDocuments {
        uuid Id PK
        uuid OrganizationId FK
        string Title
        string ContentHash
        string Status
        string Visibility
        int ChunkCount
    }
    DocumentChunks {
        uuid Id PK
        uuid DocumentId FK
        int ChunkIndex
        string Content
        int TokenCount
    }
    chunk_embeddings {
        uuid chunk_id PK
        uuid organization_id "mandatory filter"
        uuid document_id
        vector embedding "1536 dims"
    }
    AIUsageLogs {
        uuid Id PK
        uuid OrganizationId FK
        string Operation
        int TotalTokens
        decimal EstimatedCostUsd
    }
    AuditLogs {
        uuid Id PK
        uuid OrganizationId "nullable, no FK"
        uuid UserId
        string Action
        string DetailsJson
    }
```

Tables not drawn with attributes for brevity: `SlaPolicies (OrganizationId, Priority UK, FirstResponseMinutes, ResolutionMinutes)`, `TicketCategories`, `Tags (OrganizationId, Name UK)`, `TicketTags (TicketId, TagId PK)`, `TicketCounters (OrganizationId PK, LastNumber)`, `DocumentCategories`, `Notifications`, `AgentAvailability (UserId UK)`, `CustomerFeedback (Rating CHECK 1-5)`, and the remaining Identity tables (`UserClaims`, `UserLogins`, `UserTokens`, `RoleClaims`).

## Key indexes

| Table | Index | Purpose |
|---|---|---|
| Organizations | `Slug` unique | portal / help-center lookup |
| Users | `NormalizedEmail` unique; `(OrganizationId, IsActive)` | login; team lists, seat counting |
| RefreshTokens | `TokenHash` unique; `FamilyId`; `(UserId, RevokedAt)` | refresh lookup; session revoke; session list |
| Tickets | `(OrganizationId, Number)` unique; `(OrganizationId, Status, Priority)`; `(OrganizationId, AssignedAgentId, Status)`; `(OrganizationId, CustomerId)`; `(OrganizationId, CreatedAt)`; `(OrganizationId, ResolutionDueAt)` | ticket number; boards; "my tickets"; customer portal; dashboards; SLA scans |
| Conversations | `(OrganizationId, Status, LastMessageAt)` | live inbox |
| KnowledgeDocuments | `(OrganizationId, Status)`; `(OrganizationId, ContentHash)` | processing queue; duplicate detection |
| AIUsageLogs | `(OrganizationId, CreatedAt)`; `(OrganizationId, Operation, CreatedAt)` | monthly usage limits; AI analytics |
| AuditLogs | `(OrganizationId, CreatedAt)`; `(UserId, CreatedAt)` | audit views |

## Ticket numbering

`TicketCounters` holds one row per organization. A new ticket number is allocated atomically with
`UPDATE TicketCounters SET LastNumber = LastNumber + 1 OUTPUT inserted.LastNumber WHERE OrganizationId = @org`
inside the ticket-creation transaction (Phase 3), and displayed as `{TicketPrefix}-{Number:D5}` (e.g. `ACME-00042`).

## Vector storage design

* SQL Server keeps chunk **text and metadata** (`DocumentChunks`), so citations, re-indexing and deletes are transactional with the document.
* pgvector keeps only `(chunk_id, organization_id, document_id, visibility, embedding)` — `scripts/vectordb-init.sql`.
* Similarity search: `ORDER BY embedding <=> @query LIMIT k` **always** with `WHERE organization_id = @tenant` (and `visibility = 'Public'` for customer-facing bots), using an HNSW cosine index.
* Deleting or re-indexing a document deletes its rows by `document_id` in both stores.
* Alternative considered: SQL Server 2025 native `VECTOR` type would remove the second database; pgvector was chosen per the brief and because it is mature and available on Azure Database for PostgreSQL.

## Setup

**Docker (recommended):** `docker compose up -d` starts SQL Server, Redis and pgvector; the API applies migrations and seeds roles, plans, the Super Admin and two demo organizations on start-up.

**Migrations** (requires `dotnet tool install --global dotnet-ef`):

```bash
scripts/add-migration.sh InitialCreate          # or ./scripts/add-migration.ps1 -Name InitialCreate
dotnet ef database update --project src/SmartSupport.Infrastructure --startup-project src/SmartSupport.API
```

`artifacts/migrations.sql` is an idempotent script for Azure SQL deployments.

> Until the first migration has been generated, `Database:AllowEnsureCreatedFallback=true` (Development / docker default) lets the API create the schema with `EnsureCreated`. Production configuration keeps it `false`, so the API refuses to start without migrations.
