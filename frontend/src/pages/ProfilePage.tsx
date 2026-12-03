import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { z } from "zod";
import { Laptop, LogOut } from "lucide-react";
import { ConfirmDialog, ErrorState, FormAlert, PageHeader, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input, Select } from "@/components/ui/form-controls";
import { Avatar, Badge, Panel, PanelHeader } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { passwordSchema } from "@/features/auth/schemas";
import { timeZones } from "@/features/organization/api";
import { profileApi, profileKeys } from "@/features/profile/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { ROLE_LABELS, type User } from "@/types/models";
import { applyFieldErrors, errorMessage } from "@/utils/errors";
import { describeUserAgent, formatRelative } from "@/utils/format";

export function ProfilePage() {
  useDocumentTitle("My profile");
  const { user } = useAuth();
  if (!user) return null;

  return (
    <>
      <PageHeader title="My profile" description="Your personal details, password and signed-in devices." />
      <div className="grid gap-6 xl:grid-cols-3">
        <div className="space-y-6 xl:col-span-2">
          <DetailsForm user={user} />
          <PasswordForm />
          <SessionsPanel />
        </div>
        <Panel className="h-fit">
          <div className="flex flex-col items-center px-5 py-8 text-center">
            <Avatar name={user.fullName} src={user.avatarUrl} className="size-16 text-lg" />
            <p className="mt-3 font-semibold">{user.fullName}</p>
            <p className="text-sm text-ink-muted">{user.email}</p>
            <div className="mt-3 flex flex-wrap justify-center gap-1.5">
              {user.roles.map((r) => <Badge key={r} tone="brand">{ROLE_LABELS[r] ?? r}</Badge>)}
              {user.emailConfirmed ? <Badge tone="success">Email verified</Badge> : <Badge tone="warning">Email not verified</Badge>}
            </div>
            {user.organizationName && <p className="mt-4 text-sm text-ink-muted">{user.organizationName}</p>}
          </div>
        </Panel>
      </div>
    </>
  );
}

const detailsSchema = z.object({
  firstName: z.string().trim().min(1, "Required.").max(64),
  lastName: z.string().trim().min(1, "Required.").max(64),
  jobTitle: z.string().trim().max(100),
  timeZone: z.string(),
  avatarUrl: z.string().trim().url("Enter a full image URL.").or(z.literal("")),
});
type DetailsValues = z.infer<typeof detailsSchema>;

function DetailsForm({ user }: { user: User }) {
  const { refreshUser } = useAuth();
  const [formError, setFormError] = useState<string | null>(null);
  const zones = timeZones();
  const form = useForm<DetailsValues>({
    resolver: zodResolver(detailsSchema),
    defaultValues: {
      firstName: user.firstName,
      lastName: user.lastName,
      jobTitle: user.jobTitle ?? "",
      timeZone: user.timeZone ?? "",
      avatarUrl: user.avatarUrl ?? "",
    },
  });
  const { errors, isSubmitting, isDirty } = form.formState;

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      await profileApi.update({
        firstName: values.firstName,
        lastName: values.lastName,
        jobTitle: values.jobTitle || undefined,
        timeZone: values.timeZone || undefined,
        avatarUrl: values.avatarUrl || undefined,
      });
      await refreshUser();
      form.reset(values);
      toast.success("Profile saved.");
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <Panel>
      <PanelHeader title="Personal details" />
      <form onSubmit={onSubmit} className="space-y-5 p-5" noValidate>
        <FormAlert message={formError} />
        <div className="grid gap-5 sm:grid-cols-2">
          <Field label="First name" error={errors.firstName?.message}>
            {(p) => <Input {...p} autoComplete="given-name" {...form.register("firstName")} />}
          </Field>
          <Field label="Last name" error={errors.lastName?.message}>
            {(p) => <Input {...p} autoComplete="family-name" {...form.register("lastName")} />}
          </Field>
          <Field label="Job title" error={errors.jobTitle?.message}>
            {(p) => <Input {...p} autoComplete="organization-title" {...form.register("jobTitle")} />}
          </Field>
          <Field label="Time zone" error={errors.timeZone?.message}>
            {(p) => (
              <Select {...p} {...form.register("timeZone")}>
                <option value="">Use organization time zone</option>
                {zones.map((z) => <option key={z} value={z}>{z}</option>)}
              </Select>
            )}
          </Field>
          <Field label="Avatar URL" className="sm:col-span-2" error={errors.avatarUrl?.message}>
            {(p) => <Input {...p} type="url" placeholder="https://" {...form.register("avatarUrl")} />}
          </Field>
        </div>
        <div className="flex justify-end">
          <Button type="submit" loading={isSubmitting} disabled={!isDirty}>Save details</Button>
        </div>
      </form>
    </Panel>
  );
}

