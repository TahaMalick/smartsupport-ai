-- pgvector store for document chunk embeddings (populated in Phase 4).
-- Every row carries organization_id; every similarity query MUST filter on it.
CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE IF NOT EXISTS chunk_embeddings (
    chunk_id        uuid PRIMARY KEY,           -- = DocumentChunks.Id in SQL Server
    organization_id uuid NOT NULL,              -- tenant; never taken from client input
    document_id     uuid NOT NULL,
    visibility      varchar(16) NOT NULL DEFAULT 'Public',
    embedding       vector(1536) NOT NULL,      -- text-embedding-3-small
    created_at      timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_chunk_embeddings_org_doc ON chunk_embeddings (organization_id, document_id);
CREATE INDEX IF NOT EXISTS ix_chunk_embeddings_hnsw ON chunk_embeddings USING hnsw (embedding vector_cosine_ops);
