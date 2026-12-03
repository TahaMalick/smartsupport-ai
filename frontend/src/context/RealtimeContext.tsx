import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from "react";
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from "@microsoft/signalr";
import { useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { useAuth } from "@/context/AuthContext";
import { conversationKeys } from "@/features/conversations/api";
import { notificationKeys } from "@/features/support/api";
import { refreshSession, tokenStore } from "@/services/http";
import type { ChatMessage, ConversationDetail, ConversationSummary } from "@/types/chat";
import type { AppNotification } from "@/types/tickets";

type ConnectionStatus = "disconnected" | "connecting" | "connected" | "reconnecting";

interface RealtimeValue {
  connection: HubConnection | null;
  status: ConnectionStatus;
}

const RealtimeContext = createContext<RealtimeValue>({ connection: null, status: "disconnected" });

/**
 * One SignalR connection per signed-in session (/hubs/support).
 * Keeps TanStack Query caches in sync with server pushes: notifications, chat messages and
 * conversation updates, so screens update without polling.
 */
export function RealtimeProvider({ children }: { children: ReactNode }) {
  const { status: authStatus, user } = useAuth();
  const queryClient = useQueryClient();
  const [connection, setConnection] = useState<HubConnection | null>(null);
  const [status, setStatus] = useState<ConnectionStatus>("disconnected");
  const userId = user?.id;
  const userRef = useRef(user);
  userRef.current = user;

  useEffect(() => {
    if (authStatus !== "authenticated" || !userId || !userRef.current?.organizationId) return;

    const hub = new HubConnectionBuilder()
      .withUrl("/hubs/support", {
        // Uses the in-memory access token; refreshes it first when it has expired.
        accessTokenFactory: async () => tokenStore.get() ?? (await refreshSession())?.accessToken ?? "",
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error)
      .build();

    hub.on("NotificationReceived", (n: AppNotification) => {
      void queryClient.invalidateQueries({ queryKey: notificationKeys.all });
      toast(n.title, { description: n.message });
    });

    hub.on("ConversationMessage", (m: ChatMessage) => {
      queryClient.setQueryData<ConversationDetail>(conversationKeys.detail(m.conversationId), (old) =>
        old && !old.messages.some((x) => x.id === m.id) ? { ...old, messages: [...old.messages, m] } : old,
      );
    });

    hub.on("ConversationUpdated", (c: ConversationSummary) => {
      queryClient.setQueryData<ConversationDetail>(conversationKeys.detail(c.id), (old) => (old ? { ...old, conversation: c } : old));
      void queryClient.invalidateQueries({ queryKey: ["conversations", "list"] });
      void queryClient.invalidateQueries({ queryKey: conversationKeys.waitingCount });
    });

    hub.onreconnecting(() => setStatus("reconnecting"));
    hub.onreconnected(() => {
      setStatus("connected");
      // Catch up on anything missed while offline.
      void queryClient.invalidateQueries({ queryKey: conversationKeys.all });
      void queryClient.invalidateQueries({ queryKey: notificationKeys.all });
    });
    hub.onclose(() => setStatus("disconnected"));

    let cancelled = false;
    setStatus("connecting");
    hub
      .start()
      .then(() => {
        if (cancelled) return void hub.stop();
        setConnection(hub);
        setStatus("connected");
      })
      .catch(() => !cancelled && setStatus("disconnected"));

    return () => {
      cancelled = true;
      setConnection(null);
      if (hub.state !== HubConnectionState.Disconnected) void hub.stop();
    };
  }, [authStatus, userId, queryClient]);

  return <RealtimeContext.Provider value={{ connection, status }}>{children}</RealtimeContext.Provider>;
}

export const useRealtime = () => useContext(RealtimeContext);

/** Subscribes to a hub event for the lifetime of the component. */
export function useRealtimeEvent<T>(event: string, handler: (payload: T) => void) {
  const { connection } = useRealtime();
  const handlerRef = useRef(handler);
  handlerRef.current = handler;

  useEffect(() => {
    if (!connection) return;
    const listener = (payload: T) => handlerRef.current(payload);
    connection.on(event, listener);
    return () => connection.off(event, listener);
  }, [connection, event]);
}
