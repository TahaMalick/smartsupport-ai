import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link, useLocation, useNavigate } from "react-router";
import { FormAlert } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input } from "@/components/ui/form-controls";
import { homePathFor, useAuth } from "@/context/AuthContext";
import { authApi } from "@/features/auth/api";
import { loginSchema, type LoginValues } from "@/features/auth/schemas";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { AuthHeading } from "@/layouts/AuthLayout";
import { applyFieldErrors, errorMessage } from "@/utils/errors";

// Seeded demo accounts (Development seed data). Shown only in dev builds.
const DEMO_ACCOUNTS = [
  { label: "Acme admin", email: "admin@acme.demo" },
  { label: "Acme agent", email: "sarah@acme.demo" },
  { label: "Acme customer", email: "customer@acme.demo" },
  { label: "Globex admin", email: "admin@globex.demo" },
  { label: "Super Admin", email: "superadmin@smartsupport.demo" },
];
const DEMO_PASSWORD = "Demo@12345";

export function LoginPage() {
  useDocumentTitle("Sign in");
  const { setSession } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const from = (location.state as { from?: string } | null)?.from;
  const [formError, setFormError] = useState<string | null>(null);

  const form = useForm<LoginValues>({ resolver: zodResolver(loginSchema), defaultValues: { email: "", password: "" } });
  const { errors, isSubmitting } = form.formState;

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const auth = await authApi.login(values);
      setSession(auth);
      navigate(from && from !== "/login" ? from : homePathFor(auth.user), { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <>
      <AuthHeading title="Sign in" description="Welcome back. Sign in to your support workspace." />
      <form onSubmit={onSubmit} className="space-y-5" noValidate>
        <FormAlert message={formError} />
        <Field label="Work email" error={errors.email?.message}>
          {(p) => <Input {...p} type="email" autoComplete="email" autoFocus {...form.register("email")} />}
        </Field>
        <Field label="Password" error={errors.password?.message}>
          {(p) => <Input {...p} type="password" autoComplete="current-password" {...form.register("password")} />}
        </Field>
        <div className="flex justify-end">
          <Link to="/forgot-password" className="text-sm font-medium text-brand hover:underline">
            Forgot password?
          </Link>
        </div>
        <Button type="submit" size="lg" className="w-full" loading={isSubmitting}>
          Sign in
        </Button>
      </form>
      <p className="mt-8 text-center text-sm text-ink-muted">
        New to SmartSupport AI?{" "}
        <Link to="/register" className="font-medium text-brand hover:underline">
          Create an organization
        </Link>
      </p>

      {import.meta.env.DEV && (
        <div className="mt-10 rounded-panel border border-dashed border-line-strong p-4">
          <p className="text-sm font-medium text-ink">Demo accounts</p>
          <p className="mb-3 text-[0.8125rem] text-ink-muted">Development seed data. Password for all: {DEMO_PASSWORD}</p>
          <div className="flex flex-wrap gap-2">
            {DEMO_ACCOUNTS.map((a) => (
              <Button
                key={a.email}
                variant="secondary"
                size="sm"
                onClick={() => {
                  form.setValue("email", a.email, { shouldValidate: true });
                  form.setValue("password", DEMO_PASSWORD, { shouldValidate: true });
                }}
              >
                {a.label}
              </Button>
            ))}
          </div>
        </div>
      )}
    </>
  );
}
