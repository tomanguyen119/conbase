import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Archive, FileText, Plus, ShieldCheck, Trash2 } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { DocumentPicker, MaterialPicker, ProjectPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { useAuth } from '../../stores/authStore';
import { carbonApi } from '../../services/carbonApi';
import { HttpError } from '../../services/http';
import type { CarbonCatalog, FactorDto, FactorInput, MaterialOptionsResult, ReportDto } from '../../types/carbon';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { DashboardView } from '../../modules/carbon/CarbonViews';
import { calcStatusLabel, calcStatusTone, fmtCo2, fmtQty } from '../../modules/carbon/labels';

const TABS = [
  { key: 'dashboard', label: 'Tổng quan' }, { key: 'factors', label: 'Hệ số phát thải' }, { key: 'insights', label: 'Bất thường & gợi ý' },
  { key: 'options', label: 'So sánh vật liệu' }, { key: 'targets', label: 'Mục tiêu' }, { key: 'reports', label: 'Báo cáo ESG nháp' },
  { key: 'equipment', label: 'Nhiên liệu thiết bị' },
];

/** S7 – Sustainability & Carbon: emissions calculated only from the company's own factors, with completeness, assumptions and evidence. */
export default function SustainabilityPage() {
  const [sp, setSp] = useSearchParams();
  const tab = TABS.some(t => t.key === sp.get('tab')) ? sp.get('tab')! : 'dashboard';
  const cat = useQuery({ queryKey: ['esg-catalog'], queryFn: carbonApi.catalog, staleTime: 5 * 60_000 });
  return (
    <div className="space-y-4">
      <PageHeader title="Phát triển bền vững & Carbon"
        subtitle="Phát thải = Dữ liệu hoạt động × Hệ số phát thải do doanh nghiệp cấu hình. Bản ghi thiếu hệ số không được tính bằng 0." />
      <Tabs idPrefix="esg" items={TABS} value={tab} onChange={k => setSp({ tab: k }, { replace: true })} />
      <div role="tabpanel" id={`esg-panel-${tab}`} aria-labelledby={`esg-${tab}`}>
        {cat.isLoading ? <PageLoader /> : cat.error || !cat.data ? <ErrorState error={cat.error} onRetry={() => cat.refetch()} /> : (<>
          {tab === 'dashboard' && <DashboardTab />}
          {tab === 'factors' && <FactorsTab catalog={cat.data} />}
          {tab === 'insights' && <InsightsTab />}
          {tab === 'options' && <OptionsTab />}
          {tab === 'targets' && <TargetsTab />}
          {tab === 'reports' && <ReportsTab />}
          {tab === 'equipment' && <EquipmentTab catalog={cat.data} />}
        </>)}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ dashboard
function DashboardTab() {
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const q = useQuery({ queryKey: ['esg-dashboard', from, to], queryFn: () => carbonApi.dashboard({ from: from || undefined, to: to || undefined }) });
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-3">
        <div className="w-44"><Field label="Từ ngày"><Input type="date" value={from} onChange={e => setFrom(e.target.value)} /></Field></div>
        <div className="w-44"><Field label="Đến ngày"><Input type="date" value={to} onChange={e => setTo(e.target.value)} /></Field></div>
      </div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : <DashboardView d={q.data} company />}
    </div>
  );
}

// ------------------------------------------------------------------ factors
const emptyFactor = (): Record<string, string> => ({
  factorCode: '', name: '', activityType: 'ELECTRICITY', subType: '', fuelType: '', unit: 'KWH', value: '', gasBasis: 'CO2E', source: '', sourceYear: '',
  versionLabel: '', method: '', boundary: 'GRID_AVERAGE', region: '', validFrom: '', validTo: '', note: '', materialMode: 'material', materialCategoryId: '',
});

function FactorsTab({ catalog }: { catalog: CarbonCatalog }) {
  const qc = useQueryClient();
  const canManage = useCan(P.esg.factorManage);
  const canVerify = useCan(P.esg.dataVerify);
  const [type, setType] = useState('');
  const [status, setStatus] = useState('ACTIVE');
  const [creating, setCreating] = useState(false);
  const [supersede, setSupersede] = useState<FactorDto | null>(null);
  const [selected, setSelected] = useState<FactorDto | null>(null);
  const q = useQuery({ queryKey: ['esg-factors', type, status], queryFn: () => carbonApi.factors({ activityType: type || undefined, status: status || undefined }) });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['esg-factors'] }); qc.invalidateQueries({ queryKey: ['esg-catalog'] }); };
  const typeName = (c: string) => catalog.activityTypes.find(x => x.code === c)?.name ?? c;
  return (
    <Card>
      <CardHeader title="Hệ số phát thải của doanh nghiệp"
        subtitle="Hệ thống không cài sẵn hệ số. Mỗi hệ số phải có nguồn, năm, phiên bản, phương pháp và phạm vi; mặc định CHƯA XÁC MINH."
        actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Thêm hệ số</Button>} />
      <div className="flex flex-wrap gap-3 px-4 pb-3 sm:px-5">
        <label className="text-sm"><span className="mb-1 block text-ink-muted">Loại hoạt động</span>
          <Select value={type} onChange={e => setType(e.target.value)}><option value="">Tất cả</option>{catalog.activityTypes.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select></label>
        <label className="text-sm"><span className="mb-1 block text-ink-muted">Trạng thái</span>
          <Select value={status} onChange={e => setStatus(e.target.value)}><option value="">Tất cả</option><option value="ACTIVE">Đang dùng</option><option value="RETIRED">Ngừng dùng</option></Select></label>
      </div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState title="Chưa có hệ số phát thải" description="Mọi bản ghi sẽ ở trạng thái “thiếu hệ số” cho tới khi người phụ trách ESG nhập hệ số kèm nguồn công bố." />
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm" data-testid="esg-factors">
            <caption className="sr-only">Hệ số phát thải</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
              {['Mã', 'Loại / đối tượng', 'Giá trị', 'Nguồn', 'Hiệu lực', 'Trạng thái', 'Dùng'].map((h, i) => <th key={h} scope="col" className={i === 2 || i === 6 ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
            </tr></thead>
            <tbody className="divide-y divide-line">{q.data.map(f => (
              <tr key={f.id} data-testid={`esg-factor-${f.factorCode}`}>
                <th scope="row" className="px-3 py-2 text-left font-normal">
                  <button type="button" className="text-primary hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" onClick={() => setSelected(f)}>{f.factorCode}</button>
                  <span className="block text-xs text-ink-muted">{f.name}</span>
                </th>
                <td className="px-3 py-2">{typeName(f.activityType)}<span className="block text-xs text-ink-muted">{f.materialName ?? f.materialCategoryName ?? f.fuelType ?? f.subType}</span></td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtQty(f.value)} kg {f.gasBasis}/{f.unit}</td>
                <td className="px-3 py-2">{f.source}<span className="block text-xs text-ink-muted">{f.sourceYear} · {f.versionLabel} · {f.boundary}</span></td>
                <td className="px-3 py-2">{fmtDate(f.validFrom)} – {f.validTo ? fmtDate(f.validTo) : '…'}</td>
                <td className="px-3 py-2"><div className="flex flex-wrap gap-1">
                  <Badge tone={f.verificationStatus === 'VERIFIED' ? 'success' : 'warning'}>{f.verificationStatus === 'VERIFIED' ? 'Đã xác minh' : 'Chưa xác minh'}</Badge>
                  {f.status === 'RETIRED' && <Badge tone="neutral">Ngừng dùng</Badge>}
                </div></td>
                <td className="px-3 py-2 text-right tabular-nums">{f.usedBy}</td>
              </tr>))}</tbody>
          </table>
        </div>)}
      {creating && <FactorDialog catalog={catalog} onClose={() => setCreating(false)} onSaved={refresh} />}
      {supersede && <FactorDialog catalog={catalog} base={supersede} onClose={() => setSupersede(null)} onSaved={refresh} />}
      {selected && <FactorDetail f={selected} canManage={canManage} canVerify={canVerify} onClose={() => setSelected(null)}
        onSupersede={() => { setSupersede(selected); setSelected(null); }} onChanged={f => { setSelected(f); refresh(); }} />}
    </Card>
  );
}

