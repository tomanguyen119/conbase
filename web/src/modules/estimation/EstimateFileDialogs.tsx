import { useLayoutEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Field, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { EntityPicker, ProjectPicker } from '../../components/EntityPicker';
import { PartnerPicker } from '../../components/PartnerPicker';
import { boqApi, tenderApi } from '../../services/commercialApi';
import { estimateFileApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import type { EstimateFileDetail, EstimateTypeDto } from '../../types/estimation';
import { boqStatus } from '../../utils/labels';

/** Tender packages the user may see (the API applies tender permission). */
export function TenderPicker(p: { value: number | null; valueLabel?: string | null; onChange: (id: number | null, label: string | null) => void; id?: string }) {
  return <EntityPicker {...p} queryKey="tender" placeholder="Tìm gói thầu theo mã, tên…" emptyText="Không có gói thầu phù hợp"
    search={async q => (await tenderApi.list({ search: q || undefined, pageSize: 20 })).items.map(t => ({ id: t.id, label: `${t.packageCode} – ${t.packageName}`, sub: t.investorName }))} />;
}

export const useEstimateTypes = () => useQuery({ queryKey: ['estimate-types'], queryFn: estimateFileApi.types, staleTime: 60_000 });

interface Form {
  fileName: string; fileType: string; projectId: number | null; projectLabel: string | null; tenderPackageId: number | null; tenderLabel: string | null;
  workItemName: string; investorPartnerId: number | null; investorPartnerLabel: string | null; investorName: string; location: string; fundingSource: string;
  workType: string; workGrade: string; preparedBy: string; checkedBy: string; preparedDate: string; description: string; quantityDecimals: string; firstVariantName: string;
}
const empty = (type = ''): Form => ({
  fileName: '', fileType: type, projectId: null, projectLabel: null, tenderPackageId: null, tenderLabel: null, workItemName: '', investorPartnerId: null,
  investorPartnerLabel: null, investorName: '', location: '', fundingSource: '', workType: '', workGrade: '', preparedBy: '', checkedBy: '', preparedDate: '',
  description: '', quantityDecimals: '3', firstVariantName: '',
});
const o = (s: string) => s.trim() || null;

/**
 * Creates or edits an estimate dossier (hồ sơ dự toán). Type, project and tender package are fixed once created – a different purpose is a new dossier.
 * Only the types switched on for the company are offered (Tổng mức đầu tư is off until an administrator switches it on).
 */
export function EstimateFileDialog({ open, onClose, file, projectId, tenderPackageId }: {
  open: boolean; onClose: () => void; file?: EstimateFileDetail; projectId?: number; tenderPackageId?: number;
}) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const types = useEstimateTypes();
  const enabled = (types.data ?? []).filter(t => t.isEnabled || t.fileType === file?.fileType);
  const [f, setF] = useState<Form>(empty());
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (file) setF({
      fileName: file.fileName, fileType: file.fileType, projectId: file.projectId, projectLabel: file.projectCode ? `${file.projectCode} – ${file.projectName}` : null,
      tenderPackageId: file.tenderPackageId, tenderLabel: file.packageCode ? `${file.packageCode} – ${file.packageName}` : null, workItemName: file.workItemName ?? '',
      investorPartnerId: file.investorPartnerId, investorPartnerLabel: file.investorPartnerName, investorName: file.investorName ?? '', location: file.location ?? '',
      fundingSource: file.fundingSource ?? '', workType: file.workType ?? '', workGrade: file.workGrade ?? '', preparedBy: file.preparedBy ?? '', checkedBy: file.checkedBy ?? '',
      preparedDate: file.preparedDate ?? '', description: file.description ?? '', quantityDecimals: '3', firstVariantName: '',
    });
    else setF({ ...empty(tenderPackageId ? 'TENDER' : ''), projectId: projectId ?? null, tenderPackageId: tenderPackageId ?? null });
  }, [open, file, projectId, tenderPackageId]);
  const type: EstimateTypeDto | undefined = enabled.find(t => t.fileType === f.fileType);
  const isTender = f.fileType === 'TENDER';
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.fileType) fe.fileType = 'Chọn loại hồ sơ.';
    if (!f.fileName.trim()) fe.fileName = 'Nhập tên hồ sơ.';
    if (!file && isTender && !f.tenderPackageId) fe.tenderPackageId = 'Chọn gói thầu.';
    if (!file && !isTender && f.fileType && !f.projectId) fe.projectId = 'Chọn dự án.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        fileName: f.fileName.trim(), fileType: f.fileType, projectId: isTender ? null : f.projectId, tenderPackageId: isTender ? f.tenderPackageId : null, currencyCode: 'VND',
        workItemName: o(f.workItemName), investorPartnerId: f.investorPartnerId, investorName: o(f.investorName), location: o(f.location), fundingSource: o(f.fundingSource),
        workType: o(f.workType), workGrade: o(f.workGrade), preparedBy: o(f.preparedBy), checkedBy: o(f.checkedBy), preparedDate: o(f.preparedDate), description: o(f.description),
        quantityDecimals: file ? null : Number(f.quantityDecimals), firstVariantName: file ? null : o(f.firstVariantName), rowVersion: file?.rowVersion ?? null,
      };
      const r = file ? await estimateFileApi.update(file.id, body) : await estimateFileApi.create(body);
      qc.invalidateQueries({ queryKey: ['estimate-files'] });
      qc.setQueryData(['estimate-file', r.id], r);
      toast.success(file ? 'Đã cập nhật hồ sơ.' : `Đã tạo hồ sơ ${r.fileNo}.`);
      onClose();
      if (!file) nav(`/estimate-files/${r.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const t = (k: keyof Form, label: string, cls = 'sm:col-span-3', extra?: Partial<{ type: string; placeholder: string }>) => (
    <Field label={label} className={cls} error={errs[k]}><Input value={f[k] as string} onChange={e => setF({ ...f, [k]: e.target.value })} {...extra} /></Field>);
  return (
    <Modal open={open} onClose={onClose} size="lg" title={file ? `Sửa hồ sơ ${file.fileNo}` : 'Tạo hồ sơ dự toán'}
      description={file ? 'Loại hồ sơ, dự án và gói thầu không đổi được sau khi tạo.' : 'Mỗi hồ sơ có các phương án (A, B…) và các phiên bản của từng phương án; hồ sơ mới có sẵn phương án A, phiên bản 1.'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>{file ? 'Lưu' : 'Tạo hồ sơ'}</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-6">
        <Field label="Loại hồ sơ" required className="sm:col-span-3" error={errs.fileType} hint={type?.description ?? undefined}>
          <Select value={f.fileType} disabled={!!file} onChange={e => setF({ ...f, fileType: e.target.value })}>
            <option value="">— Chọn —</option>{enabled.map(x => <option key={x.fileType} value={x.fileType}>{x.displayName}</option>)}</Select>
        </Field>
        {isTender
          ? <Field label="Gói thầu" required className="sm:col-span-3" error={errs.tenderPackageId}>
              {file || tenderPackageId ? <Input value={f.tenderLabel ?? `#${f.tenderPackageId}`} disabled />
                : <TenderPicker value={f.tenderPackageId} valueLabel={f.tenderLabel} onChange={(id, l) => setF({ ...f, tenderPackageId: id, tenderLabel: l })} />}</Field>
          : <Field label="Dự án" required className="sm:col-span-3" error={errs.projectId}>
              {file || projectId ? <Input value={f.projectLabel ?? (f.projectId ? `#${f.projectId}` : '')} disabled />
                : <ProjectPicker value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} />}</Field>}
        {t('fileName', 'Tên hồ sơ', 'sm:col-span-6')}
        {t('workItemName', 'Tên công trình / hạng mục', 'sm:col-span-6')}
        <Field label="Chủ đầu tư (đối tác)" className="sm:col-span-3" error={errs.investorPartnerId}>
          <PartnerPicker value={f.investorPartnerId} valueLabel={f.investorPartnerLabel} onChange={(id, l) => setF({ ...f, investorPartnerId: id, investorPartnerLabel: l })} /></Field>
        {t('investorName', 'Tên chủ đầu tư (nếu chưa có trong danh mục)')}
        {t('location', 'Địa điểm xây dựng')}{t('fundingSource', 'Nguồn vốn')}
        {t('workType', 'Loại công trình', 'sm:col-span-2')}{t('workGrade', 'Cấp công trình', 'sm:col-span-2')}
        {t('preparedDate', 'Ngày lập', 'sm:col-span-2', { type: 'date' })}
        {t('preparedBy', 'Người lập')}{t('checkedBy', 'Người kiểm tra')}
        {!file && <>
          <Field label="Số chữ số thập phân của khối lượng" className="sm:col-span-3" error={errs.quantityDecimals}>
            <Select value={f.quantityDecimals} onChange={e => setF({ ...f, quantityDecimals: e.target.value })}>{[0, 1, 2, 3, 4, 5, 6].map(n => <option key={n} value={n}>{n}</option>)}</Select></Field>
          {t('firstVariantName', 'Tên phương án đầu tiên', 'sm:col-span-3', { placeholder: 'Phương án A' })}
        </>}
        <Field label="Ghi chú" className="sm:col-span-6" error={errs.description}><Textarea value={f.description} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

