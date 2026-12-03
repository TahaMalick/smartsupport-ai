import { useEffect, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { z } from "zod";
import { useSearchParams } from "react-router";
import { Check, Copy, ExternalLink } from "lucide-react";
import { ErrorState, FormAlert, PageHeader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input, Select, Switch, Textarea } from "@/components/ui/form-controls";
import { Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { COMPANY_SIZES, INDUSTRIES, organizationApi, organizationKeys, timeZones } from "@/features/organization/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { Organization, OrganizationSettings } from "@/types/models";
import { applyFieldErrors, errorMessage } from "@/utils/errors";
import { cn } from "@/utils/cn";
import { formatDate, formatNumber } from "@/utils/format";
import { CategoriesPanel, SlaPanel, TagsPanel } from "./settings/TicketSettings";

type SettingsTab = "general" | "tickets" | "sla";
const TABS: { id: SettingsTab; label: string }[] = [
  { id: "general", label: "General" },
  { id: "tickets", label: "Categories and tags" },
  { id: "sla", label: "SLA targets" },
];

export function SettingsPage() {
  useDocumentTitle("Settings");
  const organization = useQuery({ queryKey: organizationKeys.current, queryFn: organizationApi.current });
  const settings = useQuery({ queryKey: organizationKeys.settings, queryFn: organizationApi.settings });

  const [params, setParams] = useSearchParams();
  const tab = (TABS.find((t) => t.id === params.get("tab"))?.id ?? "general") as SettingsTab;

  return (
    <>
      <PageHeader title="Settings" description="Your organization's profile, ticketing rules, support portal and AI assistant." />
      <div role="tablist" aria-label="Settings sections" className="mb-6 flex gap-1 overflow-x-auto border-b border-line">
        {TABS.map((t) => (
          <button
            key={t.id}
            role="tab"
            aria-selected={tab === t.id}
            onClick={() => setParams(t.id === "general" ? {} : { tab: t.id })}
            className={cn(
              "-mb-px shrink-0 border-b-2 px-3 py-2 text-sm font-medium transition-colors",
              tab === t.id ? "border-brand text-brand" : "border-transparent text-ink-muted hover:text-ink",
            )}
          >
            {t.label}
          </button>
        ))}
      </div>
      {tab === "tickets" ? (
        <div className="grid gap-6 xl:grid-cols-2">
          <CategoriesPanel />
          <TagsPanel />
        </div>
      ) : tab === "sla" ? (
        <div className="max-w-3xl"><SlaPanel /></div>
      ) : organization.isError || settings.isError ? (
        <Panel>
          <ErrorState error={organization.error ?? settings.error} onRetry={() => { void organization.refetch(); void settings.refetch(); }} />
        </Panel>
      ) : organization.isPending || settings.isPending ? (
        <div className="space-y-6">
          <Skeleton className="h-72 rounded-panel" />
          <Skeleton className="h-96 rounded-panel" />
        </div>
      ) : (
        <div className="grid gap-6 xl:grid-cols-3">
          <div className="space-y-6 xl:col-span-2">
            <ProfileForm organization={organization.data} />
            <SupportSettingsForm settings={settings.data} />
          </div>
          <div className="space-y-6">
            <PortalCard slug={organization.data.slug} />
            <SubscriptionCard organization={organization.data} />
          </div>
        </div>
      )}
    </>
  );
}

const optionalUrl = z.string().trim().url("Enter a full URL, such as https://acme.com").or(z.literal(""));

const profileSchema = z.object({
  name: z.string().trim().min(2, "Use at least 2 characters.").max(100),
  website: optionalUrl,
  logoUrl: optionalUrl,
  industry: z.string(),
  companySize: z.string(),
});
type ProfileValues = z.infer<typeof profileSchema>;

function ProfileForm({ organization }: { organization: Organization }) {
  const queryClient = useQueryClient();
  const { refreshUser } = useAuth();
  const [formError, setFormError] = useState<string | null>(null);
  const toValues = (o: Organization): ProfileValues => ({
    name: o.name,
    website: o.website ?? "",
    logoUrl: o.logoUrl ?? "",
    industry: o.industry ?? "",
    companySize: o.companySize ?? "",
  });
  const form = useForm<ProfileValues>({ resolver: zodResolver(profileSchema), defaultValues: toValues(organization) });
  const { errors, isSubmitting, isDirty } = form.formState;

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const updated = await organizationApi.update(values);
      queryClient.setQueryData(organizationKeys.current, updated);
      form.reset(toValues(updated));
      await refreshUser();
      toast.success("Organization profile saved.");
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <Panel>
      <PanelHeader title="Organization profile" description="How your organization appears to teammates and customers." />
      <form onSubmit={onSubmit} className="space-y-5 p-5" noValidate>
        <FormAlert message={formError} />
        <Field label="Organization name" error={errors.name?.message}>
          {(p) => <Input {...p} {...form.register("name")} />}
        </Field>
        <div className="grid gap-5 sm:grid-cols-2">
          <Field label="Website" error={errors.website?.message}>
            {(p) => <Input {...p} type="url" placeholder="https://" {...form.register("website")} />}
          </Field>
          <Field label="Logo URL" error={errors.logoUrl?.message} hint="A square image works best.">
            {(p) => <Input {...p} type="url" placeholder="https://" {...form.register("logoUrl")} />}
          </Field>
          <Field label="Industry">
            {(p) => (
              <Select {...p} {...form.register("industry")}>
                <option value="">Not specified</option>
                {INDUSTRIES.map((i) => <option key={i}>{i}</option>)}
              </Select>
            )}
          </Field>
          <Field label="Company size">
            {(p) => (
              <Select {...p} {...form.register("companySize")}>
                <option value="">Not specified</option>
                {COMPANY_SIZES.map((s) => <option key={s} value={s}>{s} employees</option>)}
              </Select>
            )}
          </Field>
        </div>
        <div className="flex justify-end">
          <Button type="submit" loading={isSubmitting} disabled={!isDirty}>Save profile</Button>
        </div>
      </form>
    </Panel>
  );
}

const settingsSchema = z.object({
  timeZone: z.string().min(1),
  supportEmail: z.string().trim().email("Enter a valid email address.").or(z.literal("")),
  primaryColor: z.string().regex(/^#[0-9a-fA-F]{6}$/, "Use a hex color like #4F46E5."),
  ticketPrefix: z.string().regex(/^[A-Z]{2,6}$/, "Use 2–6 uppercase letters."),
  aiChatbotEnabled: z.boolean(),
  aiAssistantName: z.string().trim().min(1, "Required.").max(64),
  aiGreeting: z.string().max(500),
  aiMinRelevanceScore: z.number().min(0).max(1),
  autoAssignTickets: z.boolean(),
  helpCenterEnabled: z.boolean(),
  customerSignupEnabled: z.boolean(),
});
type SettingsValues = z.infer<typeof settingsSchema>;

function SupportSettingsForm({ settings }: { settings: OrganizationSettings }) {
  const queryClient = useQueryClient();
  const [formError, setFormError] = useState<string | null>(null);
  const zones = timeZones();
  const toValues = (s: OrganizationSettings): SettingsValues => ({
    ...s,
    supportEmail: s.supportEmail ?? "",
    aiGreeting: s.aiGreeting ?? "",
  });
  const form = useForm<SettingsValues>({ resolver: zodResolver(settingsSchema), defaultValues: toValues(settings) });
  const { errors, isSubmitting, isDirty } = form.formState;
  const relevance = form.watch("aiMinRelevanceScore");
  const color = form.watch("primaryColor");

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const updated = await organizationApi.updateSettings({
        ...values,
        supportEmail: values.supportEmail || undefined,
        aiGreeting: values.aiGreeting || undefined,
      });
      queryClient.setQueryData(organizationKeys.settings, updated);
      form.reset(toValues(updated));
      toast.success("Support settings saved.");
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <Panel>
      <PanelHeader title="Support settings" description="Ticketing, customer portal and AI assistant behaviour." />
      <form onSubmit={onSubmit} className="p-5" noValidate>
        <FormAlert message={formError} />
        <div className="grid gap-5 sm:grid-cols-2">
          <Field label="Support email" error={errors.supportEmail?.message}>
            {(p) => <Input {...p} type="email" {...form.register("supportEmail")} />}
          </Field>
          <Field label="Time zone" error={errors.timeZone?.message}>
            {(p) => (
              <Select {...p} {...form.register("timeZone")}>
                {zones.map((z) => <option key={z} value={z}>{z}</option>)}
              </Select>
            )}
          </Field>
          <Field label="Ticket number prefix" error={errors.ticketPrefix?.message} hint={`Tickets look like ${form.watch("ticketPrefix") || "SS"}-00042`}>
            {(p) => (
              <Input
                {...p}
                maxLength={6}
                {...form.register("ticketPrefix", { setValueAs: (v: string) => v.toUpperCase() })}
              />
            )}
          </Field>
          <Field label="Brand color" error={errors.primaryColor?.message}>
            {(p) => (
              <div className="flex gap-2">
                <input
                  type="color"
                  aria-label="Pick brand color"
                  value={/^#[0-9a-fA-F]{6}$/.test(color) ? color : "#4f46e5"}
                  onChange={(e) => form.setValue("primaryColor", e.target.value.toUpperCase(), { shouldDirty: true, shouldValidate: true })}
                  className="h-10 w-12 cursor-pointer rounded-control border border-line-strong bg-surface p-1"
                />
                <Input {...p} {...form.register("primaryColor")} />
              </div>
            )}
          </Field>
        </div>

        <h3 className="mt-8 text-sm font-semibold text-ink">AI assistant</h3>
        <div className="divide-y divide-line">
          <Controller
            control={form.control}
            name="aiChatbotEnabled"
            render={({ field }) => (
              <Switch checked={field.value} onCheckedChange={field.onChange} label="Answer customers with the AI assistant" description="Replies come only from your knowledge base, with sources. Unsure answers are handed to an agent." />
            )}
          />
        </div>
        <div className="mt-3 grid gap-5 sm:grid-cols-2">
          <Field label="Assistant name" error={errors.aiAssistantName?.message}>
            {(p) => <Input {...p} {...form.register("aiAssistantName")} />}
          </Field>
          <Field label="Answer confidence threshold" hint="Below this relevance the assistant offers a human instead of answering.">
            {(p) => (
              <div className="flex h-10 items-center gap-3">
                <input
                  {...p}
                  type="range"
                  min={0.5}
                  max={0.95}
                  step={0.05}
                  className="flex-1 accent-brand"
                  {...form.register("aiMinRelevanceScore", { valueAsNumber: true })}
                />
                <span className="tabular w-10 text-right text-sm font-medium">{Math.round(relevance * 100)}%</span>
              </div>
            )}
          </Field>
          <Field label="Greeting" className="sm:col-span-2" error={errors.aiGreeting?.message}>
            {(p) => <Textarea {...p} rows={2} placeholder="Hi! Ask me anything about our products." {...form.register("aiGreeting")} />}
          </Field>
        </div>

        <h3 className="mt-8 text-sm font-semibold text-ink">Tickets and portal</h3>
        <div className="divide-y divide-line">
          {(
            [
              ["autoAssignTickets", "Assign new tickets automatically", "Round-robin to agents who are online and below their limit."],
              ["helpCenterEnabled", "Public help center", "Customers can search your public articles without signing in."],
              ["customerSignupEnabled", "Customer sign-up", "Customers can create an account on your support portal."],
            ] as const
          ).map(([name, label, description]) => (
            <Controller
              key={name}
              control={form.control}
              name={name}
              render={({ field }) => <Switch checked={field.value} onCheckedChange={field.onChange} label={label} description={description} />}
            />
          ))}
        </div>

        <div className="mt-6 flex justify-end">
          <Button type="submit" loading={isSubmitting} disabled={!isDirty}>Save settings</Button>
        </div>
      </form>
    </Panel>
  );
}

function PortalCard({ slug }: { slug: string }) {
  const url = `${window.location.origin}/portal/${slug}`;
  const [copied, setCopied] = useState(false);
  useEffect(() => {
    if (!copied) return;
    const id = window.setTimeout(() => setCopied(false), 2000);
    return () => window.clearTimeout(id);
  }, [copied]);

  return (
    <Panel>
      <PanelHeader title="Customer portal" description="Share this link so customers can sign up and contact you." />
      <div className="space-y-3 p-5">
        <p className="break-all rounded-control bg-canvas px-3 py-2 text-sm font-medium">{url}</p>
        <div className="flex gap-2">
          <Button
            variant="secondary"
            size="sm"
            onClick={async () => {
              await navigator.clipboard.writeText(url);
              setCopied(true);
            }}
          >
            {copied ? <Check /> : <Copy />} {copied ? "Copied" : "Copy link"}
          </Button>
          <Button asChild variant="ghost" size="sm">
            <a href={`/portal/${slug}`} target="_blank" rel="noreferrer">
              <ExternalLink /> Open portal
            </a>
          </Button>
        </div>
      </div>
    </Panel>
  );
}

function SubscriptionCard({ organization }: { organization: Organization }) {
  const sub = organization.subscription;
  return (
    <Panel>
      <PanelHeader title="Plan" />
      {sub ? (
        <dl className="space-y-3 p-5 text-sm">
          <div className="flex items-center justify-between">
            <dt className="text-ink-muted">Current plan</dt>
            <dd className="flex items-center gap-2 font-medium">
              {sub.planName} <Badge tone={sub.status === "Active" ? "success" : "warning"}>{sub.status}</Badge>
            </dd>
          </div>
          <div className="flex justify-between">
            <dt className="text-ink-muted">Renews</dt>
            <dd className="font-medium">{formatDate(sub.currentPeriodEnd)}</dd>
          </div>
          <div className="flex justify-between">
            <dt className="text-ink-muted">Team seats</dt>
            <dd className="tabular font-medium">{sub.maxAgents ?? "Unlimited"}</dd>
          </div>
          <div className="flex justify-between">
            <dt className="text-ink-muted">Tickets per month</dt>
            <dd className="tabular font-medium">{sub.maxTicketsPerMonth ? formatNumber(sub.maxTicketsPerMonth) : "Unlimited"}</dd>
          </div>
          <div className="flex justify-between">
            <dt className="text-ink-muted">AI tokens per month</dt>
            <dd className="tabular font-medium">{sub.maxAiTokensPerMonth ? formatNumber(sub.maxAiTokensPerMonth) : "Unlimited"}</dd>
          </div>
        </dl>
      ) : (
        <p className="p-5 text-sm text-ink-muted">No subscription found for this organization.</p>
      )}
    </Panel>
  );
}
