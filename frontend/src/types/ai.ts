import type { Person } from "./tickets";

// Mirrors SmartSupport.Application.Features.Knowledge and Features.Assistant DTOs.

export type DocumentStatus = "Pending" | "Processing" | "Indexed" | "Failed";
export type DocumentVisibility = "Public" | "Internal";
export type AiOperation = "Chat" | "Embedding" | "Classification" | "Sentiment" | "Summarization";

export const DOCUMENT_STATUS_LABELS: Record<DocumentStatus, string> = {
  Pending: "Queued",
  Processing: "Indexing",
  Indexed: "Ready",
  Failed: "Failed",
};

export interface KnowledgeDocument {
  id: string;
  title: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  visibility: DocumentVisibility;
  status: DocumentStatus;
  processingError?: string;
  chunkCount: number;
  version: number;
  categoryId?: string;
  categoryName?: string;
  uploadedBy?: Person;
  createdAt: string;
  updatedAt?: string;
  indexedAt?: string;
}

export interface DocumentChunk {
  id: string;
  chunkIndex: number;
  heading?: string;
  pageNumber?: number;
  tokenCount: number;
  content: string;
}

export interface KnowledgeDocumentDetail {
  document: KnowledgeDocument;
  chunks: DocumentChunk[];
  totalChunks: number;
}

export interface DocumentCategory {
  id: string;
  name: string;
  description?: string;
  documentCount: number;
}

export interface KnowledgeStats {
  total: number;
  indexed: number;
  processing: number;
  failed: number;
  chunks: number;
  storageBytes: number;
  maxDocuments?: number;
  maxStorageMb?: number;
}

export interface HelpArticleSummary {
  id: string;
  title: string;
  categoryName?: string;
  snippet: string;
  updatedAt: string;
}

export interface HelpArticle {
  id: string;
  title: string;
  categoryName?: string;
  updatedAt: string;
  sections: { heading?: string; pageNumber?: number; content: string }[];
}

export interface AssistantCitation {
  number: number;
  documentId: string;
  chunkId: string;
  title: string;
  heading?: string;
  pageNumber?: number;
  excerpt: string;
  score: number;
}

export interface AssistantAnswer {
  answer: string;
  answered: boolean;
  citations: AssistantCitation[];
  model: string;
  isDevelopmentMock: boolean;
  notAnsweredReason?: string;
  promptTokens: number;
  completionTokens: number;
}

export interface AiStatus {
  provider: string;
  isDevelopmentMock: boolean;
  chatModel: string;
  embeddingModel: string;
  vectorStore: string;
  chatbotEnabled: boolean;
  assistantName: string;
  greeting?: string;
}

export interface SuggestedReply {
  text: string;
  grounded: boolean;
  citations: AssistantCitation[];
  isDevelopmentMock: boolean;
}

export interface AiUsageSummary {
  periodStart: string;
  periodEnd: string;
  tokensUsed: number;
  tokenLimit?: number;
  percentUsed?: number;
  estimatedCostUsd: number;
  failedCalls: number;
  byOperation: { operation: AiOperation; calls: number; tokens: number; estimatedCostUsd: number }[];
  daily: { date: string; tokens: number; calls: number }[];
  botConversations: number;
  resolvedByAi: number;
  handedOff: number;
  handoffRate?: number;
  helpfulAnswers: number;
  unhelpfulAnswers: number;
  indexedDocuments: number;
  knowledgeChunks: number;
  provider: string;
  isDevelopmentMock: boolean;
}

/** Events of POST /api/ai/ask/stream. */
export type AskStreamEvent =
  | { type: "sources"; sources: AssistantCitation[] }
  | { type: "delta"; text: string }
  | { type: "done"; answer: AssistantAnswer }
  | { type: "error"; message: string };
