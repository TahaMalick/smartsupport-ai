import { useState } from "react";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Check, CreditCard, FileText, FlaskConical } from "lucide-react";
import { ConfirmDialog, EmptyState, ErrorState, PageHeader, Pagination, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { billingApi, billingKeys } from "@/features/conversations/api";
import { organizationApi, organizationKeys } from "@/features/organization/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { SubscriptionDetail, UsageMeter } from "@/types/chat";
import type { Plan } from "@/types/models";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { formatDate, formatNumber } from "@/utils/format";

const money = (amount: number, currency: string) =>
  new Intl.NumberFormat(undefined, { style: "currency", currency, maximumFractionDigits: amount % 1 ? 2 : 0 }).format(amount);

export function BillingPage() {
  useDocumentTitle("Billing");
  const queryClient = useQueryClient();
  const subscription = useQuery({ queryKey: billingKeys.subscription, queryFn: billingApi.subscription });
  const plans = useQuery({ queryKey: organizationKeys.plans, queryFn: organizationApi.plans });
  const [target, setTarget] = useState<Plan | null>(null);
  const [confirmCancel, setConfirmCancel] = useState(false);

  const refresh = (s: SubscriptionDetail) => {
    queryClient.setQueryData(billingKeys.subscription, s);
    void queryClient.invalidateQueries({ queryKey: billingKeys.all });
    void queryClient.invalidateQueries({ queryKey: organizationKeys.current });
    void queryClient.invalidateQueries({ queryKey: organizationKeys.overview });
  };
  const resume = useMutation({ mutationFn: billingApi.resume, onSuccess: (s) => { refresh(s); toast.success("Your subscription will renew as usual."); }, onError: (e) => toast.error(errorMessage(e)) });

  if (subscription.isError) return <Panel><ErrorState error={subscription.error} onRetry={() => subscription.refetch()} /></Panel>;

  const sub = subscription.data;
  const isMock = sub?.paymentProvider === "Mock";

  return (
    <>
      <PageHeader title="Billing" description="Your plan, what you're using, and past invoices." />

      {isMock && (
        <div className="mb-6 flex items-start gap-3 rounded-panel border border-warning/25 bg-warning-soft px-4 py-3 text-sm text-warning">
          <FlaskConical className="mt-0.5 size-4 shrink-0" aria-hidden />
          <p>
            <span className="font-medium">Development billing.</span> Plan changes go through a mock payment provider: no card is asked for and no money is
            charged. Invoices are recorded so the full flow can be demonstrated.
          </p>
        </div>
      )}

      <div className="grid gap-6 xl:grid-cols-3">
        <Panel className="xl:col-span-1">
          <PanelHeader title="Current plan" />
          {!sub ? (
            <Skeleton className="m-5 h-40" />
          ) : (
            <div className="space-y-4 p-5">
              <div>
                <p className="flex items-center gap-2 text-2xl font-semibold tracking-tight">
                  {sub.plan.name}
                  <Badge tone={sub.status === "Active" ? "success" : "warning"}>{sub.status}</Badge>
                </p>
                <p className="mt-1 text-ink-muted">
                  {sub.plan.monthlyPrice > 0 ? `${money(sub.plan.monthlyPrice, sub.plan.currency)} per month` : "Free"}
                </p>
              </div>
              <p className="text-sm text-ink-muted">
                {sub.cancelAtPeriodEnd
                  ? `Ends on ${formatDate(sub.currentPeriodEnd)}. You'll move to the Free plan after that.`
                  : `Renews on ${formatDate(sub.currentPeriodEnd)}.`}
              </p>
              {sub.plan.tier !== "Free" &&
                (sub.cancelAtPeriodEnd ? (
                  <Button variant="secondary" size="sm" onClick={() => resume.mutate()} loading={resume.isPending}>Keep my subscription</Button>
                ) : (
                  <Button variant="ghost" size="sm" className="text-danger hover:text-danger" onClick={() => setConfirmCancel(true)}>Cancel subscription</Button>
                ))}
            </div>
          )}
        </Panel>

        <Panel className="xl:col-span-2">
          <PanelHeader title="Usage" description="Resets on the 1st of each month where noted" />
          {!sub ? <Skeleton className="m-5 h-40" /> : (
            <div className="grid gap-5 p-5 sm:grid-cols-2">
              {sub.usage.map((u) => <UsageBar key={u.key} meter={u} />)}
            </div>
          )}
        </Panel>
      </div>

      <h2 className="mb-3 mt-10 text-lg font-semibold">Plans</h2>
      {plans.isPending ? (
        <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-4">{Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-72 rounded-panel" />)}</div>
      ) : plans.isError ? (
        <Panel><ErrorState error={plans.error} onRetry={() => plans.refetch()} /></Panel>
      ) : (
        <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
          {plans.data.map((p) => {
            const current = sub?.plan.id === p.id;
            return (
              <Panel key={p.id} className={cn("flex flex-col p-5", current && "border-brand ring-1 ring-brand")}>
                <p className="font-semibold">{p.name}</p>
                <p className="mt-1 text-2xl font-semibold tracking-tight">
                  {p.monthlyPrice > 0 ? money(p.monthlyPrice, p.currency) : "Free"}
                  {p.monthlyPrice > 0 && <span className="text-sm font-normal text-ink-muted"> / month</span>}
                </p>
                <p className="mt-2 text-sm text-ink-muted">{p.description}</p>
                <ul className="mt-4 flex-1 space-y-1.5 text-sm">
                  <Feature text={`${p.maxAgents ?? "Unlimited"} team seats`} />
                  <Feature text={`${p.maxTicketsPerMonth ? formatNumber(p.maxTicketsPerMonth) : "Unlimited"} tickets / month`} />
                  <Feature text={`${p.maxAiTokensPerMonth ? formatNumber(p.maxAiTokensPerMonth) : "Unlimited"} AI tokens / month`} />
                  <Feature text={`${p.maxDocuments ?? "Unlimited"} knowledge documents`} />
                </ul>
                <Button className="mt-5 w-full" variant={current ? "secondary" : "primary"} disabled={current || !sub} onClick={() => setTarget(p)}>
                  {current ? "Current plan" : `Switch to ${p.name}`}
                </Button>
              </Panel>
            );
          })}
        </div>
      )}

      <Invoices />

      <ConfirmDialog
        open={!!target}
        onOpenChange={(o) => !o && setTarget(null)}
        title={`Switch to ${target?.name}?`}
        tone="primary"
        description={
          target && target.monthlyPrice > 0
            ? `You'll be billed ${money(target.monthlyPrice, target.currency)} per month starting today.${isMock ? " (Development billing: nothing is charged.)" : ""}`
            : "Paid features stop immediately. Your data is kept."
        }
        confirmLabel={`Switch to ${target?.name}`}
        onConfirm={async () => {
          if (!target) return;
          refresh(await billingApi.changePlan(target.id));
          toast.success(`You're now on ${target.name}.`);
        }}
      />
      <ConfirmDialog
        open={confirmCancel}
        onOpenChange={setConfirmCancel}
        title="Cancel your subscription?"
        description={sub ? `Your plan stays active until ${formatDate(sub.currentPeriodEnd)}, then moves to Free. You can change your mind before then.` : ""}
        confirmLabel="Cancel subscription"
        onConfirm={async () => {
          refresh(await billingApi.cancel());
          toast.success("Cancellation scheduled.");
        }}
      />
    </>
  );
}

