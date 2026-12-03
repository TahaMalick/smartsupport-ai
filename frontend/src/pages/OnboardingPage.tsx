import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useNavigate } from "react-router";
import { z } from "zod";
import { toast } from "sonner";
import { FormAlert, Logo } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input, Select } from "@/components/ui/form-controls";
import { Panel } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { COMPANY_SIZES, INDUSTRIES, organizationApi, timeZones } from "@/features/organization/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { applyFieldErrors, errorMessage } from "@/utils/errors";

const schema = z.object({
  industry: z.string().optional(),
  companySize: z.string().optional(),
  website: z.string().trim().url("Enter a full URL, such as https://acme.com").or(z.literal("")).optional(),
  supportEmail: z.string().trim().email("Enter a valid email address.").or(z.literal("")).optional(),
  timeZone: z.string().optional(),
  aiAssistantName: z.string().trim().max(64).optional(),
});
type Values = z.infer<typeof schema>;

/** First-run setup for a new organization's admin. Every field can be changed later in Settings. */
export function OnboardingPage() {
  useDocumentTitle("Set up your workspace");
  const { user, refreshUser } = useAuth();
  const navigate = useNavigate();
  const [formError, setFormError] = useState<string | null>(null);
  const zones = timeZones();

  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: {
      industry: "",
      companySize: "",
      website: "",
      supportEmail: user?.email ?? "",
      timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      aiAssistantName: `${user?.organizationName ?? "Support"} Assistant`.slice(0, 64),
    },
  });
  const { errors, isSubmitting } = form.formState;

  const submit = async (values: Values) => {
    setFormError(null);
    try {
      const clean = Object.fromEntries(Object.entries(values).filter(([, v]) => v)) as Values;
      await organizationApi.completeOnboarding(clean);
      await refreshUser();
      toast.success("Your workspace is ready.");
      navigate("/", { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  };

  return (
    <div className="min-h-screen px-4 py-10 sm:px-6">
      <div className="mx-auto max-w-2xl">
        <Logo />
        <h1 className="mt-10 text-[1.75rem] font-semibold tracking-tight">Set up {user?.organizationName}</h1>
        <p className="mt-1.5 text-ink-muted">A few details to tailor your support workspace. Everything here can be changed later in Settings.</p>

        <Panel className="mt-8 p-6">
          <form onSubmit={form.handleSubmit(submit)} className="space-y-5" noValidate>
            <FormAlert message={formError} />
            <div className="grid gap-5 sm:grid-cols-2">
              <Field label="Industry" error={errors.industry?.message}>
                {(p) => (
                  <Select {...p} {...form.register("industry")}>
                    <option value="">Select an industry</option>
                    {INDUSTRIES.map((i) => <option key={i}>{i}</option>)}
                  </Select>
                )}
              </Field>
              <Field label="Company size" error={errors.companySize?.message}>
                {(p) => (
                  <Select {...p} {...form.register("companySize")}>
                    <option value="">Select a size</option>
                    {COMPANY_SIZES.map((s) => <option key={s} value={s}>{s} employees</option>)}
                  </Select>
                )}
              </Field>
            </div>
            <Field label="Website" error={errors.website?.message}>
              {(p) => <Input {...p} type="url" placeholder="https://" {...form.register("website")} />}
            </Field>
            <Field label="Support email" error={errors.supportEmail?.message} hint="Shown to customers and used as the reply-to address.">
              {(p) => <Input {...p} type="email" {...form.register("supportEmail")} />}
            </Field>
            <div className="grid gap-5 sm:grid-cols-2">
              <Field label="Time zone" error={errors.timeZone?.message} hint="Used for SLA business hours and reports.">
                {(p) => (
                  <Select {...p} {...form.register("timeZone")}>
                    {zones.map((z) => <option key={z} value={z}>{z}</option>)}
                  </Select>
                )}
              </Field>
              <Field label="AI assistant name" error={errors.aiAssistantName?.message} hint="What customers see in the chat widget.">
                {(p) => <Input {...p} {...form.register("aiAssistantName")} />}
              </Field>
            </div>
            <div className="flex flex-wrap justify-end gap-2 pt-2">
              <Button variant="ghost" onClick={() => submit({})} disabled={isSubmitting}>
                Skip for now
              </Button>
              <Button type="submit" loading={isSubmitting}>
                Finish setup
              </Button>
            </div>
          </form>
        </Panel>
      </div>
    </div>
  );
}
