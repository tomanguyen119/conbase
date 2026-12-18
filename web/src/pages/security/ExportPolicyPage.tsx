import { useState, type FormEvent } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { History, Pencil, Plus, Trash2 } from 'lucide-react';
import {
  Alert, Badge, Button, Card, Checkbox, EmptyState, ErrorState, Field, Input, Modal, Select, Skeleton, Tabs, Textarea, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { HttpError } from '../../services/http';
import { exportSecurityApi } from '../../services/exportSecurityApi';
import { fmtDateTime, fmtNumber } from '../../utils/format';
import type {
  Classification, ClassificationRule, ClassificationRuleInput, ExportCatalog, ExportPolicy, ExportPolicyInput, PolicyAction, PolicyChange,
} from '../../types/exportSecurity';
import { ACTION, CLASSIFICATION, docTypeLabel, lbl, MODULE, PURPOSE } from './exportLabels';

const TABS = ['policies', 'classifications'] as const;
type TabKey = (typeof TABS)[number];
const msg = (e: unknown, fallback: string) => (e instanceof HttpError ? e.message : fallback);
const LIMIT_ACTIONS: PolicyAction[] = ['MAX_ROWS', 'MAX_FILE_SIZE'];

/**
 * Bảo mật → Chính sách xuất tài liệu (sec.export.manage, server-enforced): document classification rules and export policies of the
 * enterprise, each change versioned with a snapshot. System-level rows (set by the CONBASE operator) are shown read-only.
 */
export default function ExportPolicyPage() {
  const [sp, setSp] = useSearchParams();
  const tab = (TABS as readonly string[]).includes(sp.get('tab') ?? '') ? (sp.get('tab') as TabKey) : 'policies';
  const catalog = useQuery({ queryKey: ['export-sec', 'catalog'], queryFn: exportSecurityApi.catalog, staleTime: 300_000 });
  return (
    <>
      <PageHeader title="Chính sách xuất tài liệu"
        subtitle="Phân loại tài liệu và quy tắc xuất / tải / in theo vai trò, phân hệ, loại tài liệu, mức bảo mật và định dạng. Mặc định: cho phép, phân loại Nội bộ, luôn ghi nhật ký." />
      <Tabs idPrefix="expol" value={tab} onChange={k => setSp({ tab: k }, { replace: true })}
        items={[{ key: 'policies', label: 'Quy tắc xuất' }, { key: 'classifications', label: 'Phân loại tài liệu' }]} />
      <div role="tabpanel" id={`expol-panel-${tab}`} aria-labelledby={`expol-${tab}`} className="pt-4">
        {catalog.isError ? <ErrorState error={catalog.error} onRetry={() => catalog.refetch()} />
          : !catalog.data ? <Skeleton className="h-64" />
          : tab === 'policies' ? <Policies catalog={catalog.data} /> : <Classifications catalog={catalog.data} />}
      </div>
    </>
  );
}

// ---------------------------------------------------------------- policies

function scopeText(p: ExportPolicy) {
  const parts = [p.roleName ? `Vai trò ${p.roleName}` : 'Mọi vai trò', p.module ? lbl(MODULE, p.module) : 'Mọi phân hệ'];
  if (p.documentType) parts.push(p.documentType);
  if (p.classification) parts.push(CLASSIFICATION[p.classification]?.label ?? p.classification);
  if (p.exportFormat) parts.push(p.exportFormat);
  if (p.purpose) parts.push(lbl(PURPOSE, p.purpose));
  return parts.join(' · ');
}
const limitText = (p: ExportPolicy) =>
  p.limitValue == null ? null : p.policyAction === 'MAX_ROWS' ? `${fmtNumber(p.limitValue)} dòng` : `${fmtNumber(Math.round(p.limitValue / 1024))} KB`;

function Policies({ catalog }: { catalog: ExportCatalog }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['export-sec', 'policies'], queryFn: exportSecurityApi.policies });
  const [edit, setEdit] = useState<ExportPolicy | 'new' | null>(null);
  const [history, setHistory] = useState<ExportPolicy | null>(null);
  const [del, setDel] = useState<ExportPolicy | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['export-sec'] });
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <p className="max-w-3xl text-sm text-ink-muted">
          Quy tắc của doanh nghiệp được xét trước quy tắc hệ thống; quy tắc cụ thể hơn thắng; cùng mức thì “Chặn” thắng. Yêu cầu xác thực 2 lớp và phê duyệt cộng dồn;
          giới hạn lấy quy tắc cụ thể nhất (cùng mức thì giá trị nhỏ hơn).
        </p>
        <Button icon={<Plus className="h-4 w-4" />} onClick={() => setEdit('new')}>Thêm quy tắc</Button>
      </div>
      {!q.data ? <Skeleton className="h-48" /> : !q.data.length
        ? <Card><EmptyState title="Chưa có quy tắc xuất" description="Mọi lượt xuất đang được cho phép và ghi nhật ký. Thêm quy tắc để chặn, yêu cầu xác thực 2 lớp, phê duyệt hoặc giới hạn." /></Card>
        : (
          <ul className="space-y-2" aria-label="Quy tắc xuất">
            {q.data.map(p => (
              <li key={p.id}>
                <Card className="flex flex-col gap-3 p-4 sm:flex-row sm:items-start sm:justify-between">
                  <div className="min-w-0 space-y-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="font-medium">{p.policyName}</span>
                      <Badge tone={ACTION[p.policyAction]?.tone ?? 'neutral'}>{ACTION[p.policyAction]?.label ?? p.policyAction}{limitText(p) ? `: ${limitText(p)}` : ''}</Badge>
                      {!p.isActive && <Badge>Tạm tắt</Badge>}
                      {p.isSystem && <Badge tone="primary">Hệ thống</Badge>}
                    </div>
                    <div className="text-sm text-ink-muted">{scopeText(p)}</div>
                    <div className="text-xs text-ink-muted">Phiên bản {p.versionNo} · {fmtDateTime(p.updatedAt ?? p.createdAt)}{p.updatedByName ? ` · ${p.updatedByName}` : ''}{p.note ? ` · ${p.note}` : ''}</div>
                  </div>
                  <div className="flex shrink-0 flex-wrap gap-2">
                    <Button size="sm" variant="ghost" icon={<History className="h-4 w-4" />} onClick={() => setHistory(p)}>Lịch sử</Button>
                    {!p.isSystem && <>
                      <Button size="sm" variant="secondary" icon={<Pencil className="h-4 w-4" />} onClick={() => setEdit(p)}>Sửa</Button>
                      <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa ${p.policyName}`} onClick={() => setDel(p)}>Xóa</Button>
                    </>}
                  </div>
                </Card>
              </li>
            ))}
          </ul>
        )}
      {edit && <PolicyForm catalog={catalog} value={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void refresh(); }} />}
      <HistoryModal title={history ? `Lịch sử: ${history.policyName}` : ''} open={!!history} onClose={() => setHistory(null)}
        load={() => exportSecurityApi.policyHistory(history!.id)} queryKey={['export-sec', 'policy-history', history?.id]} />
      <ConfirmDelete open={!!del} name={del?.policyName ?? ''} onClose={() => setDel(null)}
        onConfirm={async () => { await exportSecurityApi.deletePolicy(del!.id, del!.rowVersion); setDel(null); toast.success('Đã xóa quy tắc.'); void refresh(); }} />
    </div>
  );
}

function PolicyForm({ catalog, value, onClose, onSaved }: { catalog: ExportCatalog; value: ExportPolicy | null; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    policyName: value?.policyName ?? '', policyAction: (value?.policyAction ?? 'DENY') as PolicyAction, roleId: value?.roleId ? String(value.roleId) : '',
    module: value?.module ?? '', documentType: value?.documentType ?? '', classification: value?.classification ?? '', exportFormat: value?.exportFormat ?? '',
    purpose: value?.purpose ?? '', limit: value?.limitValue == null ? '' : String(value.policyAction === 'MAX_FILE_SIZE' ? Math.round(value.limitValue / 1024) : value.limitValue),
    note: value?.note ?? '', isActive: value?.isActive ?? true,
  });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const set = <K extends keyof typeof f>(k: K, v: (typeof f)[K]) => setF(x => ({ ...x, [k]: v }));
  const isLimit = LIMIT_ACTIONS.includes(f.policyAction);
  const docTypes = catalog.modules.find(m => m.module === f.module)?.documentTypes ?? [];

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const errs: Record<string, string> = {};
    if (!f.policyName.trim()) errs.policyName = 'Nhập tên quy tắc.';
    const n = Number(f.limit);
    if (isLimit && (!f.limit || !Number.isInteger(n) || n <= 0)) errs.limitValue = 'Nhập số nguyên dương.';
    if (f.documentType && !f.module) errs.documentType = 'Chọn phân hệ trước.';
    setErrors(errs);
    if (Object.keys(errs).length) return;
    const input: ExportPolicyInput = {
      policyName: f.policyName.trim(), policyAction: f.policyAction, roleId: f.roleId ? Number(f.roleId) : null, module: f.module || null,
      documentType: f.documentType.trim().toUpperCase() || null, classification: (f.classification || null) as Classification | null,
      exportFormat: f.exportFormat || null, purpose: f.purpose || null,
      limitValue: isLimit ? (f.policyAction === 'MAX_FILE_SIZE' ? n * 1024 : n) : null, note: f.note.trim() || null, isActive: f.isActive,
      rowVersion: value?.rowVersion ?? null,
    };
    setBusy(true); setErr(undefined);
    try {
      if (value) await exportSecurityApi.updatePolicy(value.id, input); else await exportSecurityApi.createPolicy(input);
      toast.success(value ? 'Đã lưu quy tắc (phiên bản mới).' : 'Đã thêm quy tắc.');
      onSaved();
    } catch (x) {
      setBusy(false);
      if (x instanceof HttpError && Object.keys(x.fieldErrors).length) setErrors(x.fieldErrors);
      setErr(msg(x, 'Không lưu được quy tắc.'));
    }
  };

  return (
    <Modal open onClose={onClose} size="lg" title={value ? `Sửa quy tắc (phiên bản ${value.versionNo})` : 'Thêm quy tắc xuất'}
      description="Để trống một tiêu chí nghĩa là áp dụng cho mọi giá trị.">
      <form onSubmit={submit} noValidate className="space-y-4">
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Tên quy tắc" required error={errors.policyName} className="sm:col-span-2">
            <Input value={f.policyName} maxLength={200} onChange={e => set('policyName', e.target.value)} />
          </Field>
          <Field label="Hành động" required hint={ACTION[f.policyAction]?.hint} error={errors.policyAction}>
            <Select value={f.policyAction} onChange={e => set('policyAction', e.target.value as PolicyAction)}>
              {catalog.actions.map(a => <option key={a} value={a}>{ACTION[a]?.label ?? a}</option>)}
            </Select>
          </Field>
          {isLimit
            ? <Field label={f.policyAction === 'MAX_ROWS' ? 'Số dòng tối đa' : 'Dung lượng tối đa (KB)'} required error={errors.limitValue}>
                <Input inputMode="numeric" value={f.limit} onChange={e => set('limit', e.target.value.replace(/\D/g, ''))} />
              </Field>
            : <div className="hidden sm:block" />}
          <Field label="Vai trò" error={errors.roleId}>
            <Select value={f.roleId} onChange={e => set('roleId', e.target.value)}>
              <option value="">Mọi vai trò</option>{catalog.roles.map(r => <option key={r.id} value={r.id}>{r.roleName}</option>)}
            </Select>
          </Field>
          <Field label="Phân hệ" error={errors.module}>
            <Select value={f.module} onChange={e => setF(x => ({ ...x, module: e.target.value, documentType: '' }))}>
              <option value="">Mọi phân hệ</option>{catalog.modules.map(m => <option key={m.module} value={m.module}>{lbl(MODULE, m.module)}</option>)}
            </Select>
          </Field>
          <Field label="Loại tài liệu" hint="Mã loại tài liệu, vd. EXPORT_AUDIT_LOG, BOQ_SHEET." error={errors.documentType}>
            <Input list="expol-doctypes" value={f.documentType} disabled={!f.module} maxLength={60}
              onChange={e => set('documentType', e.target.value.toUpperCase().replace(/[^A-Z0-9_]/g, ''))} />
            <datalist id="expol-doctypes">{docTypes.map(d => <option key={d} value={d}>{docTypeLabel(catalog.points, f.module, d)}</option>)}</datalist>
          </Field>
          <Field label="Mức bảo mật" error={errors.classification}>
            <Select value={f.classification} onChange={e => set('classification', e.target.value)}>
              <option value="">Mọi mức</option>{catalog.classifications.map(c => <option key={c} value={c}>{CLASSIFICATION[c]?.label ?? c}</option>)}
            </Select>
          </Field>
          <Field label="Định dạng" error={errors.exportFormat}>
            <Select value={f.exportFormat} onChange={e => set('exportFormat', e.target.value)}>
              <option value="">Mọi định dạng</option>{catalog.formats.map(x => <option key={x} value={x}>{x}</option>)}
            </Select>
          </Field>
          <Field label="Mục đích" error={errors.purpose}>
            <Select value={f.purpose} onChange={e => set('purpose', e.target.value)}>
              <option value="">Mọi mục đích</option>{catalog.purposes.map(x => <option key={x} value={x}>{lbl(PURPOSE, x)}</option>)}
            </Select>
          </Field>
          <Field label="Ghi chú" className="sm:col-span-2"><Textarea rows={2} maxLength={500} value={f.note} onChange={e => set('note', e.target.value)} /></Field>
        </div>
        <Checkbox label="Đang áp dụng" checked={f.isActive} onChange={v => set('isActive', v)} />
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose}>Hủy</Button>
          <Button type="submit" loading={busy}>Lưu</Button>
        </div>
      </form>
    </Modal>
  );
}

// ---------------------------------------------------------------- classifications

function Classifications({ catalog }: { catalog: ExportCatalog }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['export-sec', 'classifications'], queryFn: exportSecurityApi.classifications });
  const [edit, setEdit] = useState<ClassificationRule | 'new' | null>(null);
  const [history, setHistory] = useState<ClassificationRule | null>(null);
  const [del, setDel] = useState<ClassificationRule | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['export-sec'] });
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <p className="max-w-3xl text-sm text-ink-muted">
          Mức bảo mật của tài liệu khi xuất: quy tắc của doanh nghiệp cho đúng loại tài liệu → quy tắc hệ thống → mức do phân hệ đề xuất → quy tắc cả phân hệ → Nội bộ.
          CSV của tài liệu Mật / Tuyệt mật không gắn được watermark nên người dùng được cảnh báo trước khi tải.
        </p>
        <Button icon={<Plus className="h-4 w-4" />} onClick={() => setEdit('new')}>Thêm phân loại</Button>
      </div>
      {!q.data ? <Skeleton className="h-48" /> : !q.data.length
        ? <Card><EmptyState title="Chưa có quy tắc phân loại" description="Mọi tài liệu xuất đang được phân loại theo đề xuất của phân hệ, mặc định Nội bộ." /></Card>
        : (
          <ul className="space-y-2" aria-label="Phân loại tài liệu">
            {q.data.map(r => (
              <li key={r.id}>
                <Card className="flex flex-col gap-3 p-4 sm:flex-row sm:items-start sm:justify-between">
                  <div className="min-w-0 space-y-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="font-medium">{lbl(MODULE, r.module)}{r.documentType ? ` · ${docTypeLabel(catalog.points, r.module, r.documentType)}` : ' · cả phân hệ'}</span>
                      <Badge tone={CLASSIFICATION[r.classification]?.tone ?? 'neutral'}>{CLASSIFICATION[r.classification]?.label ?? r.classification}</Badge>
                      {!r.isActive && <Badge>Tạm tắt</Badge>}
                      {r.isSystem && <Badge tone="primary">Hệ thống</Badge>}
                    </div>
                    <div className="text-xs text-ink-muted">Phiên bản {r.versionNo} · {fmtDateTime(r.updatedAt ?? r.createdAt)}{r.updatedByName ? ` · ${r.updatedByName}` : ''}{r.note ? ` · ${r.note}` : ''}</div>
                  </div>
                  <div className="flex shrink-0 flex-wrap gap-2">
                    <Button size="sm" variant="ghost" icon={<History className="h-4 w-4" />} onClick={() => setHistory(r)}>Lịch sử</Button>
                    {!r.isSystem && <>
                      <Button size="sm" variant="secondary" icon={<Pencil className="h-4 w-4" />} onClick={() => setEdit(r)}>Sửa</Button>
                      <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa phân loại ${r.module} ${r.documentType ?? ''}`} onClick={() => setDel(r)}>Xóa</Button>
                    </>}
                  </div>
                </Card>
              </li>
            ))}
          </ul>
        )}
      {edit && <ClassificationForm catalog={catalog} value={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void refresh(); }} />}
      <HistoryModal title={history ? `Lịch sử: ${history.module}${history.documentType ? ` · ${history.documentType}` : ''}` : ''} open={!!history} onClose={() => setHistory(null)}
        load={() => exportSecurityApi.classificationHistory(history!.id)} queryKey={['export-sec', 'class-history', history?.id]} />
      <ConfirmDelete open={!!del} name={del ? `${del.module}${del.documentType ? ` · ${del.documentType}` : ''}` : ''} onClose={() => setDel(null)}
        onConfirm={async () => { await exportSecurityApi.deleteClassification(del!.id, del!.rowVersion); setDel(null); toast.success('Đã xóa phân loại.'); void refresh(); }} />
    </div>
  );
}

