import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Pencil, Plus, Tag as TagIcon, Trash2, FolderOpen } from "lucide-react";
import { ConfirmDialog, EmptyState, ErrorState, FormAlert, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Dialog } from "@/components/ui/dialog";
import { Field, Input } from "@/components/ui/form-controls";
import { Panel, PanelHeader } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { taxonomyApi, taxonomyKeys } from "@/features/support/api";
import type { Category, SlaPolicy, TagAdmin, TicketPriority } from "@/types/tickets";
import { errorMessage } from "@/utils/errors";

// ---------------------------------------------------------------- categories

export function CategoriesPanel() {
  const queryClient = useQueryClient();
  const categories = useQuery({ queryKey: taxonomyKeys.categories, queryFn: taxonomyApi.categories });
  const [editing, setEditing] = useState<Category | "new" | null>(null);
  const [deleting, setDeleting] = useState<Category | null>(null);

  return (
    <Panel>
      <PanelHeader
        title="Ticket categories"
        description="Customers pick one when they open a request; agents use them to filter and report."
        actions={<Button size="sm" onClick={() => setEditing("new")}><Plus /> Add category</Button>}
      />
      {categories.isPending ? (
        <TableSkeleton rows={4} columns={3} />
      ) : categories.isError ? (
        <ErrorState error={categories.error} onRetry={() => categories.refetch()} />
      ) : categories.data.length === 0 ? (
        <EmptyState icon={FolderOpen} title="No categories yet" description="Add categories such as Billing or Technical issue." />
      ) : (
        <Table>
          <THead>
            <tr>
              <TH>Name</TH>
              <TH>Description</TH>
              <TH className="text-right">Tickets</TH>
              <TH className="w-24"><span className="sr-only">Actions</span></TH>
            </tr>
          </THead>
          <TBody>
            {categories.data.map((c) => (
              <TR key={c.id}>
                <TD>
                  <span className="flex items-center gap-2 font-medium">
                    <span className="size-2.5 rounded-full" style={{ background: c.color ?? "#a5abc4" }} aria-hidden />
                    {c.name}
                  </span>
                </TD>
                <TD className="text-ink-muted">{c.description ?? "—"}</TD>
                <TD className="tabular text-right">{c.ticketCount}</TD>
                <TD>
                  <div className="flex justify-end gap-1">
                    <Button variant="ghost" size="icon" aria-label={`Edit ${c.name}`} onClick={() => setEditing(c)}><Pencil /></Button>
                    <Button variant="ghost" size="icon" aria-label={`Delete ${c.name}`} onClick={() => setDeleting(c)}><Trash2 /></Button>
                  </div>
                </TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}

      <CategoryDialog
        category={editing}
        onClose={() => setEditing(null)}
        onSaved={() => void queryClient.invalidateQueries({ queryKey: taxonomyKeys.categories })}
      />
      <ConfirmDialog
        open={!!deleting}
        onOpenChange={(o) => !o && setDeleting(null)}
        title={`Delete "${deleting?.name}"?`}
        description={
          deleting?.ticketCount
            ? `${deleting.ticketCount} tickets use this category. They keep their history but will show no category.`
            : "This category isn't used by any ticket."
        }
        confirmLabel="Delete category"
        onConfirm={async () => {
          if (!deleting) return;
          await taxonomyApi.deleteCategory(deleting.id);
          toast.success("Category deleted.");
          void queryClient.invalidateQueries({ queryKey: taxonomyKeys.categories });
        }}
      />
    </Panel>
  );
}

function CategoryDialog({ category, onClose, onSaved }: { category: Category | "new" | null; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [color, setColor] = useState("#4F46E5");

  useEffect(() => {
    if (category && category !== "new") {
      setName(category.name);
      setDescription(category.description ?? "");
      setColor(category.color ?? "#4F46E5");
    } else if (category === "new") {
      setName("");
      setDescription("");
      setColor("#4F46E5");
    }
  }, [category]);

  const save = useMutation({
    mutationFn: () => {
      const input = { name: name.trim(), description: description.trim() || undefined, color };
      return category && category !== "new" ? taxonomyApi.updateCategory(category.id, input) : taxonomyApi.createCategory(input);
    },
    onSuccess: () => {
      toast.success(category === "new" ? "Category created." : "Category saved.");
      onSaved();
      onClose();
    },
  });

  return (
    <Dialog
      open={!!category}
      onOpenChange={(o) => { if (!o) { save.reset(); onClose(); } }}
      title={category === "new" ? "Add category" : "Edit category"}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>Cancel</Button>
          <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!name.trim()}>
            {category === "new" ? "Add category" : "Save category"}
          </Button>
        </>
      }
    >
      <div className="space-y-4">
        <FormAlert message={save.isError ? errorMessage(save.error) : null} />
        <Field label="Name">{(p) => <Input {...p} value={name} maxLength={64} onChange={(e) => setName(e.target.value)} autoFocus />}</Field>
        <Field label="Description">{(p) => <Input {...p} value={description} maxLength={256} onChange={(e) => setDescription(e.target.value)} />}</Field>
        <Field label="Color">
          {(p) => (
            <div className="flex gap-2">
              <input type="color" aria-label="Pick color" value={color} onChange={(e) => setColor(e.target.value.toUpperCase())} className="h-10 w-12 cursor-pointer rounded-control border border-line-strong p-1" />
              <Input {...p} value={color} onChange={(e) => setColor(e.target.value)} />
            </div>
          )}
        </Field>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- tags

export function TagsPanel() {
  const queryClient = useQueryClient();
  const tags = useQuery({ queryKey: taxonomyKeys.tags, queryFn: taxonomyApi.tags });
  const [name, setName] = useState("");
  const [deleting, setDeleting] = useState<TagAdmin | null>(null);

  const create = useMutation({
    mutationFn: () => taxonomyApi.createTag({ name: name.trim().toLowerCase() }),
    onSuccess: (tag) => {
      toast.success(`#${tag.name} created.`);
      setName("");
      void queryClient.invalidateQueries({ queryKey: taxonomyKeys.tags });
    },
  });

  return (
    <Panel>
      <PanelHeader title="Tags" description="Lightweight labels agents add to tickets, such as vip or refund." />
      <form
        className="flex flex-wrap items-start gap-2 border-b border-line p-4"
        onSubmit={(e) => {
          e.preventDefault();
          if (name.trim()) create.mutate();
        }}
      >
        <Input value={name} onChange={(e) => setName(e.target.value)} placeholder="new-tag" aria-label="New tag name" maxLength={40} className="max-w-xs" />
        <Button type="submit" variant="secondary" loading={create.isPending} disabled={!name.trim()}><Plus /> Add tag</Button>
        {create.isError && <p role="alert" className="basis-full text-sm text-danger">{errorMessage(create.error)}</p>}
      </form>
      {tags.isPending ? (
        <TableSkeleton rows={3} columns={2} />
      ) : tags.isError ? (
        <ErrorState error={tags.error} onRetry={() => tags.refetch()} />
      ) : tags.data.length === 0 ? (
        <EmptyState icon={TagIcon} title="No tags yet" />
      ) : (
        <ul className="flex flex-wrap gap-2 p-4">
          {tags.data.map((t) => (
            <li key={t.id} className="inline-flex items-center gap-2 rounded-control bg-canvas py-1 pl-2.5 pr-1 text-sm ring-1 ring-line">
              #{t.name}
              <span className="tabular text-xs text-ink-subtle">{t.ticketCount}</span>
              <button type="button" aria-label={`Delete #${t.name}`} onClick={() => setDeleting(t)} className="rounded p-1 text-ink-subtle hover:bg-danger-soft hover:text-danger">
                <Trash2 className="size-3.5" />
              </button>
            </li>
          ))}
        </ul>
      )}
      <ConfirmDialog
        open={!!deleting}
        onOpenChange={(o) => !o && setDeleting(null)}
        title={`Delete #${deleting?.name}?`}
        description={deleting?.ticketCount ? `It will be removed from ${deleting.ticketCount} tickets.` : "No tickets use this tag."}
        confirmLabel="Delete tag"
        onConfirm={async () => {
          if (!deleting) return;
          await taxonomyApi.deleteTag(deleting.id);
          toast.success("Tag deleted.");
          void queryClient.invalidateQueries({ queryKey: taxonomyKeys.tags });
        }}
      />
    </Panel>
  );
}

// ---------------------------------------------------------------- SLA

const ORDER: TicketPriority[] = ["Urgent", "High", "Medium", "Low"];

/** Edits targets in hours (stored in minutes). */
export function SlaPanel() {
  const queryClient = useQueryClient();
  const sla = useQuery({ queryKey: taxonomyKeys.sla, queryFn: taxonomyApi.sla });
  const [rows, setRows] = useState<Record<TicketPriority, { first: string; resolution: string }> | null>(null);

  useEffect(() => {
    if (!sla.data) return;
    const next = {} as Record<TicketPriority, { first: string; resolution: string }>;
    for (const p of ORDER) {
      const policy = sla.data.find((x) => x.priority === p);
      next[p] = {
        first: policy ? String(+(policy.firstResponseMinutes / 60).toFixed(2)) : "",
        resolution: policy ? String(+(policy.resolutionMinutes / 60).toFixed(2)) : "",
      };
    }
    setRows(next);
  }, [sla.data]);

  const save = useMutation({
    mutationFn: () => {
      const policies: SlaPolicy[] = ORDER.filter((p) => rows![p].first && rows![p].resolution).map((p) => ({
        priority: p,
        firstResponseMinutes: Math.round(Number(rows![p].first) * 60),
        resolutionMinutes: Math.round(Number(rows![p].resolution) * 60),
      }));
      return taxonomyApi.updateSla(policies);
    },
    onSuccess: (data) => {
      queryClient.setQueryData(taxonomyKeys.sla, data);
      toast.success("SLA targets saved.");
    },
  });

  return (
    <Panel>
      <PanelHeader title="SLA targets" description="How quickly your team commits to answer and resolve, by priority. Applies to new tickets." />
      {sla.isPending || !rows ? (
        <TableSkeleton rows={4} columns={3} />
      ) : sla.isError ? (
        <ErrorState error={sla.error} onRetry={() => sla.refetch()} />
      ) : (
        <form
          onSubmit={(e) => {
            e.preventDefault();
            save.mutate();
          }}
        >
          <Table>
            <THead>
              <tr>
                <TH>Priority</TH>
                <TH>First response (hours)</TH>
                <TH>Resolution (hours)</TH>
              </tr>
            </THead>
            <TBody>
              {ORDER.map((p) => (
                <TR key={p}>
                  <TD className="font-medium">{p}</TD>
                  {(["first", "resolution"] as const).map((k) => (
                    <TD key={k}>
                      <Input
                        type="number"
                        min={0.1}
                        step={0.25}
                        className="w-32"
                        aria-label={`${p} ${k === "first" ? "first response" : "resolution"} hours`}
                        value={rows[p][k]}
                        onChange={(e) => setRows({ ...rows, [p]: { ...rows[p], [k]: e.target.value } })}
                      />
                    </TD>
                  ))}
                </TR>
              ))}
            </TBody>
          </Table>
          <div className="flex items-center justify-between gap-3 border-t border-line px-5 py-4">
            <p className="text-sm text-danger" role="alert">{save.isError ? errorMessage(save.error) : ""}</p>
            <Button type="submit" loading={save.isPending}>Save SLA targets</Button>
          </div>
        </form>
      )}
    </Panel>
  );
}
