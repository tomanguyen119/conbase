import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Bot, Check, CircleAlert, MessageSquarePlus, Send, ShieldCheck, Trash2, Wrench, X } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, ErrorState, Field, IconButton, PageLoader, Select, Spinner, Textarea, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { DataTable, type Column } from '../../components/DataTable';
import { LabelBadge } from '../../components/StatusBadge';
import { useListState } from '../../hooks/useListState';
import { HttpError } from '../../services/http';
import { aiApi } from '../../services/analyticsApi';
import type { ConversationDetail, Proposal } from '../../types/analytics';
import { fmtDateTime, fmtMoney, fmtNumber } from '../../utils/format';
import { aiAgentType, aiTool, proposalAction, proposalStatus } from '../../utils/labels';

const targetLink = (p: Proposal) =>
  p.targetId == null ? null : p.targetEntity === 'pur.PurchaseRequest' ? `/purchase-requests/${p.targetId}` : p.targetEntity === 'pay.PaymentPlan' ? `/payment-plans/${p.targetId}` : null;

function PayloadSummary({ p }: { p: Proposal }) {
  const d = p.payload as Record<string, unknown>;
  if (p.actionType === 'CREATE_PURCHASE_REQUEST_DRAFT' || (p.actionType === 'AGENT_TOOL' && p.toolCode === 'pur.create_request_draft')) {
    const lines = (d.lines as { materialId: number; quantity: number; description?: string | null; estimatedUnitPrice?: number | null }[] | undefined) ?? [];
    const total = lines.reduce((s, l) => s + l.quantity * (l.estimatedUnitPrice ?? 0), 0);
    return (
      <div className="text-sm">
        <p>Dự án #{String(d.projectId)}{d.requiredDate ? ` · cần trước ${String(d.requiredDate)}` : ''}{d.purpose ? ` · ${String(d.purpose)}` : ''}</p>
        <ul className="mt-1 list-disc pl-5 text-ink-muted">
          {lines.slice(0, 6).map((l, i) => <li key={i}>Vật tư #{l.materialId}{l.description ? ` (${l.description})` : ''}: {fmtNumber(l.quantity)}{l.estimatedUnitPrice ? ` × ${fmtMoney(l.estimatedUnitPrice)}` : ''}</li>)}
          {lines.length > 6 && <li>… và {lines.length - 6} dòng khác</li>}
        </ul>
        {total > 0 && <p className="mt-1">Giá trị ước tính: <span className="font-medium tabular-nums">{fmtMoney(total)}</span></p>}
      </div>
    );
  }
  if (p.actionType === 'CREATE_PAYMENT_PLAN_DRAFT') return <p className="text-sm">Tuần chứa ngày {String(d.weekDate)}{d.note ? ` · ${String(d.note)}` : ''}</p>;
  return <pre className="overflow-x-auto text-xs">{JSON.stringify(d, null, 2)}</pre>;
}

/** A proposal from the assistant. Nothing has happened until a person presses Confirm; the draft is then created by the normal service. */
export function ProposalCard({ p, onChanged }: { p: Proposal; onChanged?: (p: Proposal) => void }) {
  const [confirming, setConfirming] = useState(false);
  const [rejecting, setRejecting] = useState(false);
  const qc = useQueryClient();
  const done = (x: Proposal, msg: string) => { toast.success(msg); onChanged?.(x); void qc.invalidateQueries({ queryKey: ['ai-proposals'] }); void qc.invalidateQueries({ queryKey: ['ai-status'] }); void qc.invalidateQueries({ queryKey: ['ai-conversations'] }); };
  const link = targetLink(p);
  return (
    <Card className="border-l-4 border-l-primary p-4" aria-label={`Đề xuất: ${p.title}`}>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="text-xs font-medium uppercase tracking-wide text-ink-muted">
            {p.agentCode ? `Đề xuất của agent ${p.agentCode}` : p.actionType === 'WORKFLOW_GATE' ? 'Quy trình tự động' : 'Đề xuất của trợ lý'} · {proposalAction[p.actionType] ?? p.actionType}{p.toolCode ? ` · ${p.toolCode}` : ''}
          </p>
          <p className="font-semibold text-ink">{p.title}</p>
        </div>
        <LabelBadge map={proposalStatus} status={p.status} />
      </div>
      {p.rationale && <p className="mt-1 text-sm text-ink-muted">{p.rationale}</p>}
      {p.policyReason && <p className="mt-1 text-xs text-warning">Lý do cần duyệt: {p.policyReason}</p>}
      {p.runId != null && <p className="mt-1 text-xs"><Link className="text-primary hover:underline" to={`/ai/os/runs/${p.runId}`}>Xem lượt chạy #{p.runId}</Link></p>}
      <div className="mt-2"><PayloadSummary p={p} /></div>
      {p.status === 'PROPOSED' && (
        <p className="mt-2 flex items-center gap-1 text-xs text-ink-muted"><CircleAlert className="h-3.5 w-3.5" aria-hidden />Chưa có gì được thực hiện. Hết hạn {fmtDateTime(p.expiresAt)}.</p>
      )}
      {p.status === 'EXECUTED' && (
        <p className="mt-2 text-sm text-success">Đã tạo chứng từ nháp{p.result?.no ? ` ${String(p.result.no)}` : ''} bởi {p.confirmedByName} lúc {fmtDateTime(p.executedAt)}.
          {link && <> <Link className="font-medium text-primary hover:underline" to={link}>Mở chứng từ</Link></>}</p>
      )}
      {p.canConfirm && (
        <div className="mt-3 flex flex-wrap gap-2">
          <Button size="sm" icon={<Check className="h-4 w-4" />} onClick={() => setConfirming(true)}>Xác nhận</Button>
          <Button size="sm" variant="secondary" icon={<X className="h-4 w-4" />} onClick={() => setRejecting(true)}>Từ chối</Button>
        </div>
      )}
      <ConfirmDialog open={confirming} onClose={() => setConfirming(false)} title="Xác nhận đề xuất" confirmLabel="Xác nhận và tạo nháp"
        message={`Hệ thống sẽ tạo ${proposalAction[p.actionType]?.toLowerCase() ?? 'chứng từ'} ở trạng thái NHÁP dưới tên của bạn, qua đúng kiểm tra quyền và dữ liệu như khi bạn tự nhập. Chứng từ vẫn phải trình duyệt theo quy trình.`}
        onConfirm={async () => done(await aiApi.confirm(p.id), 'Đã tạo chứng từ nháp.')} />
      <ConfirmDialog open={rejecting} onClose={() => setRejecting(false)} title="Từ chối đề xuất" confirmLabel="Từ chối" tone="danger" requireReason={false} reasonLabel="Lý do (không bắt buộc)"
        message="Đề xuất sẽ được đóng và không thể xác nhận lại." onConfirm={async reason => done(await aiApi.reject(p.id, reason || null), 'Đã từ chối đề xuất.')} />
    </Card>
  );
}

export default function AssistantPage() {
  const params = useParams();
  const conversationId = params.id ? Number(params.id) : null;
  const nav = useNavigate();
  const qc = useQueryClient();
  const status = useQuery({ queryKey: ['ai-status'], queryFn: aiApi.status });
  const list = useQuery({ queryKey: ['ai-conversations'], queryFn: aiApi.conversations, enabled: !!status.data?.canUse });
  const conv = useQuery({ queryKey: ['ai-conversation', conversationId], queryFn: () => aiApi.conversation(conversationId!), enabled: conversationId != null && !!status.data?.canUse });
  const [text, setText] = useState('');
  const [agent, setAgent] = useState('ASSISTANT');
  const [sending, setSending] = useState(false);
  const [pending, setPending] = useState<string>();
  const [err, setErr] = useState<string>();
  const [removing, setRemoving] = useState(false);
  const endRef = useRef<HTMLDivElement>(null);
  useEffect(() => { endRef.current?.scrollIntoView?.({ block: 'end' }); }, [conv.data?.messages.length, pending]);

  if (status.isLoading) return <PageLoader />;
  if (status.error) return <ErrorState error={status.error} onRetry={() => status.refetch()} />;
  const s = status.data!;
  if (!s.canUse) return <EmptyState icon={<Bot className="h-6 w-6" />} title="Bạn chưa được cấp quyền dùng trợ lý AI" description="Liên hệ quản trị viên để được cấp quyền." />;

  const detail: ConversationDetail | undefined = conversationId == null ? undefined : conv.data;
  const send = async () => {
    const message = text.trim();
    if (!message || sending) return;
    setSending(true); setErr(undefined); setPending(message); setText('');
    try {
      const r = await aiApi.chat({ conversationId, message, agentType: conversationId == null ? agent : undefined });
      qc.setQueryData(['ai-conversation', r.id], r);
      void qc.invalidateQueries({ queryKey: ['ai-conversations'] });
      void qc.invalidateQueries({ queryKey: ['ai-status'] });
      if (r.id !== conversationId) nav(`/ai/${r.id}`, { replace: conversationId != null });
    } catch (e) {
      setErr(e instanceof HttpError ? e.message : String(e)); setText(message);
      if (conversationId != null) void conv.refetch();
    } finally { setSending(false); setPending(undefined); }
  };
  const updateProposal = (p: Proposal) => {
    if (!detail) return;
    qc.setQueryData(['ai-conversation', detail.id], { ...detail, proposals: detail.proposals.map(x => (x.id === p.id ? p : x)) });
  };
  const blocked = !s.configured ? 'Chưa cấu hình nhà cung cấp AI – liên hệ quản trị viên.' : s.budgetExhausted ? 'Đã hết ngân sách AI của tháng này (hoặc chưa thiết lập ngân sách).' : null;

  return (
    <>
      <PageHeader title="Trợ lý AI" subtitle="Trả lời dựa trên dữ liệu bạn được phép xem. Trợ lý không tự thực hiện nghiệp vụ: mọi thao tác chỉ là đề xuất, chờ bạn xác nhận."
        meta={s.model ? <Badge>{s.providerName} · {s.model}</Badge> : undefined}
        actions={<Button variant="secondary" icon={<MessageSquarePlus className="h-4 w-4" />} onClick={() => nav('/ai')}>Hội thoại mới</Button>} />
      <div className="grid gap-4 lg:grid-cols-[260px_1fr]">
        <nav aria-label="Hội thoại" className="hidden lg:block">
          <Card className="max-h-[70vh] overflow-y-auto">
            {list.isLoading ? <div className="p-4"><Spinner className="h-5 w-5" /></div> : (list.data ?? []).length === 0
              ? <p className="p-4 text-sm text-ink-muted">Chưa có hội thoại.</p>
              : <ul className="divide-y divide-line">{list.data!.map(c => (
                <li key={c.id}>
                  <Link to={`/ai/${c.id}`} aria-current={c.id === conversationId ? 'page' : undefined}
                    className={cx('block px-4 py-3 text-sm hover:bg-slate-50', c.id === conversationId && 'bg-primary/5 font-medium text-primary')}>
                    <span className="line-clamp-2">{c.title ?? 'Hội thoại'}</span>
                    <span className="mt-0.5 flex items-center gap-2 text-xs text-ink-muted">{aiAgentType[c.agentType] ?? c.agentType} · {fmtDateTime(c.updatedAt)}
                      {c.pendingProposals > 0 && <Badge tone="warning">{c.pendingProposals} chờ xác nhận</Badge>}</span>
                  </Link>
                </li>))}</ul>}
          </Card>
        </nav>
        <div className="flex min-w-0 flex-col">
          <div className="mb-3 lg:hidden">
            <Field label="Hội thoại">
              <Select value={conversationId ?? ''} onChange={e => nav(e.target.value ? `/ai/${e.target.value}` : '/ai')}>
                <option value="">— Hội thoại mới —</option>
                {(list.data ?? []).map(c => <option key={c.id} value={c.id}>{c.title ?? `Hội thoại ${c.id}`}</option>)}
              </Select>
            </Field>
          </div>
          <Card className="flex min-h-[50vh] flex-col">
            <div className="flex-1 space-y-4 overflow-y-auto p-4" aria-live="polite">
              {conversationId != null && conv.isLoading ? <Spinner className="h-5 w-5" />
                : conversationId != null && conv.error ? <ErrorState error={conv.error} onRetry={() => conv.refetch()} />
                  : !detail && !pending ? (
                    <EmptyState icon={<Bot className="h-6 w-6" />} title="Hỏi về dự án, mua sắm, công nợ…"
                      description="Ví dụ: “Dự án nào đang chậm tiến độ?”, “Tổng công nợ phải trả theo nhà cung cấp”, “Lập đề nghị mua 2 tấn thép cho dự án X”." />
                  ) : <>
                    {detail?.messages.map(m => (
                      <div key={m.id} className={cx('flex', m.role === 'USER' ? 'justify-end' : 'justify-start')}>
                        <div className={cx('max-w-[85%] rounded-2xl px-4 py-2.5 text-sm', m.role === 'USER' ? 'bg-primary text-white' : 'bg-slate-100 text-ink')}>
                          <p className="whitespace-pre-wrap break-words">{m.content}</p>
                          {m.tools.length > 0 && (
                            <p className="mt-1.5 flex flex-wrap items-center gap-1 text-xs text-ink-muted"><Wrench className="h-3 w-3" aria-hidden />Đã tra cứu: {m.tools.map(t => aiTool[t] ?? t).join(', ')}</p>
                          )}
                        </div>
                      </div>
                    ))}
                    {pending && <>
                      <div className="flex justify-end"><div className="max-w-[85%] rounded-2xl bg-primary px-4 py-2.5 text-sm text-white"><p className="whitespace-pre-wrap">{pending}</p></div></div>
                      <div className="flex items-center gap-2 text-sm text-ink-muted"><Spinner className="h-4 w-4" />Trợ lý đang tra cứu…</div>
                    </>}
                    {detail && detail.proposals.length > 0 && (
                      <section aria-label="Đề xuất trong hội thoại" className="space-y-3 pt-2">
                        {detail.proposals.map(p => <ProposalCard key={p.id} p={p} onChanged={updateProposal} />)}
                      </section>
                    )}
                  </>}
              <div ref={endRef} />
            </div>
            <div className="border-t border-line p-3">
              {err && <Alert tone="danger" className="mb-2">{err}</Alert>}
              {blocked && <Alert tone="warning" className="mb-2">{blocked}</Alert>}
              {conversationId == null && (
                <div className="mb-2 max-w-xs"><Field label="Loại trợ lý"><Select value={agent} onChange={e => setAgent(e.target.value)}>
                  {Object.entries(aiAgentType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field></div>
              )}
              <form className="flex items-end gap-2" onSubmit={e => { e.preventDefault(); void send(); }}>
                <div className="flex-1">
                  <label htmlFor="ai-input" className="sr-only">Câu hỏi cho trợ lý</label>
                  <Textarea id="ai-input" rows={2} maxLength={4000} value={text} disabled={!!blocked} placeholder="Nhập câu hỏi… (Enter để gửi, Shift+Enter xuống dòng)"
                    onChange={e => setText(e.target.value)} onKeyDown={e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); void send(); } }} />
                </div>
                <Button type="submit" icon={<Send className="h-4 w-4" />} loading={sending} disabled={!text.trim() || !!blocked}>Gửi</Button>
              </form>
              <div className="mt-2 flex items-center justify-between text-xs text-ink-muted">
                <span className="flex items-center gap-1"><ShieldCheck className="h-3.5 w-3.5" aria-hidden />Dữ liệu gửi tới nhà cung cấp AI chỉ gồm phần bạn được phép xem.</span>
                {detail && <IconButton label="Xóa hội thoại khỏi danh sách" onClick={() => setRemoving(true)} className="h-8 w-8"><Trash2 className="h-4 w-4" /></IconButton>}
              </div>
            </div>
          </Card>
        </div>
      </div>
      <ConfirmDialog open={removing} onClose={() => setRemoving(false)} title="Xóa hội thoại" confirmLabel="Xóa" tone="danger"
        message="Hội thoại sẽ bị ẩn khỏi danh sách. Nhật ký sử dụng và các đề xuất đã xử lý vẫn được lưu để kiểm tra."
        onConfirm={async () => { await aiApi.removeConversation(conversationId!); void qc.invalidateQueries({ queryKey: ['ai-conversations'] }); nav('/ai'); }} />
    </>
  );
}

/** Queue of proposals: the user's own, or the whole company's for holders of ai.action.confirm. */
export function ProposalsPage() {
  const { params, update } = useListState();
  const status = params.status ?? 'PROPOSED';
  const q = useQuery({ queryKey: ['ai-proposals', params], queryFn: () => aiApi.proposals({ ...params, status: status === 'ALL' ? undefined : status }), placeholderData: keepPreviousData });
  const [open, setOpen] = useState<Proposal>();
  const columns: Column<Proposal>[] = [
    { key: 'title', header: 'Đề xuất', cell: p => <div><p className="font-medium text-ink">{p.title}</p><p className="text-xs text-ink-muted">{proposalAction[p.actionType] ?? p.actionType}</p></div> },
    { key: 'by', header: 'Người hỏi', cell: p => p.requestedByName ?? '—', hideBelow: 'md' },
    { key: 'at', header: 'Thời điểm', cell: p => fmtDateTime(p.createdAt), hideBelow: 'lg' },
    { key: 'status', header: 'Trạng thái', cell: p => <LabelBadge map={proposalStatus} status={p.status} /> },
  ];
  return (
    <>
      <PageHeader title="Đề xuất của trợ lý AI" subtitle="Trợ lý chỉ đề xuất; chứng từ chỉ được tạo khi người có quyền xác nhận, và luôn ở trạng thái nháp." />
      <div className="mb-3 max-w-xs">
        <Field label="Trạng thái"><Select value={status} onChange={e => update({ status: e.target.value })}>
          <option value="ALL">Tất cả</option>{Object.entries(proposalStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
      </div>
      <DataTable caption="Đề xuất của trợ lý" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={p => p.id}
        onRowClick={setOpen} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
        empty={<EmptyState icon={<Bot className="h-6 w-6" />} title="Không có đề xuất" />}
        mobileCard={p => <div><p className="font-medium text-ink">{p.title}</p><p className="text-xs text-ink-muted">{p.requestedByName} · {fmtDateTime(p.createdAt)}</p><div className="mt-1"><LabelBadge map={proposalStatus} status={p.status} /></div></div>} />
      {open && (
        <div className="mt-4">
          <ProposalCard p={open} onChanged={setOpen} />
          {open.conversationId && <p className="mt-2 text-sm text-ink-muted">Đề xuất trong một hội thoại của {open.requestedByName ?? 'người dùng'}.</p>}
        </div>
      )}
    </>
  );
}