function ClassificationForm({ catalog, value, onClose, onSaved }: { catalog: ExportCatalog; value: ClassificationRule | null; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({
    module: value?.module ?? '', documentType: value?.documentType ?? '', classification: (value?.classification ?? 'CONFIDENTIAL') as Classification,
    note: value?.note ?? '', isActive: value?.isActive ?? true,
  });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const docTypes = catalog.modules.find(m => m.module === f.module)?.documentTypes ?? [];
  const point = catalog.points.find(p => p.module === f.module && p.documentType === f.documentType);
  const suggested = point && (catalog.classifications as string[]).includes(point.suggestedClassification) ? point.suggestedClassification as Classification : null;
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!f.module) { setErrors({ module: 'Chọn phân hệ.' }); return; }
    setErrors({});
    const input: ClassificationRuleInput = {
      module: f.module, documentType: f.documentType.trim().toUpperCase() || null, classification: f.classification, note: f.note.trim() || null,
      isActive: f.isActive, rowVersion: value?.rowVersion ?? null,
    };
    setBusy(true); setErr(undefined);
    try {
      if (value) await exportSecurityApi.updateClassification(value.id, input); else await exportSecurityApi.createClassification(input);
      toast.success('Đã lưu phân loại.');
      onSaved();
    } catch (x) {
      setBusy(false);
      if (x instanceof HttpError && Object.keys(x.fieldErrors).length) setErrors(x.fieldErrors);
      setErr(msg(x, 'Không lưu được phân loại.'));
    }
  };
  return (
    <Modal open onClose={onClose} size="md" title={value ? `Sửa phân loại (phiên bản ${value.versionNo})` : 'Thêm phân loại tài liệu'}>
      <form onSubmit={submit} noValidate className="space-y-4">
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Phân hệ" required error={errors.module}>
            <Select value={f.module} onChange={e => setF(x => ({ ...x, module: e.target.value, documentType: '' }))}>
              <option value="">Chọn phân hệ</option>{catalog.modules.map(m => <option key={m.module} value={m.module}>{lbl(MODULE, m.module)}</option>)}
            </Select>
          </Field>
          <Field label="Loại tài liệu" hint="Để trống: cả phân hệ." error={errors.documentType}>
            <Input list="excls-doctypes" value={f.documentType} disabled={!f.module} maxLength={60}
              onChange={e => setF(x => ({ ...x, documentType: e.target.value.toUpperCase().replace(/[^A-Z0-9_]/g, '') }))} />
            <datalist id="excls-doctypes">{docTypes.map(d => <option key={d} value={d}>{docTypeLabel(catalog.points, f.module, d)}</option>)}</datalist>
          </Field>
          <Field label="Mức bảo mật" required error={errors.classification} className="sm:col-span-2"
            hint={point ? `${point.name}: ${suggested ? `đề xuất ${CLASSIFICATION[suggested].label}` : point.suggestedClassification}.` : undefined}>
            <Select value={f.classification} onChange={e => setF(x => ({ ...x, classification: e.target.value as Classification }))}>
              {catalog.classifications.map(c => <option key={c} value={c}>{CLASSIFICATION[c]?.label ?? c}</option>)}
            </Select>
          </Field>
          <Field label="Ghi chú" className="sm:col-span-2"><Textarea rows={2} maxLength={500} value={f.note} onChange={e => setF(x => ({ ...x, note: e.target.value }))} /></Field>
        </div>
        <Checkbox label="Đang áp dụng" checked={f.isActive} onChange={v => setF(x => ({ ...x, isActive: v }))} />
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose}>Hủy</Button>
          <Button type="submit" loading={busy}>Lưu</Button>
        </div>
      </form>
    </Modal>
  );
}

