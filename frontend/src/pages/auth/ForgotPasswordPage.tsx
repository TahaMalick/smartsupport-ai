import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link } from "react-router";
import { MailCheck } from "lucide-react";
import { FormAlert } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input } from "@/components/ui/form-controls";
import { authApi } from "@/features/auth/api";
import { forgotPasswordSchema, type ForgotPasswordValues } from "@/features/auth/schemas";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { AuthHeading } from "@/layouts/AuthLayout";
import { errorMessage } from "@/utils/errors";

export function ForgotPasswordPage() {
  useDocumentTitle("Reset your password");
  const [sentTo, setSentTo] = useState<string | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const form = useForm<ForgotPasswordValues>({ resolver: zodResolver(forgotPasswordSchema), defaultValues: { email: "" } });

  const onSubmit = form.handleSubmit(async ({ email }) => {
    setFormError(null);
    try {
      await authApi.forgotPassword(email);
      setSentTo(email);
    } catch (error) {
      setFormError(errorMessage(error));
    }
  });

  if (sentTo) {
    return (
      <div>
        <span className="mb-5 inline-flex size-11 items-center justify-center rounded-full bg-signal-soft text-signal">
          <MailCheck className="size-5" aria-hidden />
        </span>
        <AuthHeading
          title="Check your inbox"
          description={<>If an account exists for <span className="font-medium text-ink">{sentTo}</span>, we sent a link to reset the password. The link expires in 2 hours.</>}
        />
        <Button asChild variant="secondary" className="w-full">
          <Link to="/login">Back to sign in</Link>
        </Button>
      </div>
    );
  }

  return (
    <>
      <AuthHeading title="Reset your password" description="Enter the email you sign in with and we'll send you a reset link." />
      <form onSubmit={onSubmit} className="space-y-5" noValidate>
        <FormAlert message={formError} />
        <Field label="Email" error={form.formState.errors.email?.message}>
          {(p) => <Input {...p} type="email" autoComplete="email" autoFocus {...form.register("email")} />}
        </Field>
        <Button type="submit" size="lg" className="w-full" loading={form.formState.isSubmitting}>
          Send reset link
        </Button>
      </form>
      <p className="mt-8 text-center text-sm">
        <Link to="/login" className="font-medium text-brand hover:underline">
          Back to sign in
        </Link>
      </p>
    </>
  );
}
