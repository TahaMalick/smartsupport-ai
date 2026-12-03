import { useState } from "react";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "react-router";
import { Bell, CheckCheck } from "lucide-react";
import { EmptyState, ErrorState, PageHeader, Pagination, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Panel } from "@/components/ui/surface";
import { notificationKeys, notificationsApi } from "@/features/support/api";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { AppNotification } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { formatDateTime } from "@/utils/format";

export function NotificationsPage() {
  useDocumentTitle("Notifications");
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1);
  const [unreadOnly, setUnreadOnly] = useState(false);
  const query = { page, pageSize: 20, unreadOnly };
  const list = useQuery({ queryKey: notificationKeys.list(query), queryFn: () => notificationsApi.list(query), placeholderData: keepPreviousData });

  const refresh = () => void queryClient.invalidateQueries({ queryKey: notificationKeys.all });
  const markAll = useMutation({ mutationFn: notificationsApi.markAllRead, onSuccess: refresh });

  const open = async (n: AppNotification) => {
    if (!n.isRead) {
      await notificationsApi.markRead(n.id).catch(() => undefined);
      refresh();
    }
    if (n.link) navigate(n.link);
  };

  return (
    <>
      <PageHeader
        title="Notifications"
        description="Assignments, replies and status changes on tickets you're involved in."
        actions={
          <>
            <Button variant="secondary" onClick={() => { setUnreadOnly((u) => !u); setPage(1); }}>
              {unreadOnly ? "Show all" : "Show unread only"}
            </Button>
            <Button variant="secondary" onClick={() => markAll.mutate()} loading={markAll.isPending}>
              <CheckCheck /> Mark all read
            </Button>
          </>
        }
      />
      <Panel>
        {list.isPending ? (
          <TableSkeleton rows={6} columns={2} />
        ) : list.isError ? (
          <ErrorState error={list.error} onRetry={() => list.refetch()} />
        ) : list.data.items.length === 0 ? (
          <EmptyState icon={Bell} title={unreadOnly ? "No unread notifications" : "No notifications yet"} description="You'll be notified here when something needs your attention." />
        ) : (
          <>
            <ul className="divide-y divide-line">
              {list.data.items.map((n) => (
                <li key={n.id}>
                  <button type="button" onClick={() => void open(n)} className="flex w-full items-start gap-3 px-5 py-4 text-left hover:bg-canvas/60">
                    <span className={cn("mt-2 size-2 shrink-0 rounded-full", n.isRead ? "bg-transparent" : "bg-brand")} aria-hidden />
                    <span className="min-w-0 flex-1">
                      <span className={cn("block", !n.isRead && "font-medium")}>{n.title}</span>
                      <span className="block text-sm text-ink-muted">{n.message}</span>
                    </span>
                    <time className="shrink-0 text-[0.8125rem] text-ink-subtle" dateTime={n.createdAt}>{formatDateTime(n.createdAt)}</time>
                  </button>
                </li>
              ))}
            </ul>
            <Pagination page={list.data.page} totalPages={list.data.totalPages} totalCount={list.data.totalCount} pageSize={list.data.pageSize} onPageChange={setPage} />
          </>
        )}
      </Panel>
    </>
  );
}
