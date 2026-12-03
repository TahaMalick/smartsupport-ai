const dateFormatter = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });
const dateTimeFormatter = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const relativeFormatter = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });
const numberFormatter = new Intl.NumberFormat();

export const formatDate = (iso?: string) => (iso ? dateFormatter.format(new Date(iso)) : "—");
export const formatDateTime = (iso?: string) => (iso ? dateTimeFormatter.format(new Date(iso)) : "—");
export const formatNumber = (n: number) => numberFormatter.format(n);

export function formatRelative(iso?: string): string {
  if (!iso) return "Never";
  const seconds = (new Date(iso).getTime() - Date.now()) / 1000;
  const units: [Intl.RelativeTimeFormatUnit, number][] = [
    ["year", 31_536_000],
    ["month", 2_592_000],
    ["week", 604_800],
    ["day", 86_400],
    ["hour", 3_600],
    ["minute", 60],
  ];
  for (const [unit, size] of units) {
    if (Math.abs(seconds) >= size) return relativeFormatter.format(Math.round(seconds / size), unit);
  }
  return "just now";
}

export const initials = (first?: string, last?: string) =>
  `${first?.[0] ?? ""}${last?.[0] ?? ""}`.toUpperCase() || "?";

export function slugify(value: string): string {
  return value
    .toLowerCase()
    .normalize("NFKD")
    .replace(/[̀-ͯ]/g, "")
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 50);
}

/** Short, human description of a browser user-agent string for the sessions list. */
export function describeUserAgent(ua?: string): string {
  if (!ua) return "Unknown device";
  const browser = /Edg\//.test(ua)
    ? "Edge"
    : /Chrome\//.test(ua)
      ? "Chrome"
      : /Firefox\//.test(ua)
        ? "Firefox"
        : /Safari\//.test(ua)
          ? "Safari"
          : "Browser";
  const os = /Windows/.test(ua)
    ? "Windows"
    : /Mac OS X/.test(ua)
      ? "macOS"
      : /Android/.test(ua)
        ? "Android"
        : /iPhone|iPad/.test(ua)
          ? "iOS"
          : /Linux/.test(ua)
            ? "Linux"
            : "Unknown OS";
  return `${browser} on ${os}`;
}

const ACTIVITY_LABELS: Record<string, string> = {
  "organization.registered": "created the organization",
  "organization.updated": "updated the organization profile",
  "organization.settings_updated": "changed support settings",
  "organization.onboarding_completed": "finished onboarding",
  "customer.registered": "signed up as a customer",
  "auth.login": "signed in",
  "auth.login_failed": "had a failed sign-in attempt",
  "auth.password_changed": "changed their password",
  "auth.password_reset_requested": "requested a password reset",
  "auth.password_reset": "reset their password",
  "auth.email_confirmed": "verified their email",
  "auth.refresh_token_reuse": "triggered a session security sign-out",
  "invitation.created": "invited a team member",
  "invitation.revoked": "revoked an invitation",
  "invitation.accepted": "joined the team",
  "user.role_changed": "changed a member's role",
  "user.activated": "reactivated a member",
  "user.deactivated": "deactivated a member",
};

export const describeActivity = (action: string) => ACTIVITY_LABELS[action] ?? action.replace(/[._]/g, " ");
