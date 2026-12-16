import { useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ChevronDown, ChevronRight, Download, Pause, Pencil, Play, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { SearchBox } from '../../components/SearchBox';
import { useCan } from '../../hooks/usePermission';
import { boqApi, materialApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { CostCodeDto, CostCodeInput } from '../../types/commercial';
import { P } from '../../types/permissions';
import { allocationRule, costBehavior, costElement, costVariability } from '../../utils/labels';
import { fold } from '../../layouts/navigation';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

export interface CbsRow { node: CostCodeDto; level: number; hasChildren: boolean }

/** Depth-first rows of the CBS tree (siblings by display order, then code). Orphans (parent deleted) are shown at the top level. */
export function cbsRows(codes: CostCodeDto[], collapsed: Set<number> = new Set()): CbsRow[] {
  const ids = new Set(codes.map(c => c.id));
  const kids = new Map<number | null, CostCodeDto[]>();
  for (const c of codes) {
    const p = c.parentId != null && ids.has(c.parentId) ? c.parentId : null;
    kids.set(p, [...(kids.get(p) ?? []), c]);
  }
  const order = (a: CostCodeDto, b: CostCodeDto) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.costCode.localeCompare(b.costCode);
  const out: CbsRow[] = [];
  const walk = (parent: number | null, level: number) => {
    for (const c of (kids.get(parent) ?? []).sort(order)) {
      const hasChildren = (kids.get(c.id)?.length ?? 0) > 0;
      out.push({ node: c, level, hasChildren });
      if (hasChildren && !collapsed.has(c.id) && level < 50) walk(c.id, level + 1);
    }
  };
  walk(null, 0);
  return out;
}

const blank = (parentId: number | null, parent?: CostCodeDto): CostCodeInput => ({
  costCode: parent ? parent.costCode + '.' : '', costName: '', parentId, costElement: parent?.costElement ?? 'MATERIAL', description: null,
  costBehavior: parent?.costBehavior ?? 'DIRECT', variability: parent?.variability ?? 'VARIABLE', defaultUomId: null,
  allocationRule: parent?.allocationRule ?? 'NONE', isTimeRelated: parent?.isTimeRelated ?? false, sortOrder: 0,
});

function CostCodeDialog({ editing, initial, codes, onClose, onSaved }: {
  editing: CostCodeDto | null; initial: CostCodeInput; codes: CostCodeDto[]; onClose: () => void; onSaved: () => void;
}) {
  const [f, setF] = useState<CostCodeInput>(initial);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [fieldErr, setFieldErr] = useState<Record<string, string>>({});
  const uoms = useQuery({ queryKey: ['materials', 'catalog'], queryFn: materialApi.catalog, retry: false });
  const set = <K extends keyof CostCodeInput>(k: K, v: CostCodeInput[K]) => setF(s => ({ ...s, [k]: v }));
  // a node cannot move under itself or one of its descendants (the server checks it too)
  const blocked = useMemo(() => {
    const b = new Set<number>();
    if (!editing) return b;
    b.add(editing.id);
    let grew = true;
    while (grew) { grew = false; for (const c of codes) if (c.parentId != null && b.has(c.parentId) && !b.has(c.id)) { b.add(c.id); grew = true; } }
    return b;
  }, [codes, editing]);
  const parents = cbsRows(codes).filter(r => r.node.isActive && !blocked.has(r.node.id));
  const fe = (k: string) => fieldErr[k];

  const save = async () => {
    setBusy(true); setErr(undefined); setFieldErr({});
    try {
      const body = { ...f, costCode: f.costCode.trim(), costName: f.costName.trim(), description: f.description?.trim() || null };
      if (editing) await boqApi.updateCostCode(editing.id, { ...body, rowVersion: editing.rowVersion });
      else await boqApi.createCostCode(body);
      toast.success(editing ? 'Đã lưu mã chi phí.' : 'Đã thêm mã chi phí.');
      onSaved();
    } catch (e) {
      if (e instanceof HttpError) setFieldErr(e.fieldErrors);
      setErr(errText(e));
    } finally { setBusy(false); }
  };

  return (
    <Modal open onClose={onClose} size="lg" title={editing ? `Sửa mã chi phí ${editing.costCode}` : 'Thêm mã chi phí'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Mã" required error={fe('costCode')} hint="Chữ hoa, số, dấu chấm / gạch. Mã đã dùng trên chứng từ không đổi được.">
          <Input value={f.costCode} maxLength={50} onChange={e => set('costCode', e.target.value.toUpperCase())} />
        </Field>
        <Field label="Tên" required error={fe('costName')}><Input value={f.costName} maxLength={255} onChange={e => set('costName', e.target.value)} /></Field>
        <Field label="Mã cha" error={fe('parentId')}>
          <Select value={f.parentId ?? ''} onChange={e => set('parentId', e.target.value ? Number(e.target.value) : null)}>
            <option value="">— Cấp gốc —</option>
            {parents.map(r => <option key={r.node.id} value={r.node.id}>{'  '.repeat(r.level)}{r.node.costCode} – {r.node.costName}</option>)}
          </Select>
        </Field>
        <Field label="Yếu tố chi phí" required error={fe('costElement')}>
          <Select value={f.costElement} onChange={e => set('costElement', e.target.value)}>
            {Object.entries(costElement).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </Field>
        <Field label="Trực tiếp / gián tiếp" error={fe('costBehavior')}>
          <Select value={f.costBehavior} onChange={e => set('costBehavior', e.target.value)}>
            {Object.entries(costBehavior).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </Field>
        <Field label="Cố định / biến đổi" error={fe('variability')}>
          <Select value={f.variability} onChange={e => set('variability', e.target.value)}>
            {Object.entries(costVariability).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </Field>
        <Field label="Quy tắc phân bổ mặc định" error={fe('allocationRule')} hint="Dùng khi phân bổ chi phí chung cho hạng mục (bước sau).">
          <Select value={f.allocationRule} onChange={e => set('allocationRule', e.target.value)}>
            {Object.entries(allocationRule).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
        </Field>
        <Field label="Đơn vị tính mặc định" error={fe('defaultUomId')}>
          <Select value={f.defaultUomId ?? ''} onChange={e => set('defaultUomId', e.target.value ? Number(e.target.value) : null)} disabled={!uoms.data}>
            <option value="">— Không —</option>
            {(uoms.data?.uoms ?? []).map(u => <option key={u.id} value={u.id}>{u.uomCode} – {u.uomName}</option>)}
            {!uoms.data && editing?.defaultUomId && <option value={editing.defaultUomId}>{editing.defaultUomCode}</option>}
          </Select>
        </Field>
        <Field label="Thứ tự hiển thị" error={fe('sortOrder')}>
          <Input type="number" min={0} value={f.sortOrder} onChange={e => set('sortOrder', Math.max(0, Number(e.target.value) || 0))} />
        </Field>
        <div className="flex items-end pb-2">
          <Checkbox label="Chi phí tăng theo thời gian thi công (dùng cho kịch bản trễ tiến độ)" checked={f.isTimeRelated} onChange={v => set('isTimeRelated', v)} />
        </div>
        <div className="sm:col-span-2">
          <Field label="Mô tả" error={fe('description')}><Textarea value={f.description ?? ''} maxLength={1000} onChange={e => set('description', e.target.value)} /></Field>
        </div>
      </div>
    </Modal>
  );
}

/** Danh mục → Mã chi phí (CBS): the tenant's cost breakdown structure as a tree, with its attributes. */
export default function CostCodePage() {
  const qc = useQueryClient();
  const canManage = useCan(P.est.boqManage);
  const q = useQuery({ queryKey: ['cost-codes'], queryFn: boqApi.costCodes });
  const [search, setSearch] = useState('');
  const [showInactive, setShowInactive] = useState(false);
  const [collapsed, setCollapsed] = useState<Set<number>>(new Set());
  const [dialog, setDialog] = useState<{ editing: CostCodeDto | null; initial: CostCodeInput } | null>(null);
  const [confirm, setConfirm] = useState<{ kind: 'stop' | 'delete' | 'defaults'; node?: CostCodeDto } | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['cost-codes'] });

  const codes = useMemo(() => q.data ?? [], [q.data]);
  const rows = useMemo(() => {
    const visible = showInactive ? codes : codes.filter(c => c.isActive);
    if (!search.trim()) return cbsRows(visible, collapsed);
    const term = fold(search.trim());
    return cbsRows(visible).filter(r => fold(`${r.node.costCode} ${r.node.costName}`).includes(term));
  }, [codes, showInactive, search, collapsed]);

  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;

  const toggle = (id: number) => setCollapsed(s => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const resume = async (c: CostCodeDto) => {
    try { await boqApi.setCostCodeActive(c.id, true); toast.success(`Đã dùng lại mã ${c.costCode}.`); refresh(); }
    catch (e) { toast.error(errText(e)); }
  };

  return (
    <div>
      <PageHeader title="Mã chi phí (CBS)" subtitle="Cấu trúc phân chia chi phí dùng chung cho dự toán, ngân sách, đơn hàng, phiếu chi phí và sổ chi phí dự án."
        actions={canManage && <div className="flex flex-wrap gap-2">
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => setConfirm({ kind: 'defaults' })}>Nạp CBS mặc định</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => setDialog({ editing: null, initial: blank(null) })}>Thêm mã gốc</Button>
        </div>} />
      <Card>
        <div className="flex flex-wrap items-center gap-3 border-b border-line p-3">
          <div className="min-w-[220px] flex-1"><SearchBox value={search} onChange={setSearch} placeholder="Tìm theo mã hoặc tên" /></div>
          <Checkbox label="Hiện mã ngừng dùng" checked={showInactive} onChange={setShowInactive} />
        </div>
        {codes.length === 0
          ? <EmptyState title="Chưa có mã chi phí" description={canManage ? 'Nạp CBS mặc định (11 nhóm) hoặc thêm mã gốc.' : 'Liên hệ người quản lý dự toán để lập CBS.'} />
          : <div className="overflow-x-auto">
            <table className="w-full min-w-[900px] text-sm">
              <caption className="sr-only">Cây mã chi phí</caption>
              <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">Mã – tên</th><th scope="col" className="px-3 py-2">Yếu tố</th>
                <th scope="col" className="px-3 py-2">Tính chất</th><th scope="col" className="px-3 py-2">Phân bổ</th>
                <th scope="col" className="px-3 py-2">ĐVT</th><th scope="col" className="px-3 py-2">Trạng thái</th>
                {canManage && <th scope="col" className="px-3 py-2 text-right">Thao tác</th>}
              </tr></thead>
              <tbody>
                {rows.map(({ node: c, level, hasChildren }) => (
                  <tr key={c.id} className="border-t border-line align-top">
                    <th scope="row" className="px-3 py-2 text-left font-normal">
                      <div className="flex items-start gap-1" style={{ paddingLeft: `${level * 1.25}rem` }}>
                        {hasChildren && !search
                          ? <IconButton label={collapsed.has(c.id) ? `Mở ${c.costCode}` : `Thu gọn ${c.costCode}`} aria-expanded={!collapsed.has(c.id)} onClick={() => toggle(c.id)} className="-my-1 h-7 w-7">
                            {collapsed.has(c.id) ? <ChevronRight className="h-4 w-4" /> : <ChevronDown className="h-4 w-4" />}
                          </IconButton>
                          : <span className="inline-block w-7" aria-hidden />}
                        <div>
                          <span className="font-medium tabular-nums">{c.costCode}</span> – {c.costName}
                          {c.description && <p className="text-xs text-ink-muted">{c.description}</p>}
                        </div>
                      </div>
                    </th>
                    <td className="px-3 py-2">{costElement[c.costElement] ?? c.costElement}</td>
                    <td className="px-3 py-2">
                      {costBehavior[c.costBehavior ?? 'DIRECT']} · {costVariability[c.variability ?? 'VARIABLE']}
                      {c.isTimeRelated && <span className="ml-1"><Badge tone="info">Theo thời gian</Badge></span>}
                    </td>
                    <td className="px-3 py-2">{allocationRule[c.allocationRule ?? 'NONE']}</td>
                    <td className="px-3 py-2">{c.defaultUomCode ?? '—'}</td>
                    <td className="px-3 py-2">{c.isActive ? <Badge tone="success">Đang dùng</Badge> : <Badge tone="neutral">Ngừng dùng</Badge>}</td>
                    {canManage && <td className="px-3 py-2">
                      <div className="flex justify-end gap-1">
                        {c.isActive && <IconButton label={`Thêm mã con của ${c.costCode}`} onClick={() => setDialog({ editing: null, initial: blank(c.id, c) })}><Plus className="h-4 w-4" /></IconButton>}
                        <IconButton label={`Sửa ${c.costCode}`} onClick={() => setDialog({
                          editing: c, initial: {
                            costCode: c.costCode, costName: c.costName, parentId: c.parentId, costElement: c.costElement, description: c.description ?? null,
                            costBehavior: c.costBehavior ?? 'DIRECT', variability: c.variability ?? 'VARIABLE', defaultUomId: c.defaultUomId ?? null,
                            allocationRule: c.allocationRule ?? 'NONE', isTimeRelated: !!c.isTimeRelated, sortOrder: c.sortOrder ?? 0,
                          },
                        })}><Pencil className="h-4 w-4" /></IconButton>
                        {c.isActive
                          ? <IconButton label={`Ngừng dùng ${c.costCode}`} onClick={() => setConfirm({ kind: 'stop', node: c })}><Pause className="h-4 w-4" /></IconButton>
                          : <IconButton label={`Dùng lại ${c.costCode}`} onClick={() => resume(c)}><Play className="h-4 w-4" /></IconButton>}
                        <IconButton label={`Xóa ${c.costCode}`} onClick={() => setConfirm({ kind: 'delete', node: c })}><Trash2 className="h-4 w-4" /></IconButton>
                      </div>
                    </td>}
                  </tr>
                ))}
                {rows.length === 0 && <tr><td colSpan={canManage ? 7 : 6} className="px-3 py-6 text-center text-ink-muted">Không có mã phù hợp.</td></tr>}
              </tbody>
            </table>
          </div>}
      </Card>
      {dialog && <CostCodeDialog editing={dialog.editing} initial={dialog.initial} codes={codes} onClose={() => setDialog(null)} onSaved={() => { setDialog(null); refresh(); }} />}
      {confirm?.kind === 'stop' && confirm.node && <ConfirmDialog open title={`Ngừng dùng mã ${confirm.node.costCode}?`} confirmLabel="Ngừng dùng"
        message="Mã này và mọi mã con sẽ không chọn được trên chứng từ mới. Chứng từ, ngân sách và sổ chi phí cũ giữ nguyên."
        onClose={() => setConfirm(null)}
        onConfirm={async () => { await boqApi.setCostCodeActive(confirm.node!.id, false); toast.success('Đã ngừng dùng.'); refresh(); }} />}
      {confirm?.kind === 'delete' && confirm.node && <ConfirmDialog open tone="danger" title={`Xóa mã ${confirm.node.costCode}?`} confirmLabel="Xóa"
        message="Chỉ xóa được mã chưa có mã con và chưa dùng trên BOQ, dự toán, ngân sách, đơn hàng, phiếu kho, phiếu chi phí hay sổ chi phí. Nếu đã dùng, hãy ngừng dùng."
        onClose={() => setConfirm(null)}
        onConfirm={async () => { await boqApi.removeCostCode(confirm.node!.id); toast.success('Đã xóa mã chi phí.'); refresh(); }} />}
      {confirm?.kind === 'defaults' && <ConfirmDialog open title="Nạp CBS mặc định?" confirmLabel="Nạp"
        message="Thêm 11 nhóm: Vật tư (VT), Nhân công (NC), Máy thi công (MTB), Thầu phụ (TP), Vận chuyển (VC), Quản lý công trường (QLCT), An toàn lao động (ATLD), Điện nước (DN), Tư vấn thiết kế (TVTK), Quản lý doanh nghiệp phân bổ (QLDN), Khác (KHAC). Mã đã có được giữ nguyên, không ghi đè."
        onClose={() => setConfirm(null)}
        onConfirm={async () => { const r = await boqApi.loadDefaultCostCodes(); toast.success(`Đã thêm ${r.added} mã, bỏ qua ${r.skipped} mã đã có.`); refresh(); }} />}
    </div>
  );
}
