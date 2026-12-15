import { useEffect, useLayoutEffect, useMemo, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, CheckCircle2, Edit3, Lock, Plus, Send, Trash2, UserCog, Users } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { EntityPicker, ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { materialApi } from '../../services/commercialApi';
import { projectApi } from '../../services/api';
import { planApi, poApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { MyPurchaseTask, PurchasePlanCandidate, PurchasePlanDetail, PurchasePlanLineDto, PurchasePlanListItem } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, fmtNumber } from '../../utils/format';
import { planMethod, planProgress, purchasePlanStatus } from '../../utils/labels';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

/** Internal user search for buyer assignment (names only; requires pur.order.manage). */
export function BuyerPicker(p: { value: number | null; valueLabel?: string | null; onChange: (id: number | null, label: string | null) => void; id?: string; invalid?: boolean; 'aria-describedby'?: string }) {
  return <EntityPicker {...p} onChange={(id, label) => p.onChange(id, label)} queryKey="buyer" placeholder="Tìm nhân viên mua hàng…" emptyText="Không tìm thấy nhân viên"
    search={async q => (await planApi.buyers(q)).map(u => ({ id: u.id, label: u.fullName, sub: u.username }))} />;
}

/** Framework (price-list) contracts in force, for the FRAMEWORK purchasing method. */
function useFrameworks(enabled: boolean) {
  return useQuery({ queryKey: ['framework-contracts', 'all'], queryFn: () => poApi.frameworkContracts(null, null), enabled, staleTime: 60_000 });
}

// ------------------------------------------------------------------ list
export default function PurchasePlanListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const [rules, setRules] = useState(false);
  const q = useQuery({ queryKey: ['purchase-plans', params], queryFn: () => planApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<PurchasePlanListItem>[] = [
    { key: 'no', header: 'Số', sortKey: 'planNo', cell: r => <div className="max-w-xs"><p className="font-medium text-primary">{r.planNo}</p>{r.title && <p className="truncate text-xs text-ink-muted">{r.title}</p>}</div> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => <div className="max-w-xs"><p className="truncate">{r.projectName}</p><p className="text-xs text-ink-muted">{r.projectCode}</p></div>, hideBelow: 'md' },
    { key: 'period', header: 'Thời gian', sortKey: 'periodFrom', cell: r => <span className="whitespace-nowrap">{fmtDate(r.periodFrom)} – {fmtDate(r.periodTo)}</span>, hideBelow: 'lg' },
    { key: 'lines', header: 'Tiến độ', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{r.doneLines}/{r.lines} dòng · {r.buyers} người mua</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={purchasePlanStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Kế hoạch mua hàng" subtitle="Từ phiếu yêu cầu vật tư đã duyệt, phân bổ từng dòng cho nhân viên phòng vật tư theo loại vật tư và cách mua (mời báo giá, theo hợp đồng nguyên tắc, mua trực tiếp)."
        actions={<Can perm={P.pur.orderManage}>
          <Button variant="secondary" icon={<UserCog className="h-4 w-4" />} onClick={() => setRules(true)}>Người mua theo nhóm vật tư</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/purchase-plans/new')}>Lập kế hoạch</Button>
        </Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tiêu đề, dự án…" label="Tìm kế hoạch mua hàng" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(purchasePlanStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} kế hoạch</p>}
        </div>
        <DataTable caption="Danh sách kế hoạch mua hàng" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/purchase-plans/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.planNo}</p><LabelBadge map={purchasePlanStatus} status={r.status} /></div>
              <p className="truncate text-xs text-ink-muted">{r.title ?? r.projectName} · {r.projectCode}</p>
              <p className="mt-1 text-sm tabular-nums">{r.doneLines}/{r.lines} dòng đã đặt hàng</p>
            </div>
          )} />
      </Card>
      <BuyerRulesDialog open={rules} onClose={() => setRules(false)} />
    </>
  );
}

// ------------------------------------------------------------------ buyer rules
export function BuyerRulesDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const rules = useQuery({ queryKey: ['buyer-rules'], queryFn: planApi.rules, enabled: open });
  const catalog = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, enabled: open, staleTime: 300_000 });
  const [f, setF] = useState({ categoryId: '', buyerId: null as number | null, buyerLabel: null as string | null });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ categoryId: '', buyerId: null, buyerLabel: null }); setErr(undefined); } }, [open]);
  const save = async () => {
    if (!f.categoryId || !f.buyerId) { setErr('Chọn nhóm vật tư và nhân viên.'); return; }
    setBusy(true); setErr(undefined);
    try {
      qc.setQueryData(['buyer-rules'], await planApi.setRule({ categoryId: Number(f.categoryId), buyerUserId: f.buyerId }));
      setF({ categoryId: '', buyerId: null, buyerLabel: null }); toast.success('Đã lưu người mua mặc định.');
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const remove = async (id: number) => {
    try { qc.setQueryData(['buyer-rules'], await planApi.deleteRule(id)); } catch (e) { toast.error(e); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Người mua mặc định theo nhóm vật tư"
      description="Khi lập kế hoạch, dòng vật tư thuộc nhóm nào được gợi ý giao cho nhân viên phụ trách nhóm đó. Người lập kế hoạch vẫn đổi được từng dòng."
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-3 sm:grid-cols-12">
        <Field label="Nhóm vật tư" className="sm:col-span-5">
          <Select value={f.categoryId} onChange={e => setF({ ...f, categoryId: e.target.value })}><option value="">— Chọn —</option>{catalog.data?.categories.map(c => <option key={c.id} value={c.id}>{c.categoryCode} – {c.categoryName}</option>)}</Select>
        </Field>
        <Field label="Nhân viên mua" className="sm:col-span-5"><BuyerPicker value={f.buyerId} valueLabel={f.buyerLabel} onChange={(id, l) => setF({ ...f, buyerId: id, buyerLabel: l })} /></Field>
        <div className="flex items-end sm:col-span-2"><Button loading={busy} onClick={save} className="w-full">Lưu</Button></div>
      </div>
      <div className="mt-4">
        {rules.isLoading ? <PageLoader /> : rules.error ? <ErrorState error={rules.error} onRetry={() => rules.refetch()} /> : !rules.data?.length ? <EmptyState title="Chưa có quy tắc" description="Thêm nhóm vật tư và nhân viên phụ trách ở trên." /> : (
          <ul className="divide-y divide-line rounded-lg border border-line">{rules.data.map(r => (
            <li key={r.id} className="flex items-center gap-3 px-3 py-2 text-sm">
              <span className="min-w-0 flex-1"><span className="font-mono text-xs">{r.categoryCode}</span> {r.categoryName}</span>
              <span className="font-medium">{r.buyerName}</span>
              <IconButton label={`Xóa quy tắc ${r.categoryName}`} onClick={() => remove(r.id)}><Trash2 className="h-4 w-4" /></IconButton>
            </li>))}</ul>
        )}
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ form (create / edit)
interface Row { prLineId: number; selected: boolean; buyerId: number | null; buyerLabel: string | null; method: string; contractId: string; plannedDate: string; note: string; c: PurchasePlanCandidate }

export function PurchasePlanFormPage() {
  const routeId = useParams().id;
  const editId = routeId ? Number(routeId) : null;
  const [sp] = useSearchParams();
  const nav = useNavigate();
  const qc = useQueryClient();
  const existing = useQuery({ queryKey: ['purchase-plan', editId], queryFn: () => planApi.get(editId!), enabled: editId != null });
  const plan = existing.data;
  const [head, setHead] = useState({ projectId: sp.get('projectId') ? Number(sp.get('projectId')) : null as number | null, projectLabel: null as string | null, title: '', from: today(), to: '', note: '' });
  const [rows, setRows] = useState<Row[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const prFilter = sp.get('prId') ? Number(sp.get('prId')) : null;
  useCrumb(editId ? `/purchase-plans/${editId}` : '/purchase-plans/new', editId ? plan?.planNo : 'Lập kế hoạch');

  useEffect(() => {
    if (plan) setHead({ projectId: plan.projectId, projectLabel: `${plan.projectCode} – ${plan.projectName}`, title: plan.title ?? '', from: plan.periodFrom, to: plan.periodTo, note: plan.note ?? '' });
  }, [plan]);
  const candidates = useQuery({ queryKey: ['plan-candidates', head.projectId, editId], queryFn: () => planApi.candidates(head.projectId!, editId), enabled: head.projectId != null && (editId == null || !!plan) });
  const frameworks = useFrameworks(true);
  // opened from a request (?projectId=): show the project's name, not its id
  const presetProject = useQuery({ queryKey: ['project', head.projectId], queryFn: () => projectApi.get(head.projectId!), enabled: head.projectId != null && !head.projectLabel && !editId });
  useEffect(() => {
    const pj = presetProject.data;
    if (pj) setHead(h => (h.projectId === pj.id && !h.projectLabel ? { ...h, projectLabel: `${pj.projectCode} – ${pj.projectName}` } : h));
  }, [presetProject.data]);

  useEffect(() => {
    if (!candidates.data) return;
    const inPlan = new Map((plan?.lines ?? []).map(l => [l.prLineId, l]));
    const planRows: Row[] = (plan?.lines ?? []).filter(l => l.prLineId != null).map(l => ({
      prLineId: l.prLineId!, selected: true, buyerId: l.buyerUserId, buyerLabel: l.buyerName, method: l.method ?? '', contractId: l.contractId ? String(l.contractId) : '', plannedDate: l.plannedDate ?? '', note: l.note ?? '',
      c: { prLineId: l.prLineId!, prId: l.prId ?? 0, prNo: l.prNo ?? '', materialId: l.materialId, materialCode: l.materialCode, materialName: l.materialName, categoryId: null, categoryName: l.categoryName,
        uomCode: l.uomCode, remainingQuantity: l.quantity, requiredDate: l.plannedDate, suggestedBuyerUserId: null, suggestedBuyerName: null },
    }));
    const fresh: Row[] = candidates.data.filter(c => !inPlan.has(c.prLineId)).map(c => ({
      prLineId: c.prLineId, selected: editId == null && (prFilter == null || c.prId === prFilter), buyerId: c.suggestedBuyerUserId, buyerLabel: c.suggestedBuyerName,
      method: '', contractId: '', plannedDate: c.requiredDate ?? '', note: '', c,
    }));
    setRows([...planRows, ...fresh]);
  }, [candidates.data, plan, editId, prFilter]);

  const selected = rows.filter(r => r.selected);
  const upd = (id: number, p: Partial<Row>) => setRows(rs => rs.map(r => (r.prLineId === id ? { ...r, ...p } : r)));
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!head.projectId) fe.projectId = 'Chọn dự án.';
    if (selected.length === 0) fe.lines = 'Chọn ít nhất một dòng vật tư.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        projectId: head.projectId!, title: head.title.trim() || null, periodFrom: head.from || null, periodTo: head.to || null, note: head.note.trim() || null, rowVersion: plan?.rowVersion ?? null,
        lines: selected.map(r => ({ prLineId: r.prLineId, buyerUserId: r.buyerId, method: r.method || null, contractId: r.method === 'FRAMEWORK' && r.contractId ? Number(r.contractId) : null, plannedDate: r.plannedDate || null, note: r.note.trim() || null })),
      };
      const saved = editId ? await planApi.update(editId, body) : await planApi.create(body);
      qc.setQueryData(['purchase-plan', saved.id], saved); qc.invalidateQueries({ queryKey: ['purchase-plans'] });
      toast.success(editId ? 'Đã cập nhật kế hoạch.' : `Đã lập ${saved.planNo}.`); nav(`/purchase-plans/${saved.id}`);
    } catch (e) {
      if (e instanceof HttpError) {
        // server indexes lines in the order sent: map lines[n].x back to the selected row's prLineId
        const mapped: Record<string, string> = { _: e.message };
        for (const [k, v] of Object.entries(e.fieldErrors ?? {})) {
          const m = /^lines\[(\d+)\]\.?(.*)$/.exec(k);
          if (m && selected[Number(m[1])]) mapped[`${selected[Number(m[1])]!.prLineId}.${m[2] ? m[2].charAt(0).toLowerCase() + m[2].slice(1) : 'line'}`] = v; else mapped[k] = v;
        }
        setErrs(mapped);
      } else toast.error(e);
    } finally { setBusy(false); }
  };

  if (editId && existing.isLoading) return <PageLoader />;
  if (editId && (existing.error || !plan)) return <ErrorState error={existing.error} onRetry={() => existing.refetch()} />;
  if (plan && plan.status !== 'DRAFT') return <Alert tone="warning">Chỉ sửa được kế hoạch nháp. <Link to={`/purchase-plans/${plan.id}`} className="font-medium underline">Về kế hoạch</Link></Alert>;
  return (
    <>
      <PageHeader title={plan ? `Sửa ${plan.planNo}` : 'Lập kế hoạch mua hàng'} subtitle="Chọn các dòng của phiếu yêu cầu vật tư đã duyệt, giao người mua và cách mua. Khối lượng là phần còn lại chưa đặt hàng; mỗi dòng chỉ nằm trong một kế hoạch đang mở."
        actions={<><Button variant="secondary" onClick={() => nav(plan ? `/purchase-plans/${plan.id}` : '/purchase-plans')}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>} />
      {errs._ && <Alert tone="danger" className="mb-4">{errs._}</Alert>}
      <Card className="mb-4"><CardBody>
        <div className="grid gap-4 sm:grid-cols-6">
          <Field label="Dự án" required className="sm:col-span-3" error={errs.projectId}>
            {plan ? <Input value={head.projectLabel ?? ''} disabled /> : <ProjectPicker openOnly value={head.projectId} valueLabel={head.projectLabel} onChange={(id, l) => setHead({ ...head, projectId: id, projectLabel: l })} />}
          </Field>
          <Field label="Tiêu đề" className="sm:col-span-3" error={errs.title}><Input value={head.title} maxLength={255} onChange={e => setHead({ ...head, title: e.target.value })} placeholder="VD: Vật tư phần thân tháng 1" /></Field>
          <Field label="Từ ngày" className="sm:col-span-2" error={errs.periodFrom}><Input type="date" value={head.from} onChange={e => setHead({ ...head, from: e.target.value })} /></Field>
          <Field label="Đến ngày" className="sm:col-span-2" error={errs.periodTo} hint="Bỏ trống: theo ngày cần muộn nhất"><Input type="date" value={head.to} onChange={e => setHead({ ...head, to: e.target.value })} /></Field>
          <Field label="Ghi chú" className="sm:col-span-6" error={errs.note}><Textarea value={head.note} maxLength={1000} onChange={e => setHead({ ...head, note: e.target.value })} /></Field>
        </div>
      </CardBody></Card>
      <Card>
        <CardHeader title={`Dòng vật tư cần mua (${selected.length}/${rows.length} được chọn)`} subtitle="Người mua được gợi ý theo nhóm vật tư. Có thể để trống khi lưu nháp; bắt buộc đủ khi ban hành." />
        {errs.lines && <Alert tone="danger" className="mx-4 mb-3">{errs.lines}</Alert>}
        {!head.projectId ? <EmptyState title="Chọn dự án để xem các dòng vật tư cần mua" /> : candidates.isLoading ? <PageLoader /> : candidates.error ? <ErrorState error={candidates.error} onRetry={() => candidates.refetch()} /> : rows.length === 0 ? (
          <EmptyState title="Không có dòng vật tư cần mua" description="Mọi dòng của phiếu yêu cầu đã duyệt đã được đặt hàng hoặc đã nằm trong kế hoạch khác." />
        ) : (
          <ul className="divide-y divide-line">{rows.map(r => {
            const e = (k: string) => errs[`${r.prLineId}.${k}`];
            return (
              <li key={r.prLineId} className={r.selected ? 'bg-primary-soft/30 px-4 py-3' : 'px-4 py-3'}>
                <label className="flex items-start gap-3 text-sm">
                  <input type="checkbox" className="mt-0.5 h-4 w-4" checked={r.selected} onChange={ev => upd(r.prLineId, { selected: ev.target.checked })} aria-label={`Chọn ${r.c.materialName} – ${r.c.prNo}`} />
                  <span className="min-w-0 flex-1">
                    <span className="font-mono text-xs">{r.c.materialCode}</span> <span className="font-medium">{r.c.materialName}</span>
                    <span className="block text-xs text-ink-muted">{r.c.prNo} · {r.c.categoryName ?? 'Chưa phân nhóm'} · cần {fmtNumber(r.c.remainingQuantity)} {r.c.uomCode}{r.c.requiredDate ? ` trước ${fmtDate(r.c.requiredDate)}` : ''}</span>
                  </span>
                </label>
                {e('line') && <p className="ml-7 mt-1 text-sm text-danger">{e('line')}</p>}
                {r.selected && (
                  <div className="ml-7 mt-2 grid gap-2 sm:grid-cols-12">
                    <Field label="Người mua" className="sm:col-span-4" error={e('buyerUserId')}><BuyerPicker value={r.buyerId} valueLabel={r.buyerLabel} onChange={(id, l) => upd(r.prLineId, { buyerId: id, buyerLabel: l })} /></Field>
                    <Field label="Cách mua" className="sm:col-span-3" error={e('method')}>
                      <Select value={r.method} onChange={ev => upd(r.prLineId, { method: ev.target.value, contractId: '' })}><option value="">— Chưa chọn —</option>{Object.entries(planMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
                    </Field>
                    {r.method === 'FRAMEWORK' ? (
                      <Field label="Hợp đồng nguyên tắc" className="sm:col-span-3" error={e('contractId')}>
                        <Select value={r.contractId} onChange={ev => upd(r.prLineId, { contractId: ev.target.value })}><option value="">— Chọn —</option>
                          {frameworks.data?.filter(fc => fc.items.some(i => i.materialId === r.c.materialId)).map(fc => <option key={fc.id} value={fc.id}>{fc.contractNo} – {fc.partnerName}</option>)}</Select>
                      </Field>
                    ) : <div className="hidden sm:col-span-3 sm:block" />}
                    <Field label="Ngày cần mua xong" className="sm:col-span-2" error={e('plannedDate')}><Input type="date" value={r.plannedDate} onChange={ev => upd(r.prLineId, { plannedDate: ev.target.value })} /></Field>
                  </div>
                )}
              </li>);
          })}</ul>
        )}
      </Card>
    </>
  );
}

// ------------------------------------------------------------------ detail
function AssignDialog({ plan, line, open, onClose, onSaved }: { plan: PurchasePlanDetail; line: PurchasePlanLineDto | null; open: boolean; onClose: () => void; onSaved: (p: PurchasePlanDetail) => void }) {
  const frameworks = useFrameworks(open);
  const [f, setF] = useState({ buyerId: null as number | null, buyerLabel: null as string | null, method: '', contractId: '', plannedDate: '', note: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (open && line) { setErrs({}); setF({ buyerId: line.buyerUserId, buyerLabel: line.buyerName, method: line.method ?? '', contractId: line.contractId ? String(line.contractId) : '', plannedDate: line.plannedDate ?? '', note: line.note ?? '' }); }
  }, [open, line]);
  if (!line) return null;
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      onSaved(await planApi.assign(plan.id, line.id, { buyerUserId: f.buyerId, method: f.method || null, contractId: f.method === 'FRAMEWORK' && f.contractId ? Number(f.contractId) : null, plannedDate: f.plannedDate || null, note: f.note.trim() || null }));
      toast.success('Đã phân công.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title={`Phân công: ${line.materialName}`} description={plan.status === 'APPROVED' ? 'Kế hoạch đã ban hành: người mua mới nhận thông báo ngay.' : undefined}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="space-y-4">
        <Field label="Người mua" error={errs.buyerUserId}><BuyerPicker value={f.buyerId} valueLabel={f.buyerLabel} onChange={(id, l) => setF({ ...f, buyerId: id, buyerLabel: l })} /></Field>
        <Field label="Cách mua" error={errs.method}><Select value={f.method} onChange={e => setF({ ...f, method: e.target.value, contractId: '' })}><option value="">— Chưa chọn —</option>{Object.entries(planMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {f.method === 'FRAMEWORK' && (
          <Field label="Hợp đồng nguyên tắc" error={errs.contractId}>
            <Select value={f.contractId} onChange={e => setF({ ...f, contractId: e.target.value })}><option value="">— Chọn —</option>
              {frameworks.data?.filter(fc => fc.items.some(i => i.materialId === line.materialId)).map(fc => <option key={fc.id} value={fc.id}>{fc.contractNo} – {fc.partnerName}</option>)}</Select>
          </Field>)}
        <Field label="Ngày cần mua xong" error={errs.plannedDate}><Input type="date" value={f.plannedDate} onChange={e => setF({ ...f, plannedDate: e.target.value })} /></Field>
        <Field label="Ghi chú" error={errs.note}><Input value={f.note} maxLength={500} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function PurchasePlanDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['purchase-plan', id], queryFn: () => planApi.get(id) });
  const canManage = useCan(P.pur.orderManage);
  const [dlg, setDlg] = useState<null | 'issue' | 'close' | 'cancel'>(null);
  const [assign, setAssign] = useState<PurchasePlanLineDto | null>(null);
  useCrumb(`/purchase-plans/${id}`, q.data?.planNo);
  const byBuyer = useMemo(() => {
    const m = new Map<string, number>();
    for (const l of q.data?.lines ?? []) m.set(l.buyerName ?? 'Chưa giao', (m.get(l.buyerName ?? 'Chưa giao') ?? 0) + 1);
    return [...m.entries()];
  }, [q.data]);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const plan = q.data;
  const set = (d: PurchasePlanDetail) => { qc.setQueryData(['purchase-plan', id], d); qc.invalidateQueries({ queryKey: ['purchase-plans'] }); qc.invalidateQueries({ queryKey: ['my-purchase-tasks'] }); };
  const open = plan.status === 'DRAFT' || plan.status === 'APPROVED';
  const unassigned = plan.lines.filter(l => !l.buyerUserId || !l.method).length;
  const done = plan.lines.filter(l => l.progress === 'DONE').length;
  return (
    <>
      <PageHeader title={`Kế hoạch mua hàng ${plan.planNo}`} meta={<><LabelBadge map={purchasePlanStatus} status={plan.status} dot /><span className="text-sm text-ink-muted">{fmtDate(plan.periodFrom)} – {fmtDate(plan.periodTo)}</span></>}
        subtitle={<>{plan.title && <>{plan.title} · </>}Dự án <Link to={`/projects/${plan.projectId}`} className="font-medium text-primary hover:underline">{plan.projectCode} – {plan.projectName}</Link></>}
        actions={canManage && <>
          {plan.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/purchase-plans/${plan.id}/edit`)}>Sửa</Button>
            <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('issue')}>Ban hành</Button></>}
          {plan.status === 'APPROVED' && <Button variant="secondary" icon={<Lock className="h-4 w-4" />} onClick={() => setDlg('close')}>Đóng kế hoạch</Button>}
          {open && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>}
        </>} />
      {plan.status === 'DRAFT' && unassigned > 0 && <Alert tone="warning" className="mb-4">{unassigned} dòng chưa đủ người mua và cách mua – cần phân công trước khi ban hành.</Alert>}
      <Card className="mb-4"><CardBody>
        <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Info label="Tiến độ">{done}/{plan.lines.length} dòng đã đặt hàng</Info>
          <Info label="Người mua">{byBuyer.map(([n, c]) => `${n} (${c})`).join(', ')}</Info>
          <Info label="Ban hành">{plan.issuedAt ? `${fmtDate(plan.issuedAt)} · ${plan.issuedByName ?? ''}` : null}</Info>
          <Info label="Người lập">{plan.createdByName}</Info>
        </dl>
        {plan.note && <p className="mt-4 whitespace-pre-line border-t border-line pt-3 text-sm">{plan.note}</p>}
      </CardBody></Card>
      {/* relative: keeps the sr-only header inside the scroll box on narrow screens */}
      <Card><div className="relative overflow-x-auto"><table className="w-full text-left text-sm">
        <caption className="sr-only">Dòng kế hoạch mua hàng</caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2">Phiếu YC</th><th className="px-4 py-2 text-right">Khối lượng</th>
          <th className="px-4 py-2">Người mua</th><th className="px-4 py-2">Cách mua</th><th className="px-4 py-2">Hạn</th><th className="px-4 py-2">Tiến độ</th><th className="px-4 py-2"><span className="sr-only">Thao tác</span></th></tr></thead>
        <tbody className="divide-y divide-line">{plan.lines.map(l => (
          <tr key={l.id}>
            <td className="px-4 py-2">{l.lineNo}</td>
            <td className="px-4 py-2"><span className="font-mono text-xs">{l.materialCode}</span> {l.materialName}{l.categoryName && <span className="block text-xs text-ink-muted">{l.categoryName}</span>}</td>
            <td className="px-4 py-2">{l.prId ? <Link to={`/purchase-requests/${l.prId}`} className="text-primary hover:underline">{l.prNo}</Link> : '—'}</td>
            <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}{l.orderedQuantity > 0 && <span className="block text-xs text-ink-muted">đã đặt {fmtNumber(l.orderedQuantity)}</span>}</td>
            <td className="px-4 py-2">{l.buyerName ?? <span className="text-ink-muted">Chưa giao</span>}</td>
            <td className="px-4 py-2">{l.method ? planMethod[l.method] : '—'}{l.contractNo && <Link to={`/contracts/${l.contractId}`} className="block text-xs text-primary hover:underline">{l.contractNo}</Link>}</td>
            <td className="whitespace-nowrap px-4 py-2">{fmtDate(l.plannedDate)}</td>
            <td className="px-4 py-2"><LabelBadge map={planProgress} status={l.progress} /></td>
            <td className="px-4 py-2 text-right">{canManage && open && l.progress !== 'DONE' && <Button size="sm" variant="ghost" icon={<Users className="h-4 w-4" />} onClick={() => setAssign(l)}>Phân công</Button>}</td>
          </tr>))}</tbody>
      </table></div></Card>
      <AssignDialog plan={plan} line={assign} open={assign != null} onClose={() => setAssign(null)} onSaved={set} />
      <ConfirmDialog open={dlg === 'issue'} onClose={() => setDlg(null)} title="Ban hành kế hoạch" confirmLabel="Ban hành"
        message="Mỗi nhân viên được giao nhận thông báo và thấy các dòng của mình ở 'Việc mua hàng của tôi'. Sau khi ban hành vẫn đổi được người mua từng dòng."
        onConfirm={async () => { set(await planApi.issue(id)); toast.success('Đã ban hành và thông báo cho người mua.'); }} />
      <ConfirmDialog open={dlg === 'close'} onClose={() => setDlg(null)} title="Đóng kế hoạch" confirmLabel="Đóng"
        message="Các dòng chưa mua xong được trả lại để đưa vào kế hoạch khác. Đơn hàng đã lập không bị ảnh hưởng."
        onConfirm={async () => { set(await planApi.close(id)); toast.success('Đã đóng kế hoạch.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy kế hoạch" confirmLabel="Hủy kế hoạch" tone="danger" requireReason
        message="Kế hoạch chuyển sang Đã hủy (không xóa); người mua được thông báo; các dòng vật tư được trả lại để lập kế hoạch khác."
        onConfirm={async r => { set(await planApi.cancel(id, r)); toast.success('Đã hủy kế hoạch.'); }} />
    </>
  );
}

// ------------------------------------------------------------------ my tasks
export function MyPurchaseTasksPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const openOnly = params.openOnly !== 'false';
  const q = useQuery({ queryKey: ['my-purchase-tasks', params], queryFn: () => planApi.myTasks({ ...params, openOnly }), placeholderData: keepPreviousData });
  const columns: Column<MyPurchaseTask>[] = [
    { key: 'mat', header: 'Vật tư', cell: r => <div className="max-w-xs"><p className="font-medium"><span className="font-mono text-xs">{r.materialCode}</span> {r.materialName}</p><p className="text-xs text-ink-muted">{r.projectCode} · {r.planNo}</p></div> },
    { key: 'qty', header: 'Khối lượng', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtNumber(r.quantity)} {r.uomCode}{r.orderedQuantity > 0 && <span className="block text-xs text-ink-muted">đã đặt {fmtNumber(r.orderedQuantity)}</span>}</span> },
    { key: 'method', header: 'Cách mua', cell: r => <span>{r.method ? planMethod[r.method] : '—'}{r.contractNo && <span className="block text-xs text-ink-muted">{r.contractNo}</span>}</span>, hideBelow: 'md' },
    { key: 'due', header: 'Hạn', cell: r => <span className={r.isOverdue ? 'font-medium text-danger' : ''}>{fmtDate(r.plannedDate)}{r.isOverdue && ' (quá hạn)'}</span>, hideBelow: 'md' },
    { key: 'st', header: 'Tiến độ', cell: r => <LabelBadge map={planProgress} status={r.progress} /> },
  ];
  return (
    <>
      <PageHeader title="Việc mua hàng của tôi" subtitle="Các dòng vật tư được giao cho bạn trong kế hoạch mua hàng đã ban hành. Mở phiếu yêu cầu để mời báo giá hoặc lập đơn hàng (theo hợp đồng nguyên tắc nếu được giao)." />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm vật tư, phiếu, dự án…" label="Tìm việc mua hàng" />
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" className="h-4 w-4" checked={!openOnly} onChange={e => update({ openOnly: e.target.checked ? 'false' : '' })} />Hiện cả dòng đã đặt hàng xong</label>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} dòng</p>}
        </div>
        <DataTable caption="Việc mua hàng của tôi" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.planLineId}
          onRowClick={r => nav(r.prId ? `/purchase-requests/${r.prId}` : `/purchase-plans/${r.planId}`)}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<CheckCircle2 className="h-6 w-6" />} title="Không có việc mua hàng đang mở" />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.materialName}</p><LabelBadge map={planProgress} status={r.progress} /></div>
              <p className="truncate text-xs text-ink-muted">{r.projectCode} · {r.prNo} · {fmtNumber(r.quantity)} {r.uomCode}</p>
              <p className={r.isOverdue ? 'mt-1 text-sm text-danger' : 'mt-1 text-sm'}>Hạn {fmtDate(r.plannedDate)}</p>
            </div>
          )} />
      </Card>
    </>
  );
}
