import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router";
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import { Bot, Coins, Handshake, ThumbsUp } from "lucide-react";
import { ErrorState, PageHeader, StatTile } from "@/components/common";
import { Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { aiApi, aiKeys } from "@/features/knowledge/api";
import { DevelopmentMockNotice } from "@/features/knowledge/components";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { AiOperation } from "@/types/ai";
import { cn } from "@/utils/cn";
import { formatNumber } from "@/utils/format";

const OPERATION_LABELS: Record<AiOperation, string> = {
  Chat: "Answers and reply drafts",
  Embedding: "Search and indexing (embeddings)",
  Classification: "Classification",
  Sentiment: "Sentiment",
  Summarization: "Summaries",
};

const usd = new Intl.NumberFormat(undefined, { style: "currency", currency: "USD", minimumFractionDigits: 2, maximumFractionDigits: 4 });
const dayLabel = new Intl.DateTimeFormat(undefined, { day: "numeric", month: "short" });

/** This month's AI usage against the plan allowance, and how the assistant is doing with customers. */
export function AiInsightsPage() {
  useDocumentTitle("AI insights");
  const usage = useQuery({ queryKey: aiKeys.usage, queryFn: aiApi.usage });
  const status = useQuery({ queryKey: aiKeys.status, queryFn: aiApi.status });

  if (usage.isError) return <><PageHeader title="AI insights" /><Panel><ErrorState error={usage.error} onRetry={() => usage.refetch()} /></Panel></>;

  const u = usage.data;
  const rated = u ? u.helpfulAnswers + u.unhelpfulAnswers : 0;
  const percent = Math.min(100, u?.percentUsed ?? 0);

  return (
    <>
      <PageHeader
        title="AI insights"
        description="Token usage this month and how the AI assistant is helping customers."
        actions={
          status.data && (
            <span className="flex items-center gap-2 text-sm text-ink-muted">
              {status.data.isDevelopmentMock ? <DevelopmentMockNotice /> : <Badge tone="success">{status.data.provider}</Badge>}
              <span>{status.data.chatModel} · {status.data.vectorStore}</span>
            </span>
          )
        }
      />

      {status.data?.isDevelopmentMock && (
        <p className="mb-6 rounded-panel border border-warning/20 bg-warning-soft px-4 py-3 text-sm text-ink">
          No OpenAI API key is configured, so the assistant runs on the development provider: it finds passages by keyword and quotes
          them instead of writing answers. Set the <code className="font-mono text-[0.8125rem]">OpenAI__ApiKey</code> environment variable on the API to use OpenAI.
        </p>
      )}

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {!u ? (
          Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-[7.25rem] rounded-panel" />)
        ) : (
          <>
            <StatTile
              label="Tokens this month"
              icon={Coins}
              value={formatNumber(u.tokensUsed)}
              hint={u.tokenLimit ? `${u.percentUsed ?? 0}% of ${formatNumber(u.tokenLimit)}` : "No monthly limit"}
            />
            <StatTile label="Assistant chats" icon={Bot} value={u.botConversations} hint={`${u.resolvedByAi} closed without a person`} />
            <StatTile
              label="Handed to the team"
              icon={Handshake}
              value={u.handoffRate != null ? `${u.handoffRate}%` : "—"}
              hint={`${u.handedOff} of ${u.botConversations} chats`}
            />
            <StatTile
              label="Helpful answers"
              icon={ThumbsUp}
              value={rated ? `${Math.round((100 * u.helpfulAnswers) / rated)}%` : "—"}
              hint={rated ? `${rated} ratings from customers` : "No ratings yet"}
            />
          </>
        )}
      </div>

      {u?.tokenLimit && (
        <Panel className="mt-6 px-5 py-4">
          <div className="flex items-center justify-between text-sm">
            <span className="font-medium text-ink">Monthly allowance</span>
            <span className="tabular text-ink-muted">{formatNumber(u.tokensUsed)} / {formatNumber(u.tokenLimit)} tokens</span>
          </div>
          <div className="mt-2 h-2 overflow-hidden rounded-full bg-canvas ring-1 ring-line" role="progressbar" aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100} aria-label="Monthly AI allowance used">
            <div className={cn("h-full rounded-full", percent >= 90 ? "bg-danger" : percent >= 75 ? "bg-warning" : "bg-signal")} style={{ width: `${percent}%` }} />
          </div>
          <p className="mt-2 text-xs text-ink-muted">
            When the allowance is used up the assistant hands chats to your team until next month. <Link to="/billing" className="text-brand hover:underline">Change plan</Link>
          </p>
        </Panel>
      )}

      <div className="mt-6 grid gap-6 xl:grid-cols-[1fr_24rem]">
        <Panel>
          <PanelHeader title="Daily tokens" description={u ? `${dayLabel.format(new Date(u.periodStart))} – today` : undefined} />
          {!u ? (
            <Skeleton className="m-5 h-64" />
          ) : (
            <div className="h-72 px-2 py-4">
              <ResponsiveContainer>
                <BarChart data={u.daily.map((d) => ({ day: dayLabel.format(new Date(d.date)), Tokens: d.tokens }))} margin={{ top: 4, right: 12, left: 0, bottom: 0 }}>
                  <CartesianGrid vertical={false} stroke="#e3e5ee" />
                  <XAxis dataKey="day" tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#8a90a6" }} interval="preserveStartEnd" />
                  <YAxis allowDecimals={false} tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#8a90a6" }} width={56} tickFormatter={(v: number) => formatNumber(v)} />
                  <Tooltip cursor={{ fill: "#f5f6fa" }} contentStyle={{ borderRadius: 8, borderColor: "#e3e5ee", fontSize: 13 }} formatter={(v) => formatNumber(Number(v))} />
                  <Bar dataKey="Tokens" fill="#4f46e5" radius={[3, 3, 0, 0]} maxBarSize={22} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          )}
        </Panel>

        <Panel className="h-fit">
          <PanelHeader title="By use" description={u ? `Estimated cost ${usd.format(u.estimatedCostUsd)} this month` : undefined} />
          {!u ? (
            <Skeleton className="m-5 h-32" />
          ) : u.byOperation.length === 0 ? (
            <p className="p-5 text-sm text-ink-muted">No AI calls this month yet.</p>
          ) : (
            <Table>
              <THead>
                <tr>
                  <TH>Use</TH>
                  <TH className="text-right">Calls</TH>
                  <TH className="text-right">Tokens</TH>
                </tr>
              </THead>
              <TBody>
                {u.byOperation.map((o) => (
                  <TR key={o.operation}>
                    <TD>{OPERATION_LABELS[o.operation]}</TD>
                    <TD className="tabular text-right">{formatNumber(o.calls)}</TD>
                    <TD className="tabular text-right">{formatNumber(o.tokens)}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
          {u && (
            <p className="border-t border-line px-5 py-3 text-xs text-ink-muted">
              {u.indexedDocuments} documents · {formatNumber(u.knowledgeChunks)} searchable passages
              {u.failedCalls > 0 && ` · ${u.failedCalls} failed calls`}
            </p>
          )}
        </Panel>
      </div>
    </>
  );
}