/** New variant (phương án) – empty or copied from a version of this dossier (lines and takeoff are copied; the copy is independent). */
export function VariantDialog({ open, onClose, file }: { open: boolean; onClose: () => void; file: EstimateFileDetail }) {
  const qc = useQueryClient();
  const internal = file.fileType === 'INTERNAL';
  const sources = useQuery({ queryKey: ['estimate-contract-sources', file.id], queryFn: () => estimateFileApi.contractSources(file.id), enabled: open && internal });
  const [f, setF] = useState({ code: '', name: '', from: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    const used = new Set(file.versions.map(v => v.variantCode));
    const code = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ'.split('').find(c => !used.has(c)) ?? '';
    const latest = [...file.versions].sort((a, b) => b.versionNo - a.versionNo)[0];
    setF({ code, name: code ? `Phương án ${code}` : '', from: latest ? String(latest.boqId) : '' }); setErrs({});
  }, [open, file]);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      const contract = f.from.startsWith('c:');
      const r = await estimateFileApi.addVariant(file.id, {
        variantCode: f.code.trim().toUpperCase(), variantName: o(f.name),
        copyFromBoqId: f.from && !contract ? Number(f.from) : null, fromContractBoqId: contract ? Number(f.from.slice(2)) : null,
      });
      qc.setQueryData(['estimate-file', file.id], r); qc.invalidateQueries({ queryKey: ['estimate-files'] });
      toast.success(`Đã tạo phương án ${f.code.toUpperCase()}.`); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Thêm phương án"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo phương án</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label="Mã phương án" required error={errs.variantCode} hint="Chữ in hoa, số, - hoặc _ (tối đa 10)"><Input value={f.code} maxLength={10} onChange={e => setF({ ...f, code: e.target.value.toUpperCase() })} /></Field>
        <Field label="Tên phương án" className="sm:col-span-2" error={errs.variantName}><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Sao chép từ" className="sm:col-span-3" error={errs.copyFromBoqId ?? errs.fromContractBoqId}
          hint={f.from.startsWith('c:')
            ? 'Lập dự toán nội bộ từ dự toán hợp đồng: sao chép dòng, diễn giải, phân tích đơn giá và ghi nhớ dòng hợp đồng gốc để tính lãi kế hoạch. Dự toán hợp đồng không bị thay đổi.'
            : 'Sao chép toàn bộ dòng và diễn giải khối lượng; sửa phương án mới không ảnh hưởng bản gốc.'}>
          <Select value={f.from} onChange={e => setF({ ...f, from: e.target.value })}><option value="">— Phương án trống —</option>
            <optgroup label="Trong hồ sơ này">
              {file.versions.map(v => <option key={v.boqId} value={v.boqId}>{v.variantCode} v{v.versionNo} · {v.variantName ?? ''} ({boqStatus[v.status]?.label ?? v.status})</option>)}
            </optgroup>
            {internal && (sources.data?.length ?? 0) > 0 && <optgroup label="Dự toán hợp đồng cùng dự án">
              {sources.data!.map(c => <option key={c.boqId} value={`c:${c.boqId}`}>{c.fileNo ?? c.boqNo} v{c.versionNo} · {c.fileName ?? ''} ({boqStatus[c.status]?.label ?? c.status}, {c.items} dòng)</option>)}
            </optgroup>}
          </Select>
        </Field>
      </div>
    </Modal>
  );
}