function Feature({ text }: { text: string }) {
  return (
    <li className="flex items-center gap-2">
      <Check className="size-4 text-signal" aria-hidden /> {text}
    </li>
  );
}

function UsageBar({ meter: m }: { meter: UsageMeter }) {
  const percent = m.limit ? Math.min(100, Math.round((m.used / m.limit) * 100)) : 0;
  return (
    <div>
      <div className="mb-1.5 flex justify-between gap-3 text-sm">
        <span className="text-ink-muted">{m.label}</span>
        <span className="tabular font-medium">
          {formatNumber(m.used)} / {m.limit != null ? formatNumber(m.limit) : "Unlimited"}
        </span>
      </div>
      {m.limit != null && (
        <div className="h-2 overflow-hidden rounded-full bg-canvas" role="progressbar" aria-label={m.label} aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100}>
          <div className={cn("h-full rounded-full", percent >= 90 ? "bg-danger" : percent >= 75 ? "bg-warning" : "bg-brand")} style={{ width: `${percent}%` }} />
        </div>
      )}
    </div>
  );
}

function Invoices() {
  const [page, setPage] = useState(1);
  const invoices = useQuery({ queryKey: billingKeys.invoices(page), queryFn: () => billingApi.invoices(page), placeholderData: keepPreviousData });
  return (
    <Panel className="mt-10">
      <PanelHeader title="Invoices" description="Payment history for your organization" />
      {invoices.isPending ? (
        <TableSkeleton columns={5} rows={3} />
      ) : invoices.isError ? (
        <ErrorState error={invoices.error} onRetry={() => invoices.refetch()} />
      ) : invoices.data.items.length === 0 ? (
        <EmptyState icon={FileText} title="No invoices yet" description="Invoices appear here when you're on a paid plan." />
      ) : (
        <>
          <Table>
            <THead>
              <tr>
                <TH>Invoice</TH>
                <TH>Plan</TH>
                <TH>Period</TH>
                <TH className="text-right">Amount</TH>
                <TH>Status</TH>
              </tr>
            </THead>
            <TBody>
              {invoices.data.items.map((i) => (
                <TR key={i.id}>
                  <TD className="tabular font-medium"><CreditCard className="mr-2 inline size-4 text-ink-subtle" aria-hidden />{i.invoiceNumber}</TD>
                  <TD>{i.planName}</TD>
                  <TD className="text-ink-muted">{formatDate(i.periodStart)} to {formatDate(i.periodEnd)}</TD>
                  <TD className="tabular text-right">{money(i.amount, i.currency)}</TD>
                  <TD><Badge tone={i.status === "Paid" ? "success" : i.status === "Failed" ? "danger" : "neutral"}>{i.status}</Badge></TD>
                </TR>
              ))}
            </TBody>
          </Table>
          <Pagination page={invoices.data.page} totalPages={invoices.data.totalPages} totalCount={invoices.data.totalCount} pageSize={invoices.data.pageSize} onPageChange={setPage} />
        </>
      )}
    </Panel>
  );
}