function FactorDialog({ catalog, base, onClose, onSaved }: { catalog: CarbonCatalog; base?: FactorDto; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState<Record<string, string>>(() => base ? {
    ...emptyFactor(), name: base.name, activityType: base.activityType, subType: base.subType ?? '', fuelType: base.fuelType ?? '', unit: base.unit,
    boundary: base.boundary, gasBasis: base.gasBasis, method: base.method, region: base.region ?? '', materialMode: base.materialId ? 'material' : 'category',
    materialCategoryId: base.materialCategoryId ? String(base.materialCategoryId) : '',
  } : emptyFactor());
  const [material, setMaterial] = useState<{ id: number | null; label: string | null }>({ id: base?.materialId ?? null, label: base ? `${base.materialCode ?? ''} – ${base.materialName ?? ''}` : null });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const set = (k: string, v: string) => setF(s => ({ ...s, [k]: v }));
  const t = f.activityType;
  const save = async () => {
    const input: FactorInput = {
      factorCode: f.factorCode.trim(), name: f.name.trim(), activityType: t, unit: f.unit, value: f.value === '' ? null : Number(f.value.replace(',', '.')),
      gasBasis: f.gasBasis, source: f.source.trim(), sourceYear: f.sourceYear ? Number(f.sourceYear) : null, versionLabel: f.versionLabel.trim(), method: f.method.trim(),
      boundary: f.boundary, region: f.region.trim() || null, validFrom: f.validFrom, validTo: f.validTo || null, note: f.note.trim() || null,
      materialId: t === 'MATERIAL' && f.materialMode === 'material' ? material.id : null,
      materialCategoryId: t === 'MATERIAL' && f.materialMode === 'category' && f.materialCategoryId ? Number(f.materialCategoryId) : null,
      fuelType: t === 'FUEL' ? f.fuelType || null : null, subType: t !== 'MATERIAL' && t !== 'FUEL' ? f.subType.trim().toUpperCase() || null : null,
      supersedesId: base?.id ?? null,
    };
    const e: Record<string, string> = {};
    if (!input.factorCode) e.factorCode = 'Cần mã hệ số.';
    if (!input.name) e.name = 'Cần tên.';
    if (input.value == null || Number.isNaN(input.value) || input.value < 0) e.value = 'Giá trị phải từ 0 trở lên.';
    if (!input.source) e.source = 'Cần nguồn hệ số (văn bản / cơ sở dữ liệu công bố).';
    if (!input.sourceYear) e.sourceYear = 'Cần năm áp dụng.';
    if (!input.versionLabel) e.versionLabel = 'Cần phiên bản.';
    if (!input.method) e.method = 'Cần phương pháp tính.';
    if (!input.validFrom) e.validFrom = 'Cần ngày hiệu lực.';
    setErrors(e);
    if (Object.keys(e).length) return;
    setBusy(true);
    try {
      const r = await carbonApi.createFactor(input);
      toast.success(`Đã thêm hệ số ${r.factorCode}; ${r.usedBy} bản ghi được tính lại theo hệ số này.`);
      onSaved(); onClose();
    } catch (err) {
      if (err instanceof HttpError && err.fieldErrors && Object.keys(err.fieldErrors).length) setErrors(err.fieldErrors); else toast.error(err);
    } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} size="lg" title={base ? `Thay thế hệ số ${base.factorCode}` : 'Thêm hệ số phát thải'}
      description="Nhập đúng giá trị theo tài liệu nguồn. Hệ thống không gợi ý hay tự tạo hệ số; hệ số mới ở trạng thái chưa xác minh."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button onClick={save} loading={busy}>Lưu hệ số</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Mã hệ số" required error={errors.factorCode}><Input value={f.factorCode} maxLength={50} onChange={e => set('factorCode', e.target.value.toUpperCase())} /></Field>
        <Field label="Tên" required error={errors.name}><Input value={f.name} maxLength={255} onChange={e => set('name', e.target.value)} /></Field>
        <Field label="Loại hoạt động" required>
          <Select value={t} disabled={!!base} onChange={e => { const v = e.target.value; setF(s => ({ ...s, activityType: v, unit: v === 'FUEL' ? 'L' : v === 'MATERIAL' ? 'KG' : v === 'ELECTRICITY' ? 'KWH' : s.unit, boundary: v === 'FUEL' ? 'COMBUSTION' : v === 'MATERIAL' ? 'CRADLE_TO_GATE' : v === 'ELECTRICITY' ? 'GRID_AVERAGE' : 'OTHER' })); }}>
            {catalog.activityTypes.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}
          </Select>
        </Field>
        {t === 'MATERIAL' ? (<>
          <Field label="Áp dụng cho">
            <Select value={f.materialMode} disabled={!!base} onChange={e => set('materialMode', e.target.value)}><option value="material">Một vật tư</option><option value="category">Một nhóm vật tư</option></Select>
          </Field>
          {f.materialMode === 'material' ? (
            <Field label="Vật tư" required error={errors.materialId}><MaterialPicker value={material.id} valueLabel={material.label} onChange={(id, label) => setMaterial({ id, label })} /></Field>
          ) : (
            <Field label="Nhóm vật tư" required error={errors.materialCategoryId}>
              <Select value={f.materialCategoryId} disabled={!!base} onChange={e => set('materialCategoryId', e.target.value)}>
                <option value="">— Chọn —</option>{catalog.materialCategories.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}
              </Select>
            </Field>)}
        </>) : t === 'FUEL' ? (
          <Field label="Loại nhiên liệu" required error={errors.fuelType}>
            <Select value={f.fuelType} disabled={!!base} onChange={e => set('fuelType', e.target.value)}><option value="">— Chọn —</option>{catalog.fuelTypes.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
          </Field>
        ) : (
          <Field label="Loại chi tiết" required error={errors.subType} hint="Ví dụ: LUOI_DIEN_MIEN_BAC, XE_TAI_10T, BE_TONG_THAI. Bản ghi dùng đúng mã này.">
            <Input value={f.subType} disabled={!!base} maxLength={50} onChange={e => set('subType', e.target.value.toUpperCase())} />
          </Field>)}
        <Field label="Đơn vị của dữ liệu hoạt động" required error={errors.unit} hint="Hệ số tính bằng kg CO2e trên một đơn vị này.">
          <Select value={f.unit} onChange={e => set('unit', e.target.value)}>
            {catalog.units.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}
            {t === 'MATERIAL' && ['M', 'M2', 'BAO', 'CAI', 'CAY', 'VIEN', 'TAM', 'CUON', 'BO'].map(u => <option key={u} value={u}>{u}</option>)}
          </Select>
        </Field>
        <Field label="Giá trị (kg CO2e / đơn vị)" required error={errors.value}><Input inputMode="decimal" value={f.value} onChange={e => set('value', e.target.value)} /></Field>
        <Field label="Cơ sở khí"><Select value={f.gasBasis} onChange={e => set('gasBasis', e.target.value)}><option value="CO2E">CO2e</option><option value="CO2">Chỉ CO2</option></Select></Field>
        <div className="sm:col-span-2"><Field label="Nguồn hệ số" required error={errors.source}><Input value={f.source} maxLength={500} onChange={e => set('source', e.target.value)} /></Field></div>
        <Field label="Năm áp dụng" required error={errors.sourceYear}><Input inputMode="numeric" value={f.sourceYear} maxLength={4} onChange={e => set('sourceYear', e.target.value)} /></Field>
        <Field label="Phiên bản" required error={errors.versionLabel}><Input value={f.versionLabel} maxLength={50} onChange={e => set('versionLabel', e.target.value)} /></Field>
        <Field label="Phạm vi tính" required>
          <Select value={f.boundary} onChange={e => set('boundary', e.target.value)}>{catalog.boundaries.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
        </Field>
        <Field label="Khu vực"><Input value={f.region} maxLength={100} onChange={e => set('region', e.target.value)} /></Field>
        <Field label="Hiệu lực từ" required error={errors.validFrom}><Input type="date" value={f.validFrom} onChange={e => set('validFrom', e.target.value)} /></Field>
        <Field label="Hiệu lực đến" error={errors.validTo}><Input type="date" value={f.validTo} onChange={e => set('validTo', e.target.value)} /></Field>
        <div className="sm:col-span-2"><Field label="Phương pháp tính" required error={errors.method}><Textarea rows={2} value={f.method} maxLength={1000} onChange={e => set('method', e.target.value)} /></Field></div>
        <div className="sm:col-span-2"><Field label="Ghi chú"><Textarea rows={2} value={f.note} maxLength={1000} onChange={e => set('note', e.target.value)} /></Field></div>
      </div>
    </Modal>
  );
}

function FactorDetail({ f, canManage, canVerify, onClose, onSupersede, onChanged }: {
  f: FactorDto; canManage: boolean; canVerify: boolean; onClose: () => void; onSupersede: () => void; onChanged: (f: FactorDto) => void;
}) {
  const userId = useAuth(s => s.me?.userId);
  const own = f.createdBy === userId;
  const [reason, setReason] = useState('');
  const [doc, setDoc] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState<string | null>(null);
  const run = async (key: string, fn: () => Promise<FactorDto>, ok: string) => {
    setBusy(key);
    try { onChanged(await fn()); toast.success(ok); } catch (err) { toast.error(err); } finally { setBusy(null); }
  };
  const active = f.status === 'ACTIVE';
  return (
    <Modal open onClose={onClose} size="lg" title={`Hệ số ${f.factorCode}`} description={f.name}
      footer={<>{canManage && active && <Button variant="secondary" onClick={onSupersede}>Thay thế bằng hệ số mới</Button>}<Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      <dl className="grid gap-x-4 gap-y-2 text-sm sm:grid-cols-2">
        {([
          ['Giá trị', `${fmtQty(f.value)} kg ${f.gasBasis} / ${f.unit}`], ['Nguồn', f.source], ['Năm / phiên bản', `${f.sourceYear} · ${f.versionLabel}`],
          ['Phạm vi', f.boundary], ['Phương pháp', f.method], ['Hiệu lực', `${fmtDate(f.validFrom)} – ${f.validTo ? fmtDate(f.validTo) : '…'}`],
          ['Người nhập', `${f.createdByName ?? ''} · ${fmtDateTime(f.createdAt)}`], ['Số bản ghi đang dùng', String(f.usedBy)],
          ['Xác minh', f.verificationStatus === 'VERIFIED' ? `${f.verifiedByName ?? ''} · ${fmtDateTime(f.verifiedAt)}` : 'Chưa xác minh'],
          ['Thay thế cho', f.supersedesCode ?? '—'],
        ] as const).map(([k, v]) => <div key={k}><dt className="text-ink-muted">{k}</dt><dd className="font-medium break-words">{v}</dd></div>)}
      </dl>
      {f.status === 'RETIRED' && <Alert tone="info" className="mt-3">Ngừng dùng: {f.retiredReason}</Alert>}
      {canVerify && active && f.verificationStatus === 'UNVERIFIED' && own && (
        <p className="mt-4 border-t border-line pt-3 text-sm text-ink-muted" data-testid="esg-own-factor">Bạn đã nhập hệ số này nên không thể tự xác minh – cần một người phụ trách ESG khác đối chiếu với tài liệu nguồn.</p>)}
      {canVerify && active && f.verificationStatus === 'UNVERIFIED' && !own && (
        <div className="mt-4 space-y-2 border-t border-line pt-3">
          <h3 className="text-sm font-semibold">Xác minh với tài liệu nguồn</h3>
          <p className="text-xs text-ink-muted">Người nhập hệ số không được tự xác minh. Chỉ xác minh khi đã đối chiếu giá trị với tài liệu công bố.</p>
          <Field label="Tài liệu nguồn" required><DocumentPicker value={doc.id} valueLabel={doc.label} onChange={(id, label) => setDoc({ id, label })} /></Field>
          <Field label="Ghi chú xác minh"><Input value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
          <Button variant="success" icon={<ShieldCheck className="h-4 w-4" />} disabled={!doc.id} loading={busy === 'verify'}
            onClick={() => run('verify', () => carbonApi.verifyFactor(f.id, doc.id, note.trim() || undefined), 'Đã xác minh hệ số.')}>Xác minh</Button>
        </div>)}
      {canManage && active && (
        <div className="mt-4 flex flex-wrap items-end gap-2 border-t border-line pt-3">
          <div className="min-w-[14rem] flex-1"><Field label="Lý do ngừng dùng"><Input value={reason} maxLength={500} onChange={e => setReason(e.target.value)} /></Field></div>
          <Button variant="danger" icon={<Trash2 className="h-4 w-4" />} disabled={!reason.trim()} loading={busy === 'retire'}
            onClick={() => run('retire', () => carbonApi.retireFactor(f.id, reason.trim()), 'Đã ngừng dùng hệ số – các bản ghi liên quan được tính lại.')}>Ngừng dùng</Button>
        </div>)}
    </Modal>
  );
}

// ------------------------------------------------------------------ insights
function InsightsTab() {
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const q = useQuery({ queryKey: ['esg-insights', project.id], queryFn: () => carbonApi.insights(project.id ?? undefined) });
  return (
    <div className="space-y-4">
      <div className="max-w-md"><Field label="Dự án (bỏ trống = tất cả dự án trong phạm vi)">
        <ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field></div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (<>
        <Alert tone="info">{q.data.note}</Alert>
        <Card>
          <CardHeader title="Tiêu hao bất thường" subtitle="Nhiên liệu/giờ vượt 2 lần trung vị của chính máy (≥ 5 nhật ký); điện tháng vượt 1,5 lần trung bình 3 tháng trước." />
          {q.data.anomalies.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted sm:px-5">Không phát hiện bất thường trong 12 tháng gần nhất.</p> : (
            <ul className="divide-y divide-line" data-testid="esg-anomalies">{q.data.anomalies.map((a, i) => (
              <li key={`${a.kind}-${a.activityId ?? i}`} className="px-4 py-3 text-sm sm:px-5">
                <div className="flex items-start gap-2"><Badge tone={a.severity === 'WARNING' ? 'warning' : 'info'}>{a.severity === 'WARNING' ? 'Cảnh báo' : 'Lưu ý'}</Badge><span>{a.message}</span></div>
                <ul className="mt-1 list-disc pl-10 text-xs text-ink-muted">{a.evidence.map(e => <li key={e}>{e}</li>)}</ul>
              </li>))}</ul>)}
        </Card>
        <Card>
          <CardHeader title="Gợi ý giảm phát thải, tiết kiệm điện / nhiên liệu" />
          {q.data.suggestions.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted sm:px-5">Chưa đủ dữ liệu để đưa ra gợi ý.</p> : (
            <ul className="divide-y divide-line" data-testid="esg-suggestions">{q.data.suggestions.map(s => (
              <li key={s.code} className="px-4 py-3 text-sm sm:px-5">
                <p className="font-medium">{s.title}</p><p className="text-ink-muted">{s.detail}</p>
                <ul className="mt-1 list-disc pl-5 text-xs text-ink-muted">{s.evidence.map(e => <li key={e}>{e}</li>)}</ul>
              </li>))}</ul>)}
        </Card>
      </>)}
    </div>
  );
}

