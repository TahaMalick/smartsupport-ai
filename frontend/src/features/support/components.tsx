import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "react-router";
import { toast } from "sonner";
import { Bell, CheckCheck } from "lucide-react";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { useAuth } from "@/context/AuthContext";
import type { AgentStatus, AppNotification } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { formatRelative } from "@/utils/format";
import { directoryApi, directoryKeys, notificationKeys, notificationsApi } from "./api";

/** Top-bar bell: unread count (polled every 30 s until real-time push arrives) and the latest items. */
export function NotificationBell() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [open, setOpen] = useState(false);
  const unread = useQuery({ queryKey: notificationKeys.unread, queryFn: notificationsApi.unreadCount, refetchInterval: 30_000 });
  const latest = useQuery({
    queryKey: notificationKeys.list({ page: 1, pageSize: 8 }),
    queryFn: () => notificationsApi.list({ page: 1, pageSize: 8 }),
    enabled: open,
  });

  const refresh = () => void queryClient.invalidateQueries({ queryKey: notificationKeys.all });
  const markAll = useMutation({ mutationFn: notificationsApi.markAllRead, onSuccess: refresh });

  const openNotification = async (n: AppNotification) => {
    if (!n.isRead) {
      await notificationsApi.markRead(n.id).catch(() => undefined);
      refresh();
    }
    if (n.link) navigate(n.link);
  };

  const count = unread.data ?? 0;

  return (
    <DropdownMenu open={open} onOpenChange={setOpen}>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" className="relative" aria-label={count ? `Notifications, ${count} unread` : "Notifications"}>
          <Bell />
          {count > 0 && (
            <span className="tabular absolute right-1 top-1 flex min-w-4 items-center justify-center rounded-full bg-danger px-1 text-[0.625rem] font-semibold leading-4 text-white">
              {count > 99 ? "99+" : count}
            </span>
          )}
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent className="w-80 p-0">
        <div className="flex items-center justify-between px-3 py-2.5">
          <p className="text-sm font-semibold">Notifications</p>
          {count > 0 && (
            <button type="button" onClick={() => markAll.mutate()} className="inline-flex items-center gap-1 text-[0.8125rem] text-brand hover:underline">
              <CheckCheck className="size-3.5" aria-hidden /> Mark all read
            </button>
          )}
        </div>
        <DropdownMenuSeparator />
        <div className="max-h-96 overflow-y-auto p-1">
          {latest.isPending ? (
            <p className="px-3 py-6 text-center text-sm text-ink-muted">Loading…</p>
          ) : latest.isError ? (
            <p className="px-3 py-6 text-center text-sm text-danger">{errorMessage(latest.error)}</p>
          ) : latest.data.items.length === 0 ? (
            <p className="px-3 py-6 text-center text-sm text-ink-muted">You're all caught up.</p>
          ) : (
            latest.data.items.map((n) => (
              <DropdownMenuItem key={n.id} onSelect={() => void openNotification(n)} className="items-start">
                <span className={cn("mt-1.5 size-2 shrink-0 rounded-full", n.isRead ? "bg-transparent" : "bg-brand")} aria-hidden />
                <span className="min-w-0">
                  <span className={cn("block text-sm", !n.isRead && "font-medium")}>{n.title}</span>
                  <span className="block truncate text-[0.8125rem] text-ink-muted">{n.message}</span>
                  <span className="block text-xs text-ink-subtle">{formatRelative(n.createdAt)}</span>
                </span>
              </DropdownMenuItem>
            ))
          )}
        </div>
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={() => navigate("/notifications")} className="justify-center text-brand">
          View all notifications
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

const STATUS_COLORS: Record<AgentStatus, string> = {
  Online: "bg-signal",
  Away: "bg-warning",
  Busy: "bg-danger",
  Offline: "bg-ink-subtle",
};

/** Staff availability (used for auto-assignment and, in Phase 3b, live chat routing). */
export function AvailabilitySwitch() {
  const { user } = useAuth();
  const queryClient = useQueryClient();
  const agents = useQuery({ queryKey: directoryKeys.agents, queryFn: directoryApi.agents });
  const me = agents.data?.find((a) => a.id === user?.id);
  const status: AgentStatus = me?.status ?? "Offline";

  const change = useMutation({
    mutationFn: directoryApi.setMyStatus,
    onSuccess: (agent) => {
      void queryClient.invalidateQueries({ queryKey: directoryKeys.agents });
      toast.success(`You're now ${agent.status.toLowerCase()}.`);
    },
    onError: (e) => toast.error(errorMessage(e)),
  });

  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="secondary" size="sm" aria-label={`Availability: ${status}`} loading={change.isPending}>
          <span className={cn("size-2 rounded-full", STATUS_COLORS[status])} aria-hidden />
          {status}
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent>
        {(Object.keys(STATUS_COLORS) as AgentStatus[]).map((s) => (
          <DropdownMenuItem key={s} onSelect={() => change.mutate(s)}>
            <span className={cn("size-2 rounded-full", STATUS_COLORS[s])} aria-hidden />
            {s}
          </DropdownMenuItem>
        ))}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
