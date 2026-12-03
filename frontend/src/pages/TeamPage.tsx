import { useEffect, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useSearchParams } from "react-router";
import { toast } from "sonner";
import { z } from "zod";
import { MailPlus, MoreHorizontal, RefreshCw, Search, ShieldCheck, UserCheck, UserX, Users, XCircle } from "lucide-react";
import { ConfirmDialog, EmptyState, ErrorState, FormAlert, PageHeader, Pagination, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Dialog } from "@/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Field, Input, Select } from "@/components/ui/form-controls";
import { Avatar, Badge, Panel, type BadgeTone } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { useAuth } from "@/context/AuthContext";
import { organizationKeys } from "@/features/organization/api";
import { teamApi, teamKeys, type InvitationQuery, type MemberQuery } from "@/features/team/api";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { ROLE_LABELS, ROLES, type Invitation, type InvitationStatus, type Role, type TeamMember } from "@/types/models";
import { cn } from "@/utils/cn";
import { applyFieldErrors, errorMessage } from "@/utils/errors";
import { formatDate, formatRelative } from "@/utils/format";

type Tab = "members" | "invitations";
const ASSIGNABLE: Role[] = [ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer];

export function TeamPage() {
  useDocumentTitle("Team");
  const [params, setParams] = useSearchParams();
  const tab: Tab = params.get("tab") === "invitations" ? "invitations" : "members";
  const [inviteOpen, setInviteOpen] = useState(params.get("invite") === "1");

  useEffect(() => {
    if (params.get("invite")) {
      params.delete("invite");
      setParams(params, { replace: true });
    }
  }, [params, setParams]);

  return (
    <>
      <PageHeader
        title="Team"
        description="Invite teammates, assign roles and control who can sign in."
        actions={
          <Button onClick={() => setInviteOpen(true)}>
            <MailPlus /> Invite teammate
          </Button>
        }
      />

      <div role="tablist" aria-label="Team sections" className="mb-4 flex gap-1 border-b border-line">
        {(["members", "invitations"] as const).map((t) => (
          <button
            key={t}
            role="tab"
            aria-selected={tab === t}
            onClick={() => setParams(t === "members" ? {} : { tab: t })}
            className={cn(
              "-mb-px border-b-2 px-3 py-2 text-sm font-medium transition-colors",
              tab === t ? "border-brand text-brand" : "border-transparent text-ink-muted hover:text-ink",
            )}
          >
            {t === "members" ? "Members" : "Invitations"}
          </button>
        ))}
      </div>

      {tab === "members" ? <MembersTab /> : <InvitationsTab onInvite={() => setInviteOpen(true)} />}
      <InviteDialog open={inviteOpen} onOpenChange={setInviteOpen} />
    </>
  );
}

// ---------------------------------------------------------------- members

