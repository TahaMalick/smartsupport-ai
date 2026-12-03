import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link, useNavigate, useSearchParams } from "react-router";
import { toast } from "sonner";
import { FormAlert } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input } from "@/components/ui/form-controls";
import { authApi } from "@/features/auth/api";
import { resetPasswordSchema, type ResetPasswordValues } from "@/features/auth/schemas";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { AuthHeading } from "@/layouts/AuthLayout";
import { applyFieldErrors, errorMessage } from "@/utils/errors";

export function ResetPasswordPage() {
  useDocumentTitle("Choose a new password");
  const [params] = useSearchParams();
  const navigate = useNavigate();
  const email = params.get("email") ?? "";
  const token = params.get("token") ?? "";
  const [formError, setFormError] = useState<string | null>(null);

  const form = useForm<ResetPasswordValues>({
    resolver: zodResolver(resetPasswordSchema),
    defaultValues: { newPassword: "", confirmPassword: "" },
  });

  if (!email || !token) {
    return (
      <>
        <AuthHeading title="This link is incomplete" description="Open the reset link from your email again, or request a new one." />
        <Button asChild className="w-full">
          <Link to="/forgot-password">Request a new link</Link>
        </Button>
      </>
    );
  }

  const onSubmit = form.handleSubmit(async ({ newPassword }) => {
    setFormError(null);
    try {
      const message = await authApi.resetPassword({ email, token, newPassword });
      toast.success(message ?? "Password updated.");
      navigate("/login", { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <>
      <AuthHeading title="Choose a new password" description={<>For <span className="font-medium text-ink">{email}</span>. You'll be signed out on other devices.</>} />
      <form onSubmit={onSubmit} className="space-y-5" noValidate>
        <FormAlert message={formError} />
        <Field label="New password" error={form.formState.errors.newPassword?.message}>
          {(p) => <Input {...p} type="password" autoComplete="new-password" autoFocus {...form.register("newPassword")} />}
        </Field>
        <Field label="Confirm new password" error={form.formState.errors.confirmPassword?.message}>
          {(p) => <Input {...p} type="password" autoComplete="new-password" {...form.register("confirmPassword")} />}
        </Field>
        <Button type="submit" size="lg" className="w-full" loading={form.formState.isSubmitting}>
          Update password
        </Button>
      </form>
    </>
  );
}
