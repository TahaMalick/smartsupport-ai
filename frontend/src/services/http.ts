import axios, { AxiosError, type AxiosResponse, type InternalAxiosRequestConfig } from "axios";
import type { ApiResponse } from "@/types/api";
import type { AuthResponse } from "@/types/models";

/**
 * HTTP client.
 * - The access token lives only in memory (never localStorage) to limit XSS exposure.
 * - The refresh token is an httpOnly cookie the browser sends to /api/auth/* automatically.
 * - On a 401 the client refreshes once (single-flight, and serialized across tabs with the Web
 *   Locks API) and replays the request. Two parallel refreshes would replay a rotated token,
 *   which the server treats as theft and answers by revoking the session.
 */

export const API_BASE_URL: string = import.meta.env.VITE_API_BASE_URL ?? "/api";

let accessToken: string | null = null;

export const tokenStore = {
  get: () => accessToken,
  set: (token: string | null) => {
    accessToken = token;
  },
};

type SessionHandlers = {
  onRefreshed?: (auth: AuthResponse) => void;
  onExpired?: () => void;
};
let handlers: SessionHandlers = {};
export const setSessionHandlers = (next: SessionHandlers) => {
  handlers = next;
};

export const http = axios.create({
  baseURL: API_BASE_URL,
  withCredentials: true,
  headers: { "Content-Type": "application/json" },
});

http.interceptors.request.use((config) => {
  if (accessToken) config.headers.Authorization = `Bearer ${accessToken}`;
  return config;
});

let refreshInFlight: Promise<AuthResponse | null> | null = null;

async function performRefresh(): Promise<AuthResponse | null> {
  try {
    const response = await axios.post<ApiResponse<AuthResponse>>(`${API_BASE_URL}/auth/refresh`, null, {
      withCredentials: true,
    });
    const auth = response.data.data ?? null;
    tokenStore.set(auth?.accessToken ?? null);
    if (auth) handlers.onRefreshed?.(auth);
    return auth;
  } catch {
    tokenStore.set(null);
    return null;
  }
}

/** Exchanges the refresh cookie for a new access token. Safe to call concurrently. */
export function refreshSession(): Promise<AuthResponse | null> {
  if (!refreshInFlight) {
    const locks = typeof navigator !== "undefined" ? navigator.locks : undefined;
    const run = locks ? locks.request("smartsupport-refresh", performRefresh) : performRefresh();
    refreshInFlight = Promise.resolve(run).finally(() => {
      refreshInFlight = null;
    });
  }
  return refreshInFlight;
}

type RetriableConfig = InternalAxiosRequestConfig & { _retried?: boolean };

http.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const config = error.config as RetriableConfig | undefined;
    const isAuthCall = config?.url?.startsWith("/auth/");

    if (error.response?.status === 401 && config && !config._retried && !isAuthCall) {
      config._retried = true;
      const auth = await refreshSession();
      if (auth) return http(config);
      handlers.onExpired?.();
    }
    return Promise.reject(error);
  },
);

/** Unwraps the standard { success, data } envelope. */
export async function unwrap<T>(request: Promise<AxiosResponse<ApiResponse<T>>>): Promise<T> {
  const response = await request;
  return response.data.data as T;
}

/** For endpoints that return only a message. */
export async function unwrapMessage(request: Promise<AxiosResponse<ApiResponse>>): Promise<string | undefined> {
  const response = await request;
  return response.data.message;
}
