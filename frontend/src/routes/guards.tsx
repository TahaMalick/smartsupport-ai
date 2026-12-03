import type { ReactNode } from "react";
import { Navigate, useLocation } from "react-router";
import { FullPageLoader } from "@/components/common";
import { homePathFor, useAuth } from "@/context/AuthContext";
import type { Role } from "@/types/models";

/** Requires a signed-in user; optionally one of the given roles. UI only — the API enforces the same rules. */
export function RequireAuth({ roles, children }: { roles?: Role[]; children: ReactNode }) {
  const { status, user, hasRole } = useAuth();
  const location = useLocation();

  if (status === "loading") return <FullPageLoader />;
  if (status === "anonymous" || !user) {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />;
  }
  if (roles && !hasRole(...roles)) return <Navigate to={homePathFor(user)} replace />;
  return <>{children}</>;
}

/** Sign-in / sign-up pages: signed-in users are sent to their home screen. */
export function GuestOnly({ children }: { children: ReactNode }) {
  const { status, user } = useAuth();
  if (status === "loading") return <FullPageLoader />;
  if (status === "authenticated" && user) return <Navigate to={homePathFor(user)} replace />;
  return <>{children}</>;
}
