import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useParams } from "react-router";
import { ErrorState, FormAlert, FullPageLoader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input } from "@/components/ui/form-controls";
import { Panel } from "@/components/ui/surface";
import { homePathFor, useAuth } from "@/context/AuthContext";
import { authApi } from "@/features/auth/api";
import { loginSchema, registerCustomerSchema, type LoginValues, type RegisterCustomerValues } from "@/features/auth/schemas";
import { organizationApi, organizationKeys } from "@/features/organization/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { PublicOrganization } from "@/types/models";
import { cn } from "@/utils/cn";
import { applyFieldErrors, errorMessage } from "@/utils/errors";

/**
 * Public, organization-branded support portal (/portal/:slug). Customers sign in or create an
 * account here; the organization comes from the URL, and the server validates it.
 */
export function PortalPage() {
  const { slug = "" } = useParams();
  const { status, user } = useAuth();
  const org = useQuery({ queryKey: organizationKeys.public(slug), queryFn: () => organizationApi.publicBySlug(slug), retry: false });
  useDocumentTitle(org.data ? `${org.data.name} support` : "Support portal");

  if (org.isPending || status === "loading") return <FullPageLoader />;
  if (org.isError) {
    return (
      <div className="flex min-h-screen items-center justify-center p-6">
        <Panel className="w-full max-w-md">
          <ErrorState error={org.error} />
        </Panel>
      </div>
    );
  }

  const accent = org.data.primaryColor;
  const signedInHere = status === "authenticated" && user?.organizationSlug === slug;

  return (
    <div className="min-h-screen">
      <header className="border-b border-line bg-surface">
        <div className="mx-auto flex h-16 max-w-5xl items-center gap-3 px-6">
          {org.data.logoUrl ? (
            <img src={org.data.logoUrl} alt="" className="size-8 rounded-control object-cover" />
          ) : (
            <span className="inline-flex size-8 items-center justify-center rounded-control text-sm font-semibold text-white" style={{ background: accent }}>
              {org.data.name[0]}
            </span>
          )}
          <span className="font-semibold">{org.data.name} support</span>
        </div>
      </header>

      <main className="mx-auto grid max-w-5xl gap-10 px-6 py-12 md:grid-cols-[1fr_minmax(0,26rem)]">
        <section>
          <h1 className="text-[2rem] font-semibold leading-tight tracking-tight">How can we help?</h1>
          <p className="mt-3 max-w-md text-ink-muted">
            Sign in to follow your requests and chat with the {org.data.name} team
            {org.data.aiChatbotEnabled ? `, or get an instant answer from ${org.data.aiAssistantName}` : ""}.
          </p>
          {org.data.aiGreeting && (
            <blockquote className="mt-8 max-w-md rounded-panel border border-line bg-surface p-5 text-ink">
              <p>{org.data.aiGreeting}</p>
              <footer className="mt-2 text-sm text-ink-muted">{org.data.aiAssistantName}</footer>
            </blockquote>
          )}
        </section>

        <Panel className="p-6">
          {signedInHere ? (
            <div>
              <p className="font-medium">You're signed in as {user?.fullName}.</p>
              <Button asChild className="mt-4 w-full" style={{ background: accent }}>
                <Link to="/">Go to my requests</Link>
              </Button>
            </div>
          ) : (
            <PortalAuth org={org.data} slug={slug} accent={accent} />
          )}
        </Panel>
      </main>
    </div>
  );
}

function PortalAuth({ org, slug, accent }: { org: PublicOrganization; slug: string; accent: string }) {
  const [mode, setMode] = useState<"signin" | "signup">("signin");
  const canSignUp = org.customerSignupEnabled;

  return (
    <>
      {canSignUp && (
        <div role="tablist" className="mb-6 grid grid-cols-2 rounded-control bg-canvas p-1 text-sm font-medium">
          {(["signin", "signup"] as const).map((m) => (
            <button
              key={m}
              role="tab"
              aria-selected={mode === m}
              onClick={() => setMode(m)}
              className={cn("rounded-md py-1.5 transition-colors", mode === m ? "bg-surface text-ink shadow-sm" : "text-ink-muted hover:text-ink")}
            >
              {m === "signin" ? "Sign in" : "Create account"}
            </button>
          ))}
        </div>
      )}
      {mode === "signin" || !canSignUp ? <PortalSignIn accent={accent} /> : <PortalSignUp slug={slug} accent={accent} />}
    </>
  );
}

function PortalSignIn({ accent }: { accent: string }) {
  const { setSession } = useAuth();
  const navigate = useNavigate();
  const [formError, setFormError] = useState<string | null>(null);
  const form = useForm<LoginValues>({ resolver: zodResolver(loginSchema), defaultValues: { email: "", password: "" } });

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const auth = await authApi.login(values);
      setSession(auth);
      navigate(homePathFor(auth.user), { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <form onSubmit={onSubmit} className="space-y-4" noValidate>
      <FormAlert message={formError} />
      <Field label="Email" error={form.formState.errors.email?.message}>
        {(p) => <Input {...p} type="email" autoComplete="email" {...form.register("email")} />}
      </Field>
      <Field label="Password" error={form.formState.errors.password?.message}>
        {(p) => <Input {...p} type="password" autoComplete="current-password" {...form.register("password")} />}
      </Field>
      <Button type="submit" className="w-full" loading={form.formState.isSubmitting} style={{ background: accent }}>
        Sign in
      </Button>
      <p className="text-center text-sm">
        <Link to="/forgot-password" className="text-ink-muted hover:text-ink hover:underline">Forgot password?</Link>
      </p>
    </form>
  );
}

function PortalSignUp({ slug, accent }: { slug: string; accent: string }) {
  const { setSession } = useAuth();
  const navigate = useNavigate();
  const [formError, setFormError] = useState<string | null>(null);
  const form = useForm<RegisterCustomerValues>({
    resolver: zodResolver(registerCustomerSchema),
    defaultValues: { firstName: "", lastName: "", email: "", password: "" },
  });
  const { errors, isSubmitting } = form.formState;

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const auth = await authApi.registerCustomer({ ...values, organizationSlug: slug });
      setSession(auth);
      navigate("/", { replace: true });
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <form onSubmit={onSubmit} className="space-y-4" noValidate>
      <FormAlert message={formError} />
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="First name" error={errors.firstName?.message}>
          {(p) => <Input {...p} autoComplete="given-name" {...form.register("firstName")} />}
        </Field>
        <Field label="Last name" error={errors.lastName?.message}>
          {(p) => <Input {...p} autoComplete="family-name" {...form.register("lastName")} />}
        </Field>
      </div>
      <Field label="Email" error={errors.email?.message}>
        {(p) => <Input {...p} type="email" autoComplete="email" {...form.register("email")} />}
      </Field>
      <Field label="Password" error={errors.password?.message} hint="At least 8 characters with upper and lower case letters, a digit and a symbol.">
        {(p) => <Input {...p} type="password" autoComplete="new-password" {...form.register("password")} />}
      </Field>
      <Button type="submit" className="w-full" loading={isSubmitting} style={{ background: accent }}>
        Create account
      </Button>
    </form>
  );
}