const passwordFormSchema = z
  .object({ currentPassword: z.string().min(1, "Enter your current password."), newPassword: passwordSchema, confirmPassword: z.string() })
  .refine((v) => v.newPassword === v.confirmPassword, { path: ["confirmPassword"], message: "Passwords don't match." })
  .refine((v) => v.newPassword !== v.currentPassword, { path: ["newPassword"], message: "Choose a password you haven't used here." });
type PasswordValues = z.infer<typeof passwordFormSchema>;

function PasswordForm() {
  const queryClient = useQueryClient();
  const [formError, setFormError] = useState<string | null>(null);
  const form = useForm<PasswordValues>({
    resolver: zodResolver(passwordFormSchema),
    defaultValues: { currentPassword: "", newPassword: "", confirmPassword: "" },
  });
  const { errors, isSubmitting } = form.formState;

  const onSubmit = form.handleSubmit(async ({ currentPassword, newPassword }) => {
    setFormError(null);
    try {
      const message = await profileApi.changePassword({ currentPassword, newPassword });
      form.reset();
      toast.success(message ?? "Password changed.");
      void queryClient.invalidateQueries({ queryKey: profileKeys.sessions });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <Panel>
      <PanelHeader title="Password" description="Changing your password signs you out on every other device." />
      <form onSubmit={onSubmit} className="space-y-5 p-5" noValidate>
        <FormAlert message={formError} />
        <Field label="Current password" error={errors.currentPassword?.message}>
          {(p) => <Input {...p} type="password" autoComplete="current-password" {...form.register("currentPassword")} />}
        </Field>
        <div className="grid gap-5 sm:grid-cols-2">
          <Field label="New password" error={errors.newPassword?.message}>
            {(p) => <Input {...p} type="password" autoComplete="new-password" {...form.register("newPassword")} />}
          </Field>
          <Field label="Confirm new password" error={errors.confirmPassword?.message}>
            {(p) => <Input {...p} type="password" autoComplete="new-password" {...form.register("confirmPassword")} />}
          </Field>
        </div>
        <div className="flex justify-end">
          <Button type="submit" loading={isSubmitting}>Change password</Button>
        </div>
      </form>
    </Panel>
  );
}

function SessionsPanel() {
  const queryClient = useQueryClient();
  const sessions = useQuery({ queryKey: profileKeys.sessions, queryFn: profileApi.sessions });
  const [confirmOthers, setConfirmOthers] = useState(false);

  const revoke = useMutation({
    mutationFn: (id: string) => profileApi.revokeSession(id),
    onSuccess: () => {
      toast.success("Device signed out.");
      void queryClient.invalidateQueries({ queryKey: profileKeys.sessions });
    },
    onError: (e) => toast.error(errorMessage(e)),
  });

  const others = sessions.data?.filter((s) => !s.isCurrent).length ?? 0;

  return (
    <Panel>
      <PanelHeader
        title="Signed-in devices"
        description="Sign out of devices you don't recognise."
        actions={
          others > 0 && (
            <Button variant="secondary" size="sm" onClick={() => setConfirmOthers(true)}>
              Sign out other devices
            </Button>
          )
        }
      />
      {sessions.isPending ? (
        <TableSkeleton rows={2} columns={3} />
      ) : sessions.isError ? (
        <ErrorState error={sessions.error} onRetry={() => sessions.refetch()} />
      ) : (
        <ul className="divide-y divide-line">
          {sessions.data.map((s) => (
            <li key={s.id} className="flex items-center justify-between gap-4 px-5 py-3.5">
              <div className="flex min-w-0 items-center gap-3">
                <Laptop className="size-5 shrink-0 text-ink-subtle" aria-hidden />
                <div className="min-w-0">
                  <p className="flex items-center gap-2 text-sm font-medium">
                    {describeUserAgent(s.userAgent)}
                    {s.isCurrent && <Badge tone="success">This device</Badge>}
                  </p>
                  <p className="truncate text-[0.8125rem] text-ink-muted">
                    {s.ipAddress ?? "Unknown IP"}, signed in {formatRelative(s.createdAt)}, last used {formatRelative(s.lastUsedAt ?? s.createdAt)}
                  </p>
                </div>
              </div>
              {!s.isCurrent && (
                <Button variant="ghost" size="sm" onClick={() => revoke.mutate(s.id)} loading={revoke.isPending && revoke.variables === s.id}>
                  <LogOut /> Sign out
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      <ConfirmDialog
        open={confirmOthers}
        onOpenChange={setConfirmOthers}
        title="Sign out other devices?"
        description={`${others} other ${others === 1 ? "device" : "devices"} will be signed out immediately. This device stays signed in.`}
        confirmLabel="Sign out other devices"
        onConfirm={async () => {
          await profileApi.revokeOtherSessions();
          toast.success("Other devices signed out.");
          void queryClient.invalidateQueries({ queryKey: profileKeys.sessions });
        }}
      />
    </Panel>
  );
}