// ------------------------------------------------------------------ material options
type Opt = { label: string; materialId: number | null; materialLabel: string | null; quantity: string; unit: string };
function OptionsTab() {
  const [opts, setOpts] = useState<Opt[]>([
    { label: 'Phương án A', materialId: null, materialLabel: null, quantity: '', unit: '' },
    { label: 'Phương án B', materialId: null, materialLabel: null, quantity: '', unit: '' },
  ]);
  const [res, setRes] = useState<MaterialOptionsResult | null>(null);
  const [busy, setBusy] = useState(false);
  const upd = (i: number, p: Partial<Opt>) => setOpts(s => s.map((o, j) => (j === i ? { ...o, ...p } : o)));
  const run = async () => {
    if (opts.some(o => !o.materialId || !(Number(o.quantity.replace(',', '.')) > 0))) { toast.error('Mỗi phương án cần vật tư và khối lượng lớn hơn 0.'); return; }
    setBusy(true);
    try {
      setRes(await carbonApi.materialOptions(opts.map(o => ({ label: o.label.trim() || null, materialId: o.materialId, quantity: Number(o.quantity.replace(',', '.')), unit: o.unit.trim() || null }))));
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="So sánh phát thải phương án vật liệu" subtitle="Dùng hệ số vật liệu đã cấu hình; phương án chưa có hệ số được báo rõ, không tính bằng 0." />
      <CardBody className="space-y-3">
        {opts.map((o, i) => (
          <div key={i} className="grid gap-2 sm:grid-cols-[10rem_1fr_8rem_6rem_auto] sm:items-end">
            <Field label="Tên phương án"><Input value={o.label} maxLength={100} onChange={e => upd(i, { label: e.target.value })} /></Field>
            <Field label="Vật tư"><MaterialPicker value={o.materialId} valueLabel={o.materialLabel} onChange={(id, label) => upd(i, { materialId: id, materialLabel: label })} /></Field>
            <Field label="Khối lượng"><Input inputMode="decimal" value={o.quantity} onChange={e => upd(i, { quantity: e.target.value })} /></Field>
            <Field label="Đơn vị" hint="Trống = ĐVT gốc"><Input value={o.unit} maxLength={20} onChange={e => upd(i, { unit: e.target.value.toUpperCase() })} /></Field>
            <Button variant="ghost" size="sm" disabled={opts.length <= 2} aria-label={`Bỏ ${o.label}`} onClick={() => setOpts(s => s.filter((_, j) => j !== i))}>Bỏ</Button>
          </div>))}
        <div className="flex gap-2">
          <Button variant="secondary" size="sm" disabled={opts.length >= 10} onClick={() => setOpts(s => [...s, { label: `Phương án ${String.fromCharCode(65 + s.length)}`, materialId: null, materialLabel: null, quantity: '', unit: '' }])}>Thêm phương án</Button>
          <Button size="sm" loading={busy} onClick={run}>So sánh</Button>
        </div>
        {res && (<>
          <div className="overflow-x-auto">
            <table className="w-full text-sm" data-testid="esg-options">
              <caption className="sr-only">Kết quả so sánh phương án vật liệu</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                {['Phương án', 'Vật tư', 'Khối lượng', 'Phát thải', 'Chênh lệch so với phương án đầu', 'Hệ số'].map((h, i) => <th key={h} scope="col" className={i >= 2 && i <= 4 ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
              </tr></thead>
              <tbody className="divide-y divide-line">{res.options.map(o => (
                <tr key={o.label}>
                  <th scope="row" className="px-3 py-2 text-left font-medium">{o.label}</th>
                  <td className="px-3 py-2">{o.materialCode} – {o.materialName}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtQty(o.quantity)} {o.unit}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{o.status === 'CALCULATED' ? fmtCo2(o.emissionKg) : <Badge tone={calcStatusTone(o.status)}>{calcStatusLabel[o.status]}</Badge>}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{o.differenceKg == null ? '—' : `${o.differenceKg > 0 ? '+' : ''}${fmtCo2(o.differenceKg)}`}</td>
                  <td className="px-3 py-2 text-xs">{o.factorCode ? `${o.factorCode} · ${o.factorSource} (${o.factorSourceYear})` : o.note}</td>
                </tr>))}</tbody>
            </table>
          </div>
          <Alert tone="info">{res.note}</Alert>
        </>)}
      </CardBody>
    </Card>
  );
}

// ------------------------------------------------------------------ targets
function TargetsTab() {
  const qc = useQueryClient();
  const canManage = useCan(P.esg.reportManage);
  const q = useQuery({ queryKey: ['esg-targets'], queryFn: () => carbonApi.targets() });
  const [open, setOpen] = useState(false);
  const [f, setF] = useState({ year: String(new Date().getFullYear()), scope: '', type: 'ABSOLUTE', value: '', baseline: '', baselineYear: '', note: '' });
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true);
    try {
      await carbonApi.createTarget({
        projectId: project.id, targetYear: Number(f.year) || null, scope: f.scope ? Number(f.scope) : null, targetType: f.type,
        targetValue: f.value === '' ? null : Number(f.value.replace(',', '.')), baselineValue: f.baseline ? Number(f.baseline.replace(',', '.')) : null,
        baselineYear: f.baselineYear ? Number(f.baselineYear) : null, note: f.note.trim() || null,
      });
      toast.success('Đã thêm mục tiêu.'); setOpen(false); qc.invalidateQueries({ queryKey: ['esg-targets'] });
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  const archive = async (id: number) => { try { await carbonApi.archiveTarget(id); qc.invalidateQueries({ queryKey: ['esg-targets'] }); toast.success('Đã lưu trữ mục tiêu.'); } catch (err) { toast.error(err); } };
  return (
    <Card>
      <CardHeader title="Mục tiêu phát thải" subtitle="Mục tiêu nội bộ do doanh nghiệp đặt; tiến độ so sánh với phát thải đã tính của năm mục tiêu."
        actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm mục tiêu</Button>} />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0 ? <EmptyState title="Chưa có mục tiêu" /> : (
        <ul className="divide-y divide-line" data-testid="esg-targets">{q.data.map(t => (
          <li key={t.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
            <span>{t.projectCode ?? 'Toàn doanh nghiệp'} · năm {t.targetYear} · {t.scope ? `Scope ${t.scope}` : 'tất cả scope'} ·{' '}
              {t.targetType === 'ABSOLUTE' ? `tối đa ${fmtQty(t.targetValue)} t CO2e` : `tối đa ${fmtQty(t.targetValue)} kg CO2e/m²`}
              {t.baselineValue != null && <span className="text-ink-muted"> (cơ sở {fmtQty(t.baselineValue)}{t.baselineYear ? ` năm ${t.baselineYear}` : ''})</span>}</span>
            {canManage && <Button size="sm" variant="ghost" icon={<Archive className="h-4 w-4" />} onClick={() => archive(t.id)}>Lưu trữ</Button>}
          </li>))}</ul>)}
      <Modal open={open} onClose={() => setOpen(false)} title="Thêm mục tiêu phát thải"
        footer={<><Button variant="secondary" onClick={() => setOpen(false)}>Hủy</Button><Button onClick={save} loading={busy}>Lưu</Button></>}>
        <div className="grid gap-3 sm:grid-cols-2">
          <div className="sm:col-span-2"><Field label="Dự án (trống = toàn doanh nghiệp)"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field></div>
          <Field label="Năm mục tiêu" required><Input inputMode="numeric" value={f.year} onChange={e => setF(s => ({ ...s, year: e.target.value }))} /></Field>
          <Field label="Scope"><Select value={f.scope} onChange={e => setF(s => ({ ...s, scope: e.target.value }))}><option value="">Tất cả</option><option value="1">1</option><option value="2">2</option><option value="3">3</option></Select></Field>
          <Field label="Loại" required><Select value={f.type} onChange={e => setF(s => ({ ...s, type: e.target.value }))}><option value="ABSOLUTE">Tuyệt đối (t CO2e)</option><option value="INTENSITY">Cường độ (kg CO2e/m²)</option></Select></Field>
          <Field label="Giá trị mục tiêu" required><Input inputMode="decimal" value={f.value} onChange={e => setF(s => ({ ...s, value: e.target.value }))} /></Field>
          <Field label="Giá trị cơ sở"><Input inputMode="decimal" value={f.baseline} onChange={e => setF(s => ({ ...s, baseline: e.target.value }))} /></Field>
          <Field label="Năm cơ sở"><Input inputMode="numeric" value={f.baselineYear} onChange={e => setF(s => ({ ...s, baselineYear: e.target.value }))} /></Field>
          <div className="sm:col-span-2"><Field label="Ghi chú"><Textarea rows={2} value={f.note} maxLength={1000} onChange={e => setF(s => ({ ...s, note: e.target.value }))} /></Field></div>
        </div>
      </Modal>
    </Card>
  );
}

// ------------------------------------------------------------------ reports
function ReportsTab() {
  const qc = useQueryClient();
  const canManage = useCan(P.esg.reportManage);
  const q = useQuery({ queryKey: ['esg-reports'], queryFn: () => carbonApi.reports({ includeArchived: true }) });
  const [open, setOpen] = useState(false);
  const [view, setView] = useState<ReportDto | null>(null);
  const [f, setF] = useState({ title: '', from: `${new Date().getFullYear()}-01-01`, to: new Date().toISOString().slice(0, 10) });
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [busy, setBusy] = useState(false);
  const create = async () => {
    if (!f.title.trim()) { toast.error('Nhập tiêu đề báo cáo.'); return; }
    setBusy(true);
    try {
      const r = await carbonApi.createReport({ title: f.title.trim(), projectId: project.id, periodFrom: f.from, periodTo: f.to });
      toast.success(`Đã tạo báo cáo nháp ${r.header.reportNo}.`); setOpen(false); setView(r); qc.invalidateQueries({ queryKey: ['esg-reports'] });
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  const openReport = async (id: number) => { try { setView(await carbonApi.report(id)); } catch (err) { toast.error(err); } };
  const archive = async (id: number) => {
    try { setView(await carbonApi.archiveReport(id)); qc.invalidateQueries({ queryKey: ['esg-reports'] }); toast.success('Đã lưu trữ báo cáo.'); } catch (err) { toast.error(err); }
  };
  return (
    <Card>
      <CardHeader title="Báo cáo ESG nháp" subtitle="Ảnh chụp số liệu, hệ số đã dùng, giả định và dữ liệu còn thiếu. Luôn là BẢN NHÁP – không phải báo cáo đã kiểm toán hay chứng nhận."
        actions={canManage && <Button size="sm" icon={<FileText className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo báo cáo nháp</Button>} />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0 ? <EmptyState title="Chưa có báo cáo" /> : (
        <ul className="divide-y divide-line" data-testid="esg-reports">{q.data.map(r => (
          <li key={r.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
            <button type="button" className="text-left text-primary hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" onClick={() => openReport(r.id)}>
              {r.reportNo} – {r.title}</button>
            <span className="text-ink-muted">{r.projectCode ?? 'Toàn doanh nghiệp'} · {fmtDate(r.periodFrom)} – {fmtDate(r.periodTo)} · <Badge tone={r.status === 'DRAFT' ? 'warning' : 'neutral'}>{r.status === 'DRAFT' ? 'Bản nháp' : 'Lưu trữ'}</Badge></span>
          </li>))}</ul>)}
      <Modal open={open} onClose={() => setOpen(false)} title="Tạo báo cáo ESG nháp"
        footer={<><Button variant="secondary" onClick={() => setOpen(false)}>Hủy</Button><Button onClick={create} loading={busy}>Tạo</Button></>}>
        <div className="grid gap-3 sm:grid-cols-2">
          <div className="sm:col-span-2"><Field label="Tiêu đề" required><Input value={f.title} maxLength={255} onChange={e => setF(s => ({ ...s, title: e.target.value }))} /></Field></div>
          <div className="sm:col-span-2"><Field label="Dự án (trống = toàn doanh nghiệp)"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field></div>
          <Field label="Từ ngày" required><Input type="date" value={f.from} onChange={e => setF(s => ({ ...s, from: e.target.value }))} /></Field>
          <Field label="Đến ngày" required><Input type="date" value={f.to} onChange={e => setF(s => ({ ...s, to: e.target.value }))} /></Field>
        </div>
      </Modal>
      {view && (
        <Modal open onClose={() => setView(null)} size="xl" title={`${view.header.reportNo} – ${view.header.title}`}
          description={`${view.header.projectCode ?? 'Toàn doanh nghiệp'} · ${fmtDate(view.header.periodFrom)} – ${fmtDate(view.header.periodTo)}`}
          footer={<>{canManage && view.header.status === 'DRAFT' && <Button variant="secondary" icon={<Archive className="h-4 w-4" />} onClick={() => archive(view.header.id)}>Lưu trữ</Button>}
            <Button variant="secondary" onClick={() => setView(null)}>Đóng</Button></>}>
          <div className="space-y-4" data-testid="esg-report">
            <Alert tone="warning"><strong>{view.content.status}.</strong> {view.content.disclaimer}</Alert>
            <DashboardView d={view.content.figures} company={view.header.projectId == null} />
            <section><h3 className="text-sm font-semibold">Hệ số đã dùng</h3>
              {view.content.factors.length === 0 ? <p className="text-sm text-ink-muted">Không có.</p> : (
                <ul className="mt-1 list-disc space-y-1 pl-5 text-sm">{view.content.factors.map(x => (
                  <li key={x.factorCode}>{x.factorCode} – {x.name}: {fmtQty(x.value)} kg {x.gasBasis}/{x.unit} · {x.source} ({x.sourceYear}, {x.versionLabel}, {x.boundary}) ·{' '}
                    {x.verificationStatus === 'VERIFIED' ? 'đã xác minh' : 'chưa xác minh'} · {x.records} bản ghi</li>))}</ul>)}
            </section>
            <section><h3 className="text-sm font-semibold">Dữ liệu còn thiếu</h3>
              <ul className="mt-1 list-disc space-y-1 pl-5 text-sm" data-testid="esg-report-gaps">{view.content.dataGaps.length === 0 ? <li>Không có.</li> : view.content.dataGaps.map(g => <li key={g}>{g}</li>)}</ul>
            </section>
            <section><h3 className="text-sm font-semibold">Chưa bao gồm</h3>
              <ul className="mt-1 list-disc space-y-1 pl-5 text-sm">{view.content.notIncluded.map(g => <li key={g}>{g}</li>)}</ul>
            </section>
            <p className="text-xs text-ink-muted">Tạo lúc {fmtDateTime(view.content.generatedAt)} bởi {view.header.createdByName ?? '—'}.</p>
          </div>
        </Modal>)}
    </Card>
  );
}

// ------------------------------------------------------------------ equipment fuel type
function EquipmentTab({ catalog }: { catalog: CarbonCatalog }) {
  const qc = useQueryClient();
  const canManage = useCan(P.eqp.manage);
  const q = useQuery({ queryKey: ['esg-equipment'], queryFn: carbonApi.equipment });
  const set = async (id: number, v: string) => {
    try {
      const r = await carbonApi.setFuel(id, v || null);
      toast.success(`Đã cập nhật ${r.equipmentCode}; nhật ký nhiên liệu được tính lại.`);
      qc.invalidateQueries({ queryKey: ['esg-equipment'] });
    } catch (err) { toast.error(err); }
  };
  return (
    <Card>
      <CardHeader title="Loại nhiên liệu của thiết bị" subtitle="Nhiên liệu trong nhật ký thiết bị chỉ được quy đổi phát thải khi biết thiết bị dùng loại nhiên liệu nào." />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0 ? <EmptyState title="Chưa có thiết bị" /> : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm" data-testid="esg-equipment">
            <caption className="sr-only">Loại nhiên liệu của thiết bị</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
              {['Thiết bị', 'Sở hữu', 'Nhiên liệu'].map(h => <th key={h} scope="col" className="px-3 py-2 text-left">{h}</th>)}
            </tr></thead>
            <tbody className="divide-y divide-line">{q.data.map(e => (
              <tr key={e.id}>
                <th scope="row" className="px-3 py-2 text-left font-normal">{e.equipmentCode} – {e.equipmentName}</th>
                <td className="px-3 py-2">{e.ownershipType === 'RENTED' ? 'Thuê (Scope 3)' : e.ownershipType === 'LEASED' ? 'Thuê tài chính (Scope 1)' : 'Sở hữu (Scope 1)'}</td>
                <td className="px-3 py-2">{canManage ? (
                  <Select aria-label={`Nhiên liệu của ${e.equipmentCode}`} value={e.fuelType ?? ''} onChange={ev => set(e.id, ev.target.value)}>
                    <option value="">— Chưa khai báo —</option>{catalog.equipmentFuelTypes.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}
                  </Select>) : (catalog.equipmentFuelTypes.find(o => o.code === e.fuelType)?.name ?? <span className="text-ink-muted">Chưa khai báo</span>)}</td>
              </tr>))}</tbody>
          </table>
        </div>)}
    </Card>
  );
}

