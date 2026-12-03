import { useRef } from "react";
import { AlertTriangle, ArrowDown, ArrowUp, ChevronsUp, Clock, Download, Minus, Paperclip, X } from "lucide-react";
import { Badge, type BadgeTone } from "@/components/ui/surface";
import { STATUS_LABELS, type SlaState, type Tag, type TicketAttachment, type TicketPriority, type TicketStatus } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { formatRelative } from "@/utils/format";
import { ALLOWED_EXTENSIONS, ticketsApi } from "./api";

const STATUS_TONES: Record<TicketStatus, BadgeTone> = {
  Open: "brand",
  InProgress: "warning",
  Pending: "neutral",
  Resolved: "success",
  Closed: "neutral",
};

export function StatusBadge({ status }: { status: TicketStatus }) {
  return <Badge tone={STATUS_TONES[status]}>{STATUS_LABELS[status]}</Badge>;
}

const PRIORITY_STYLE: Record<TicketPriority, { icon: typeof ArrowUp; className: string }> = {
  Urgent: { icon: ChevronsUp, className: "text-danger" },
  High: { icon: ArrowUp, className: "text-warning" },
  Medium: { icon: Minus, className: "text-ink-muted" },
  Low: { icon: ArrowDown, className: "text-ink-subtle" },
};

export function PriorityLabel({ priority }: { priority: TicketPriority }) {
  const { icon: Icon, className } = PRIORITY_STYLE[priority];
  return (
    <span className={cn("inline-flex items-center gap-1 text-sm font-medium", className)}>
      <Icon className="size-4" aria-hidden />
      {priority}
    </span>
  );
}

/** SLA indicator: shows the next due time while open, or the outcome once resolved. */
export function SlaIndicator({ sla, dueAt }: { sla: SlaState; dueAt?: string }) {
  if (sla === "None") return <span className="text-sm text-ink-subtle">No SLA</span>;
  if (sla === "Met") return <Badge tone="success">SLA met</Badge>;
  if (sla === "Breached")
    return (
      <Badge tone="danger">
        <AlertTriangle className="size-3" aria-hidden /> SLA breached
      </Badge>
    );
  return (
    <span className={cn("inline-flex items-center gap-1 text-sm", sla === "AtRisk" ? "font-medium text-warning" : "text-ink-muted")}>
      <Clock className="size-3.5" aria-hidden />
      Due {formatRelative(dueAt)}
    </span>
  );
}

export function TagChips({ tags, className }: { tags: Tag[]; className?: string }) {
  if (tags.length === 0) return null;
  return (
    <span className={cn("flex flex-wrap gap-1", className)}>
      {tags.map((t) => (
        <span key={t.id} className="rounded-md bg-canvas px-1.5 py-0.5 text-xs text-ink-muted ring-1 ring-line">
          #{t.name}
        </span>
      ))}
    </span>
  );
}

export function CategoryDot({ name, color }: { name?: string; color?: string }) {
  if (!name) return <span className="text-ink-subtle">—</span>;
  return (
    <span className="inline-flex items-center gap-1.5 text-sm">
      <span className="size-2 rounded-full" style={{ background: color ?? "#a5abc4" }} aria-hidden />
      {name}
    </span>
  );
}

const formatSize = (bytes: number) =>
  bytes < 1024 ? `${bytes} B` : bytes < 1024 * 1024 ? `${(bytes / 1024).toFixed(0)} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`;

export function AttachmentList({ ticketId, attachments }: { ticketId: string; attachments: TicketAttachment[] }) {
  if (attachments.length === 0) return null;
  return (
    <ul className="mt-3 flex flex-wrap gap-2">
      {attachments.map((a) => (
        <li key={a.id}>
          <button
            type="button"
            onClick={() => void ticketsApi.download(ticketId, a.id, a.fileName)}
            className="inline-flex items-center gap-2 rounded-control border border-line bg-surface px-2.5 py-1.5 text-sm hover:border-line-strong hover:bg-canvas"
          >
            <Paperclip className="size-3.5 text-ink-subtle" aria-hidden />
            <span className="max-w-48 truncate">{a.fileName}</span>
            <span className="text-xs text-ink-subtle">{formatSize(a.sizeBytes)}</span>
            <Download className="size-3.5 text-ink-subtle" aria-hidden />
          </button>
        </li>
      ))}
    </ul>
  );
}

/** File chooser with a removable list of selected files. */
export function FilePicker({ files, onChange, disabled }: { files: File[]; onChange: (files: File[]) => void; disabled?: boolean }) {
  const input = useRef<HTMLInputElement>(null);
  return (
    <div className="flex flex-wrap items-center gap-2">
      <input
        ref={input}
        type="file"
        multiple
        hidden
        accept={ALLOWED_EXTENSIONS.join(",")}
        onChange={(e) => {
          onChange([...files, ...Array.from(e.target.files ?? [])]);
          e.target.value = "";
        }}
      />
      <button
        type="button"
        disabled={disabled}
        onClick={() => input.current?.click()}
        className="inline-flex items-center gap-1.5 rounded-control px-2 py-1.5 text-sm text-ink-muted hover:bg-canvas hover:text-ink disabled:opacity-50"
      >
        <Paperclip className="size-4" aria-hidden /> Attach files
      </button>
      {files.map((f, i) => (
        <span key={`${f.name}-${i}`} className="inline-flex items-center gap-1 rounded-md bg-canvas px-2 py-1 text-xs text-ink ring-1 ring-line">
          <span className="max-w-40 truncate">{f.name}</span>
          <button type="button" aria-label={`Remove ${f.name}`} onClick={() => onChange(files.filter((_, j) => j !== i))} className="text-ink-subtle hover:text-danger">
            <X className="size-3.5" />
          </button>
        </span>
      ))}
    </div>
  );
}

export function formatMinutes(minutes?: number | null): string {
  if (minutes == null) return "—";
  if (minutes < 60) return `${Math.round(minutes)}m`;
  if (minutes < 60 * 24) return `${(minutes / 60).toFixed(1)}h`;
  return `${(minutes / 60 / 24).toFixed(1)}d`;
}
