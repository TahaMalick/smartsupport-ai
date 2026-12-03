import { AxiosError } from "axios";
import type { FieldValues, Path, UseFormSetError } from "react-hook-form";
import type { ApiResponse } from "@/types/api";

/** Normalized error for anything thrown by the API client. */
export class ApiError extends Error {
  readonly status: number;
  readonly fieldErrors: Record<string, string[]>;
  readonly traceId?: string;

  constructor(message: string, status: number, fieldErrors: Record<string, string[]> = {}, traceId?: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.fieldErrors = fieldErrors;
    this.traceId = traceId;
  }
}

export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) return error;
  if (error instanceof AxiosError) {
    const body = error.response?.data as ApiResponse | undefined;
    if (!error.response) {
      return new ApiError("Can't reach the server. Check that the API is running and try again.", 0);
    }
    return new ApiError(
      body?.message ?? `Request failed (${error.response.status}).`,
      error.response.status,
      body?.errors ?? {},
      body?.traceId,
    );
  }
  return new ApiError(error instanceof Error ? error.message : "Something went wrong.", 0);
}

export const errorMessage = (error: unknown) => toApiError(error).message;

/**
 * Copies server-side field errors onto a react-hook-form form.
 * Returns true when at least one field error was applied.
 */
export function applyFieldErrors<T extends FieldValues>(error: unknown, setError: UseFormSetError<T>): boolean {
  const { fieldErrors } = toApiError(error);
  const entries = Object.entries(fieldErrors);
  for (const [field, messages] of entries) {
    setError(field as Path<T>, { type: "server", message: messages[0] });
  }
  return entries.length > 0;
}
