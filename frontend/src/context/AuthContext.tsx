import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { authApi } from "@/features/auth/api";
import { profileApi } from "@/features/profile/api";
import { refreshSession, setSessionHandlers, tokenStore } from "@/services/http";
import { ROLES, type AuthResponse, type Role, type User } from "@/types/models";

type AuthStatus = "loading" | "authenticated" | "anonymous";

interface AuthContextValue {
  user: User | null;
  status: AuthStatus;
  /** Stores the session returned by login / register / invitation acceptance. */
  setSession: (auth: AuthResponse) => void;
  logout: () => Promise<void>;
  refreshUser: () => Promise<void>;
  hasRole: (...roles: Role[]) => boolean;
  isStaff: boolean;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [user, setUser] = useState<User | null>(null);
  const [status, setStatus] = useState<AuthStatus>("loading");

  const setSession = useCallback((auth: AuthResponse) => {
    tokenStore.set(auth.accessToken);
    setUser(auth.user);
    setStatus("authenticated");
  }, []);

  const clearSession = useCallback(() => {
    tokenStore.set(null);
    setUser(null);
    setStatus("anonymous");
    queryClient.clear();
  }, [queryClient]);

  // Restore the session from the httpOnly refresh cookie on first load.
  useEffect(() => {
    setSessionHandlers({
      onRefreshed: (auth) => setUser(auth.user),
      onExpired: clearSession,
    });

    let cancelled = false;
    refreshSession().then((auth) => {
      if (cancelled) return;
      if (auth) setSession(auth);
      else setStatus("anonymous");
    });
    return () => {
      cancelled = true;
    };
  }, [clearSession, setSession]);

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      clearSession();
    }
  }, [clearSession]);

  const refreshUser = useCallback(async () => {
    const me = await profileApi.me();
    setUser(me);
  }, []);

  const value = useMemo<AuthContextValue>(() => {
    const hasRole = (...roles: Role[]) => !!user && roles.some((r) => user.roles.includes(r));
    return {
      user,
      status,
      setSession,
      logout,
      refreshUser,
      hasRole,
      isStaff: hasRole(ROLES.BusinessAdmin, ROLES.SupportAgent),
    };
  }, [user, status, setSession, logout, refreshUser]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) throw new Error("useAuth must be used inside <AuthProvider>.");
  return context;
}

/** Where a user should land after signing in. */
export function homePathFor(user: User): string {
  if (user.roles.includes(ROLES.SuperAdmin)) return "/platform";
  if (user.roles.includes(ROLES.BusinessAdmin) && !user.onboardingCompleted) return "/onboarding";
  return "/";
}