// ---------------------------------------------------------------- shared

const CHANGE: Record<string, string> = { CREATE: 'Tạo', UPDATE: 'Sửa', DELETE: 'Xóa' };
const FIELD: Record<string, string> = {
  policyName: 'Tên', policyAction: 'Hành động', roleName: 'Vai trò', module: 'Phân hệ', documentType: 'Loại tài liệu', classification: 'Mức bảo mật',
  exportFormat: 'Định dạng', purpose: 'Mục đích', limitValue: 'Giới hạn', note: 'Ghi chú', isActive: 'Đang áp dụng',
};

function show(field: string, v: unknown): string {
  if (v == null || v === '') return '—';
  if (typeof v === 'boolean') return v ? 'Có' : 'Không';
  const t = String(v);
  if (field === 'policyAction') return ACTION[t as PolicyAction]?.label ?? t;
  if (field === 'module') return lbl(MODULE, t);
  if (field === 'classification') return CLASSIFICATION[t as Classification]?.label ?? t;
  if (field === 'purpose') return lbl(PURPOSE, t);
  return t;
}

function Snapshot({ json }: { json: string }) {
  let o: Record<string, unknown> = {};
  try { o = JSON.parse(json) as Record<string, unknown>; } catch { return <code className="break-all text-xs">{json}</code>; }
  const entries = Object.entries(o).filter(([k]) => FIELD[k[0].toLowerCase() + k.slice(1)]);
  return (
    <dl className="grid gap-x-4 gap-y-0.5 text-xs sm:grid-cols-2">
      {entries.map(([k, v]) => <div key={k} className="flex gap-1"><dt className="text-ink-muted">{FIELD[k[0].toLowerCase() + k.slice(1)]}:</dt><dd className="break-all">{show(k[0].toLowerCase() + k.slice(1), v)}</dd></div>)}
    </dl>
  );
}

