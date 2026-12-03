import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link, useNavigate } from "react-router";
import { FormAlert } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input } from "@/components/ui/form-controls";
import { homePathFor, useAuth } from "@/context/AuthContext";
import { authApi } from "@/features/auth/api";
import { registerOrganizationSchema, type RegisterOrganizationValues } from "@/features/auth/schemas";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { AuthHeading } from "@/layouts/AuthLayout";
import { applyFieldErrors, errorMessage } from "@/utils/errors";
import { slugify } from "@/utils/format";

export function RegisterPage() {
  useDocumentTitle("Create your organization");
  const { setSession } = useAuth();
  const navigate = useNavigate();
  const [formError, setFormError] = useState<string | null>(null);
  const [slugEdited, setSlugEdited] = useState(false);

  const form = useForm<RegisterOrganizationValues>({
    resolver: zodResolver(registerOrganizationSchema),
    defaultValues: { organizationName: "", organizationSlug: "", firstName: "", lastName: "", email: "", password: "" },
  });
  const { errors, isSubmitting } = form.formState;
  const slug = form.watch("organizationSlug");

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const auth = await authApi.registerOrganization(values);
      setSession(auth);
      navigate(homePathFor(auth.user), { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  const nameField = form.register("organizationName");
  const slugField = form.register("organizationSlug");

  return (
    <>
      <AuthHeading title="Create your organization" description="Start on the Free plan. You can invite your team afterwards." />
      <form onSubmit={onSubmit} className="space-y-5" noValidate>
        <FormAlert message={formError} />
        <Field label="Organization name" error={errors.organizationName?.message}>
          {(p) => (
            <Input
              {...p}
              autoFocus
              {...nameField}
              onChange={(e) => {
                void nameField.onChange(e);
                if (!slugEdited) form.setValue("organizationSlug", slugify(e.target.value), { shouldValidate: form.formState.isSubmitted });
              }}
            />
          )}
        </Field>
        <Field
          label="Support portal address"
          error={errors.organizationSlug?.message}
          hint={<>Customers will find you at <span className="font-medium text-ink">/portal/{slug || "your-company"}</span></>}
        >
          {(p) => (
            <Input
              {...p}
              autoCapitalize="none"
              spellCheck={false}
              {...slugField}
              onChange={(e) => {
                setSlugEdited(true);
                e.target.value = e.target.value.toLowerCase();
                void slugField.onChange(e);
              }}
            />
          )}
        </Field>
        <div className="grid gap-5 sm:grid-cols-2">
          <Field label="First name" error={errors.firstName?.message}>
            {(p) => <Input {...p} autoComplete="given-name" {...form.register("firstName")} />}
          </Field>
          <Field label="Last name" error={errors.lastName?.message}>
            {(p) => <Input {...p} autoComplete="family-name" {...form.register("lastName")} />}
          </Field>
        </div>
        <Field label="Work email" error={errors.email?.message}>
          {(p) => <Input {...p} type="email" autoComplete="email" {...form.register("email")} />}
        </Field>
        <Field label="Password" error={errors.password?.message} hint="At least 8 characters with upper and lower case letters, a digit and a symbol.">
          {(p) => <Input {...p} type="password" autoComplete="new-password" {...form.register("password")} />}
        </Field>
        <Button type="submit" size="lg" className="w-full" loading={isSubmitting}>
          Create organization
        </Button>
      </form>
      <p className="mt-8 text-center text-sm text-ink-muted">
        Already have an account?{" "}
        <Link to="/login" className="font-medium text-brand hover:underline">
          Sign in
        </Link>
      </p>
    </>
  );
}