function MembersTab() {
  const { user } = useAuth();
  const queryClient = useQueryClient();
  const [search, setSearch] = useState("");
  const [query, setQuery] = useState<MemberQuery>({ page: 1, pageSize: 20, role: "", sortBy: "createdAt", sortDirection: "desc" });
  const debounced = useDebounce(search);
  const effective = { ...query, search: debounced || undefined };

  const members = useQuery({ queryKey: teamKeys.members(effective), queryFn: () => teamApi.members(effective), placeholderData: keepPreviousData });

  const [roleTarget, setRoleTarget] = useState<TeamMember | null>(null);
  const [statusTarget, setStatusTarget] = useState<TeamMember | null>(null);

  const invalidate = () => {
    void queryClient.invalidateQueries({ queryKey: teamKeys.all });
    void queryClient.invalidateQueries({ queryKey: organizationKeys.overview });
  };

  return (
    <Panel>
      <div className="flex flex-wrap items-center gap-3 border-b border-line p-4">
        <div className="relative min-w-56 flex-1">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-subtle" aria-hidden />
          <Input
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setQuery((q) => ({ ...q, page: 1 }));
            }}
            placeholder="Search by name or email"
            aria-label="Search members"
            className="pl-9"
          />
        </div>
        <Select
          value={query.role}
          onChange={(e) => setQuery((q) => ({ ...q, role: e.target.value as Role | "", page: 1 }))}
          aria-label="Filter by role"
          className="w-40"
        >
          <option value="">All roles</option>
          {ASSIGNABLE.map((r) => <option key={r} value={r}>{ROLE_LABELS[r]}</option>)}
        </Select>
        <Select
          value={`${query.sortBy}:${query.sortDirection}`}
          onChange={(e) => {
            const [sortBy, sortDirection] = e.target.value.split(":") as [string, "asc" | "desc"];
            setQuery((q) => ({ ...q, sortBy, sortDirection }));
          }}
          aria-label="Sort members"
          className="w-48"
        >
          <option value="createdAt:desc">Newest first</option>
          <option value="name:asc">Name A–Z</option>
          <option value="lastLoginAt:desc">Recently active</option>
        </Select>
      </div>

      {members.isPending ? (
        <TableSkeleton />
      ) : members.isError ? (
        <ErrorState error={members.error} onRetry={() => members.refetch()} />
      ) : members.data.items.length === 0 ? (
        <EmptyState icon={Users} title="No members match" description="Try a different search or role filter." />
      ) : (
        <>
          <Table>
            <THead>
              <tr>
                <TH>Member</TH>
                <TH>Role</TH>
                <TH>Status</TH>
                <TH>Last active</TH>
                <TH className="w-12"><span className="sr-only">Actions</span></TH>
              </tr>
            </THead>
            <TBody>
              {members.data.items.map((m) => {
                const isSelf = m.id === user?.id;
                return (
                  <TR key={m.id}>
                    <TD>
                      <div className="flex items-center gap-3">
                        <Avatar name={`${m.firstName} ${m.lastName}`} src={m.avatarUrl} />
                        <div className="min-w-0">
                          <p className="truncate font-medium">
                            {m.firstName} {m.lastName} {isSelf && <span className="font-normal text-ink-muted">(you)</span>}
                          </p>
                          <p className="truncate text-[0.8125rem] text-ink-muted">{m.email}</p>
                        </div>
                      </div>
                    </TD>
                    <TD>
                      {m.roles.map((r) => (
                        <Badge key={r} tone={r === ROLES.BusinessAdmin ? "brand" : "neutral"}>{ROLE_LABELS[r] ?? r}</Badge>
                      ))}
                    </TD>
                    <TD>{m.isActive ? <Badge tone="success">Active</Badge> : <Badge tone="danger">Deactivated</Badge>}</TD>
                    <TD className="text-ink-muted">{formatRelative(m.lastLoginAt)}</TD>
                    <TD>
                      {!isSelf && (
                        <DropdownMenu>
                          <DropdownMenuTrigger asChild>
                            <Button variant="ghost" size="icon" aria-label={`Actions for ${m.firstName} ${m.lastName}`}>
                              <MoreHorizontal />
                            </Button>
                          </DropdownMenuTrigger>
                          <DropdownMenuContent>
                            <DropdownMenuItem icon={<ShieldCheck />} onSelect={() => setRoleTarget(m)}>
                              Change role
                            </DropdownMenuItem>
                            {m.isActive ? (
                              <DropdownMenuItem icon={<UserX />} tone="danger" onSelect={() => setStatusTarget(m)}>
                                Deactivate
                              </DropdownMenuItem>
                            ) : (
                              <DropdownMenuItem icon={<UserCheck />} onSelect={() => setStatusTarget(m)}>
                                Reactivate
                              </DropdownMenuItem>
                            )}
                          </DropdownMenuContent>
                        </DropdownMenu>
                      )}
                    </TD>
                  </TR>
                );
              })}
            </TBody>
          </Table>
          <Pagination
            page={members.data.page}
            totalPages={members.data.totalPages}
            totalCount={members.data.totalCount}
            pageSize={members.data.pageSize}
            onPageChange={(page) => setQuery((q) => ({ ...q, page }))}
          />
        </>
      )}

      <ChangeRoleDialog member={roleTarget} onClose={() => setRoleTarget(null)} onChanged={invalidate} />
      <ConfirmDialog
        open={!!statusTarget}
        onOpenChange={(o) => !o && setStatusTarget(null)}
        title={statusTarget?.isActive ? "Deactivate member?" : "Reactivate member?"}
        description={
          statusTarget?.isActive
            ? `${statusTarget?.firstName} will be signed out everywhere and won't be able to sign in until reactivated.`
            : `${statusTarget?.firstName} will be able to sign in again.`
        }
        confirmLabel={statusTarget?.isActive ? "Deactivate" : "Reactivate"}
        tone={statusTarget?.isActive ? "danger" : "primary"}
        onConfirm={async () => {
          if (!statusTarget) return;
          await teamApi.setActive(statusTarget.id, !statusTarget.isActive);
          toast.success(statusTarget.isActive ? "Member deactivated." : "Member reactivated.");
          invalidate();
        }}
      />
    </Panel>
  );
}