function HistoryModal({ title, open, onClose, load, queryKey }: { title: string; open: boolean; onClose: () => void; load: () => Promise<PolicyChange[]>; queryKey: unknown[] }) {
  const q = useQuery({ queryKey, queryFn: load, enabled: open });
  return (
    <Modal open={open} onClose={onClose} size="lg" title={title} description="Mỗi lần lưu tạo một phiên bản mới; nhật ký xuất ghi phiên bản đã áp dụng." initialFocus="dialog">
      {q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="h-32" /> : !q.data.length
        ? <EmptyState title="Chưa có lịch sử" />
        : (
          <ol className="space-y-3">
            {q.data.map(c => (
              <li key={c.id} className="rounded-lg border border-line p-3">
                <div className="mb-1 flex flex-wrap items-center gap-2 text-sm">
                  <Badge tone={c.changeType === 'DELETE' ? 'danger' : c.changeType === 'CREATE' ? 'success' : 'info'}>{CHANGE[c.changeType] ?? c.changeType}</Badge>
                  <span className="font-medium">Phiên bản {c.versionNo}</span>
                  <span className="text-xs text-ink-muted">{fmtDateTime(c.changedAt)}{c.changedByName ? ` · ${c.changedByName}` : ''}</span>
                </div>
                <Snapshot json={c.snapshotJson} />
              </li>
            ))}
          </ol>
        )}
    </Modal>
  );
}

function ConfirmDelete({ open, name, onClose, onConfirm }: { open: boolean; name: string; onClose: () => void; onConfirm: () => Promise<void> }) {
  const [busy, setBusy] = useState(false);
  const go = async () => {
    setBusy(true);
    try { await onConfirm(); } catch (e) { toast.error(msg(e, 'Không xóa được.')); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Xóa quy tắc?" initialFocus="dialog"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button variant="danger" loading={busy} onClick={go}>Xóa</Button></>}>
      <p className="text-sm">Xóa <span className="font-medium">{name}</span>? Lịch sử phiên bản vẫn được giữ lại.</p>
    </Modal>
  );
}