/** Brings a BOQ made before dossiers existed (with all its versions) into this dossier as a variant – only the link changes, no line is altered. */
export function AttachDialog({ open, onClose, file }: { open: boolean; onClose: () => void; file: EstimateFileDetail }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ boqId: null as number | null, label: null as string | null, code: '', name: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ boqId: null, label: null, code: '', name: '' }); setErrs({}); } }, [open]);
  const save = async () => {
    if (!f.boqId) { setErrs({ boqId: 'Chọn BOQ.' }); return; }
    setBusy(true); setErrs({});
    try {
      const r = await estimateFileApi.attach(file.id, { boqId: f.boqId, variantCode: f.code.trim().toUpperCase(), variantName: o(f.name) });
      qc.setQueryData(['estimate-file', file.id], r); qc.invalidateQueries({ queryKey: ['estimate-files'] }); qc.invalidateQueries({ queryKey: ['boqs'] });
      toast.success('Đã đưa BOQ vào hồ sơ.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Đưa BOQ đã có vào hồ sơ"
      description={`Chỉ BOQ cùng ${file.projectId ? 'dự án' : 'gói thầu'}, cùng loại (${file.boqType}) và chưa thuộc hồ sơ nào. Mọi phiên bản của BOQ đó đi cùng nhau.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Đưa vào hồ sơ</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label="BOQ" required className="sm:col-span-3" error={errs.boqId}>
          <EntityPicker value={f.boqId} valueLabel={f.label} queryKey={`attach-boq-${file.id}`} placeholder="Tìm BOQ theo số, tên…" emptyText="Không có BOQ phù hợp"
            onChange={(id, l) => setF({ ...f, boqId: id, label: l })}
            search={async q => (await boqApi.list({ search: q || undefined, pageSize: 20, projectId: file.projectId ?? undefined, owner: file.projectId ? 'PROJECT' : 'TENDER', boqType: file.boqType })).items
              .filter(b => (file.projectId ? b.projectId === file.projectId : b.tenderPackageId === file.tenderPackageId))
              .map(b => ({ id: b.id, label: `${b.boqNo} v${b.versionNo} – ${b.boqName}`, sub: boqStatus[b.status]?.label }))} />
        </Field>
        <Field label="Mã phương án" required error={errs.variantCode}><Input value={f.code} maxLength={10} onChange={e => setF({ ...f, code: e.target.value.toUpperCase() })} /></Field>
        <Field label="Tên phương án" className="sm:col-span-2" error={errs.variantName}><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}