function ChangeRoleDialog({ member, onClose, onChanged }: { member: TeamMember | null; onClose: () => void; onChanged: () => void }) {
  const [role, setRole] = useState<Role>(ROLES.SupportAgent);
  useEffect(() => {
    if (member) setRole(member.roles[0] ?? ROLES.SupportAgent);
  }, [member]);

  const mutation = useMutation({
    mutationFn: () => teamApi.changeRole(member!.id, role),
    onSuccess: () => {
      toast.success("Role updated. They'll need to sign in again.");
      onChanged();
      onClose();
    },
  });

  return (
    <Dialog
      open={!!member}
      onOpenChange={(o) => {
        if (!o) {
          mutation.reset();
          onClose();
        }
      }}
      title="Change role"
      description={member ? `${member.firstName} ${member.lastName} will be signed out so the new permissions apply right away.` : undefined}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>Cancel</Button>
          <Button onClick={() => mutation.mutate()} loading={mutation.isPending} disabled={member?.roles[0] === role}>
            Save role
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        <FormAlert message={mutation.isError ? errorMessage(mutation.error) : null} />
        <Field label="Role">
          {(p) => (
            <Select {...p} value={role} onChange={(e) => setRole(e.target.value as Role)}>
              {ASSIGNABLE.map((r) => <option key={r} value={r}>{ROLE_LABELS[r]}</option>)}
            </Select>
          )}
        </Field>
        <p className="text-[0.8125rem] text-ink-muted">
          Admins manage the team, settings and billing. Agents handle tickets and chats. Customers only see their own requests.
        </p>
      </div>
    </Dialog>
  );
}

// ---------------------------------------------------------------- invitations

const INVITATION_TONES: Record<InvitationStatus, BadgeTone> = {
  Pending: "brand",
  Accepted: "success",
  Revoked: "neutral",
  Expired: "warning",
};

function InvitationsTab({ onInvite }: { onInvite: () => void }) {
  const queryClient = useQueryClient();
  const [query, setQuery] = useState<InvitationQuery>({ page: 1, pageSize: 20, status: "" });
  const invitations = useQuery({ queryKey: teamKeys.invitations(query), queryFn: () => teamApi.invitations(query), placeholderData: keepPreviousData });
  const [revokeTarget, setRevokeTarget] = useState<Invitation | null>(null);

  const resend = useMutation({
    mutationFn: (id: string) => teamApi.resend(id),
    onSuccess: (inv) => {
      toast.success(`Invitation resent to ${inv.email}.`);
      void queryClient.invalidateQueries({ queryKey: teamKeys.all });
    },
    onError: (e) => toast.error(errorMessage(e)),
  });

  return (
    <Panel>
      <div className="flex items-center gap-3 border-b border-line p-4">
        <Select
          value={query.status}
          onChange={(e) => setQuery((q) => ({ ...q, status: e.target.value as InvitationStatus | "", page: 1 }))}
          aria-label="Filter by status"
          className="w-44"
        >
          <option value="">All invitations</option>
          {(Object.keys(INVITATION_TONES) as InvitationStatus[]).map((s) => <option key={s} value={s}>{s}</option>)}
        </Select>
      </div>

      {invitations.isPending ? (
        <TableSkeleton />
      ) : invitations.isError ? (
        <ErrorState error={invitations.error} onRetry={() => invitations.refetch()} />
      ) : invitations.data.items.length === 0 ? (
        <EmptyState
          icon={MailPlus}
          title="No invitations"
          description="Invite admins and agents by email. They choose their own password when they accept."
          action={<Button onClick={onInvite}><MailPlus /> Invite teammate</Button>}
        />
      ) : (
        <>
          <Table>
            <THead>
              <tr>
                <TH>Email</TH>
                <TH>Role</TH>
                <TH>Status</TH>
                <TH>Sent</TH>
                <TH>Expires</TH>
                <TH className="w-12"><span className="sr-only">Actions</span></TH>
              </tr>
            </THead>
            <TBody>
              {invitations.data.items.map((inv) => (
                <TR key={inv.id}>
                  <TD className="font-medium">{inv.email}</TD>
                  <TD>{ROLE_LABELS[inv.role] ?? inv.role}</TD>
                  <TD><Badge tone={INVITATION_TONES[inv.status]}>{inv.status}</Badge></TD>
                  <TD className="text-ink-muted">{formatDate(inv.createdAt)}</TD>
                  <TD className="text-ink-muted">{inv.status === "Accepted" ? "—" : formatDate(inv.expiresAt)}</TD>
                  <TD>
                    {(inv.status === "Pending" || inv.status === "Expired") && (
                      <DropdownMenu>
                        <DropdownMenuTrigger asChild>
                          <Button variant="ghost" size="icon" aria-label={`Actions for invitation to ${inv.email}`}>
                            <MoreHorizontal />
                          </Button>
                        </DropdownMenuTrigger>
                        <DropdownMenuContent>
                          <DropdownMenuItem icon={<RefreshCw />} onSelect={() => resend.mutate(inv.id)}>
                            Resend invitation
                          </DropdownMenuItem>
                          {inv.status === "Pending" && (
                            <DropdownMenuItem icon={<XCircle />} tone="danger" onSelect={() => setRevokeTarget(inv)}>
                              Revoke invitation
                            </DropdownMenuItem>
                          )}
                        </DropdownMenuContent>
                      </DropdownMenu>
                    )}
                  </TD>
                </TR>
              ))}
            </TBody>
          </Table>
          <Pagination
            page={invitations.data.page}
            totalPages={invitations.data.totalPages}
            totalCount={invitations.data.totalCount}
            pageSize={invitations.data.pageSize}
            onPageChange={(page) => setQuery((q) => ({ ...q, page }))}
          />
        </>
      )}

      <ConfirmDialog
        open={!!revokeTarget}
        onOpenChange={(o) => !o && setRevokeTarget(null)}
        title="Revoke invitation?"
        description={`The link sent to ${revokeTarget?.email} will stop working.`}
        confirmLabel="Revoke invitation"
        onConfirm={async () => {
          if (!revokeTarget) return;
          await teamApi.revoke(revokeTarget.id);
          toast.success("Invitation revoked.");
          void queryClient.invalidateQueries({ queryKey: teamKeys.all });
          void queryClient.invalidateQueries({ queryKey: organizationKeys.overview });
        }}
      />
    </Panel>
  );
}

