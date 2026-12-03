import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate } from "react-router";
import { toast } from "sonner";
import { z } from "zod";
import { ArrowLeft, Check } from "lucide-react";
import { FormAlert, PageHeader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input, Select, Textarea } from "@/components/ui/form-controls";
import { Panel } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { directoryApi, directoryKeys, taxonomyApi, taxonomyKeys } from "@/features/support/api";
import { checkFiles, ticketKeys, ticketsApi } from "@/features/tickets/api";
import { FilePicker } from "@/features/tickets/components";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { TICKET_PRIORITIES, type TicketPriority } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { applyFieldErrors, errorMessage } from "@/utils/errors";

const schema = z.object({
  subject: z.string().trim().min(3, "Summarize the problem in a few words.").max(200),
  description: z.string().trim().min(10, "Add a few more details so we can help.").max(20000),
  priority: z.enum(["Low", "Medium", "High", "Urgent"]),
  categoryId: z.string(),
  customerId: z.string(),
});
type Values = z.infer<typeof schema>;

export function NewTicketPage() {
  const { isStaff } = useAuth();
  useDocumentTitle(isStaff ? "New ticket" : "New request");
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [files, setFiles] = useState<File[]>([]);
  const [tagIds, setTagIds] = useState<string[]>([]);
  const [formError, setFormError] = useState<string | null>(null);
  const [customerSearch, setCustomerSearch] = useState("");
  const debouncedSearch = useDebounce(customerSearch);

  const categories = useQuery({ queryKey: taxonomyKeys.categories, queryFn: taxonomyApi.categories });
  const tags = useQuery({ queryKey: taxonomyKeys.tags, queryFn: taxonomyApi.tags, enabled: isStaff });
  const customerQuery = { search: debouncedSearch, pageSize: 20 };
  const customers = useQuery({
    queryKey: directoryKeys.customers(customerQuery),
    queryFn: () => directoryApi.customers(customerQuery),
    enabled: isStaff,
  });

  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: { subject: "", description: "", priority: "Medium", categoryId: "", customerId: "" },
  });
  const { errors, isSubmitting } = form.formState;

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    if (isStaff && !values.customerId) {
      form.setError("customerId", { message: "Choose the customer this ticket is for." });
      return;
    }
    const fileError = checkFiles(files);
    if (fileError) return setFormError(fileError);
    try {
      const created = await ticketsApi.create({
        subject: values.subject,
        description: values.description,
        priority: values.priority as TicketPriority,
        categoryId: values.categoryId || undefined,
        customerId: isStaff ? values.customerId : undefined,
        tagIds: isStaff ? tagIds : undefined,
        files,
      });
      void queryClient.invalidateQueries({ queryKey: ticketKeys.all });
      toast.success(`${created.ticket.reference} created.`);
      navigate(`/tickets/${created.ticket.id}`, { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <div className="mx-auto max-w-3xl">
      <Link to="/tickets" className="mb-4 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Back
      </Link>
      <PageHeader
        title={isStaff ? "New ticket" : "Contact support"}
        description={isStaff ? "Log a request on behalf of a customer, for example after a phone call." : "Tell us what's going on. We'll reply here and by email."}
      />
      <Panel className="p-6">
        <form onSubmit={onSubmit} className="space-y-5" noValidate>
          <FormAlert message={formError} />

          {isStaff && (
            <Field label="Customer" error={errors.customerId?.message}>
              {(p) => (
                <div className="space-y-2">
                  <Input value={customerSearch} onChange={(e) => setCustomerSearch(e.target.value)} placeholder="Search customers by name or email" aria-label="Search customers" />
                  <Select {...p} {...form.register("customerId")} size={Math.min(6, Math.max(2, customers.data?.items.length ?? 2))} className="h-auto py-1">
                    {customers.data?.items.length === 0 && <option disabled value="">No customers found</option>}
                    {customers.data?.items.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name} ({c.email})
                      </option>
                    ))}
                  </Select>
                </div>
              )}
            </Field>
          )}

          <Field label="Subject" error={errors.subject?.message}>
            {(p) => <Input {...p} autoFocus={!isStaff} placeholder="e.g. I can't sign in after enabling 2FA" {...form.register("subject")} />}
          </Field>
          <Field label="Description" error={errors.description?.message} hint="Steps to reproduce, error messages and what you expected help us resolve it faster.">
            {(p) => <Textarea {...p} rows={7} {...form.register("description")} />}
          </Field>
          <div className="grid gap-5 sm:grid-cols-2">
            <Field label="Priority" error={errors.priority?.message}>
              {(p) => (
                <Select {...p} {...form.register("priority")}>
                  {TICKET_PRIORITIES.map((x) => <option key={x} value={x}>{x}</option>)}
                </Select>
              )}
            </Field>
            <Field label="Category" error={errors.categoryId?.message}>
              {(p) => (
                <Select {...p} {...form.register("categoryId")}>
                  <option value="">Choose a category (optional)</option>
                  {categories.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
                </Select>
              )}
            </Field>
          </div>

          {isStaff && (tags.data?.length ?? 0) > 0 && (
            <fieldset>
              <legend className="mb-1.5 text-sm font-medium">Tags</legend>
              <div className="flex flex-wrap gap-2">
                {tags.data!.map((t) => {
                  const on = tagIds.includes(t.id);
                  return (
                    <button
                      key={t.id}
                      type="button"
                      aria-pressed={on}
                      onClick={() => setTagIds(on ? tagIds.filter((x) => x !== t.id) : [...tagIds, t.id])}
                      className={cn(
                        "inline-flex items-center gap-1 rounded-md px-2 py-1 text-sm ring-1",
                        on ? "bg-brand-soft text-brand ring-brand/30" : "bg-surface text-ink-muted ring-line hover:text-ink",
                      )}
                    >
                      {on && <Check className="size-3.5" aria-hidden />}#{t.name}
                    </button>
                  );
                })}
              </div>
            </fieldset>
          )}

          <div>
            <p className="mb-1.5 text-sm font-medium">Attachments</p>
            <FilePicker files={files} onChange={setFiles} disabled={isSubmitting} />
            <p className="mt-1 text-[0.8125rem] text-ink-muted">Up to 5 files, 10 MB each: images, PDF, text, logs, Word, Excel or zip.</p>
          </div>

          <div className="flex justify-end gap-2 pt-2">
            <Button asChild variant="secondary">
              <Link to="/tickets">Cancel</Link>
            </Button>
            <Button type="submit" loading={isSubmitting}>
              {isStaff ? "Create ticket" : "Send request"}
            </Button>
          </div>
        </form>
      </Panel>
    </div>
  );
}
