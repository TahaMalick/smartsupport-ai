import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useSearchParams } from "react-router";
import { Loader2 } from "lucide-react";
import { FormAlert } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input } from "@/components/ui/form-controls";
import { homePathFor, useAuth } from "@/context/AuthContext";
import { authApi } from "@/features/auth/api";
import { acceptInvitationSchema, type AcceptInvitationValues } from "@/features/auth/schemas";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { AuthHeading } from "@/layouts/AuthLayout";
import { ROLE_LABELS } from "@/types/models";
import { applyFieldErrors, errorMessage } from "@/utils/errors";

export function AcceptInvitationPage() {
  useDocumentTitle("Join your team");
  const [params] = useSearchParams();
  const token = params.get("token") ?? "";
  const navigate = useNavigate();
  const { setSession } = useAuth();
  const [formError, setFormError] = useState<string | null>(null);

  const preview = useQuery({
    queryKey: ["invitation-preview", token],
    queryFn: () => authApi.previewInvitation(token),
    enabled: !!token,
    retry: false,
  });

  const form = useForm<AcceptInvitationValues>({
    resolver: zodResolver(acceptInvitationSchema),
    defaultValues: { firstName: "", lastName: "", password: "" },
  });
  const { errors, isSubmitting } = form.formState;

  if (!token || preview.isError) {
    return (
      <>
        <AuthHeading
          title="This invitation can't be used"
          description={token ? errorMessage(preview.error) : "The invitation link is incomplete. Open it from your email again."}
        />
        <p className="text-sm text-ink-muted">Ask your administrator to resend the invitation.</p>
        <Button asChild variant="secondary" className="mt-6 w-full">
          <Link to="/login">Go to sign in</Link>
        </Button>
      </>
    );
  }

  if (preview.isPending) {
    return (
      <div className="flex items-center gap-3 text-ink-muted" role="status">
        <Loader2 className="size-5 animate-spin" aria-hidden /> Checking your invitation…
      </div>
    );
  }

  const invitation = preview.data;

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const auth = await authApi.acceptInvitation({ token, ...values });
      setSession(auth);
      navigate(homePathFor(auth.user), { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <>
      <AuthHeading
        title={`Join ${invitation.organizationName}`}
        description={
          <>
            You're invited as <span className="font-medium text-ink">{ROLE_LABELS[invitation.role]}</span> with{" "}
            <span className="font-medium text-ink">{invitation.email}</span>.
          </>
        }
      />
      <form onSubmit={onSubmit} className="space-y-5" noValidate>
        <FormAlert message={formError} />
        <div className="grid gap-5 sm:grid-cols-2">
          <Field label="First name" error={errors.firstName?.message}>
            {(p) => <Input {...p} autoComplete="given-name" autoFocus {...form.register("firstName")} />}
          </Field>
          <Field label="Last name" error={errors.lastName?.message}>
            {(p) => <Input {...p} autoComplete="family-name" {...form.register("lastName")} />}
          </Field>
        </div>
        <Field label="Create a password" error={errors.password?.message} hint="At least 8 characters with upper and lower case letters, a digit and a symbol.">
          {(p) => <Input {...p} type="password" autoComplete="new-password" {...form.register("password")} />}
        </Field>
        <Button type="submit" size="lg" className="w-full" loading={isSubmitting}>
          Join {invitation.organizationName}
        </Button>
      </form>
    </>
  );
}