const inviteSchema = z.object({
  email: z.string().trim().min(1, "Enter an email address.").email("Enter a valid email address."),
  role: z.enum([ROLES.SupportAgent, ROLES.BusinessAdmin]),
});
type InviteValues = z.infer<typeof inviteSchema>;

function InviteDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
  const queryClient = useQueryClient();
  const [formError, setFormError] = useState<string | null>(null);
  const form = useForm<InviteValues>({ resolver: zodResolver(inviteSchema), defaultValues: { email: "", role: ROLES.SupportAgent } });

  const close = (next: boolean) => {
    if (!next) {
      form.reset();
      setFormError(null);
    }
    onOpenChange(next);
  };

  const onSubmit = form.handleSubmit(async (values) => {
    setFormError(null);
    try {
      const inv = await teamApi.invite(values.email, values.role);
      toast.success(`Invitation sent to ${inv.email}.`);
      void queryClient.invalidateQueries({ queryKey: teamKeys.all });
      void queryClient.invalidateQueries({ queryKey: organizationKeys.overview });
      close(false);
    } catch (error) {
      if (!applyFieldErrors(error, form.setError)) setFormError(errorMessage(error));
    }
  });

  return (
    <Dialog
      open={open}
      onOpenChange={close}
      title="Invite a teammate"
      description="They'll get an email with a link to join. The link is valid for 7 days."
      footer={
        <>
          <Button variant="secondary" onClick={() => close(false)}>Cancel</Button>
          <Button type="submit" form="invite-form" loading={form.formState.isSubmitting}>Send invitation</Button>
        </>
      }
    >
      <form id="invite-form" onSubmit={onSubmit} className="space-y-4" noValidate>
        <FormAlert message={formError} />
        <Field label="Email" error={form.formState.errors.email?.message}>
          {(p) => <Input {...p} type="email" autoFocus placeholder="name@company.com" {...form.register("email")} />}
        </Field>
        <Field label="Role" error={form.formState.errors.role?.message}>
          {(p) => (
            <Select {...p} {...form.register("role")}>
              <option value={ROLES.SupportAgent}>Agent: handles tickets and chats</option>
              <option value={ROLES.BusinessAdmin}>Admin: also manages team and settings</option>
            </Select>
          )}
        </Field>
      </form>
    </Dialog>
  );
}
