import { useEffect, useRef, useState } from "react";
import { Link, useSearchParams } from "react-router";
import { CircleCheck, CircleX, Loader2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/context/AuthContext";
import { authApi } from "@/features/auth/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { AuthHeading } from "@/layouts/AuthLayout";
import { errorMessage } from "@/utils/errors";

type State = { kind: "verifying" } | { kind: "done" } | { kind: "failed"; message: string };

export function VerifyEmailPage() {
  useDocumentTitle("Verify email");
  const [params] = useSearchParams();
  const { status, refreshUser } = useAuth();
  const [state, setState] = useState<State>({ kind: "verifying" });
  const started = useRef(false); // StrictMode runs effects twice in development; verify only once.

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const userId = params.get("userId");
    const token = params.get("token");
    if (!userId || !token) {
      setState({ kind: "failed", message: "The verification link is incomplete. Open it from your email again." });
      return;
    }
    authApi
      .confirmEmail({ userId, token })
      .then(() => setState({ kind: "done" }))
      .catch((e) => setState({ kind: "failed", message: errorMessage(e) }));
  }, [params]);

  useEffect(() => {
    if (state.kind === "done" && status === "authenticated") void refreshUser();
  }, [state.kind, status, refreshUser]);

  const next = status === "authenticated" ? "/" : "/login";

  if (state.kind === "verifying") {
    return (
      <div className="flex items-center gap-3 text-ink-muted" role="status">
        <Loader2 className="size-5 animate-spin" aria-hidden /> Verifying your email…
      </div>
    );
  }

  return (
    <div>
      <span
        className={`mb-5 inline-flex size-11 items-center justify-center rounded-full ${state.kind === "done" ? "bg-signal-soft text-signal" : "bg-danger-soft text-danger"}`}
      >
        {state.kind === "done" ? <CircleCheck className="size-5" aria-hidden /> : <CircleX className="size-5" aria-hidden />}
      </span>
      <AuthHeading
        title={state.kind === "done" ? "Email verified" : "We couldn't verify your email"}
        description={state.kind === "done" ? "Your account is fully set up." : state.message}
      />
      <Button asChild className="w-full">
        <Link to={next}>{status === "authenticated" ? "Go to dashboard" : "Sign in"}</Link>
      </Button>
    </div>
  );
}
