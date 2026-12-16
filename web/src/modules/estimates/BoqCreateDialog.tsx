import { useLayoutEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Field, Input, Modal, Select, toast } from '../../design-system';
import { ProjectPicker } from '../../components/EntityPicker';
import { boqApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import { boqType } from '../../utils/labels';

/**
 * New BOQ (estimate) of one project or one tender package – the API enforces exactly one owner and the caller's scope on it.
 * Without a fixed owner (the "Dự toán công trình" list) the user picks the project; tender BOQs are created from the tender.
 */
export function BoqCreateDialog({ open, onClose, projectId, tenderPackageId }: { open: boolean; onClose: () => void; projectId?: number; tenderPackageId?: number }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  // CONSTRUCTION (V066): how the work is built and costed, by WBS – never a revenue BOQ
  const types = tenderPackageId ? ['TENDER'] : ['CONTRACT', 'BASELINE', 'VARIATION', 'CONSTRUCTION'];
  const [f, setF] = useState({ boqName: '', boqType: types[0], projectId: null as number | null, projectLabel: null as string | null });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const pickProject = projectId == null && tenderPackageId == null;
  useLayoutEffect(() => { if (open) { setErrs({}); setF({ boqName: '', boqType: tenderPackageId ? 'TENDER' : 'CONTRACT', projectId: null, projectLabel: null }); } }, [open, tenderPackageId]);
  const create = async () => {
    const owner = projectId ?? f.projectId;
    const fe: Record<string, string> = {};
    if (pickProject && !owner) fe.projectId = 'Chọn dự án.';
    if (!f.boqName.trim()) fe.boqName = 'Nhập tên dự toán.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const b = await boqApi.create({ boqName: f.boqName.trim(), boqType: f.boqType, projectId: tenderPackageId ? null : owner ?? null, tenderPackageId: tenderPackageId ?? null, currencyCode: 'VND' });
      qc.invalidateQueries({ queryKey: ['boqs'] }); toast.success(`Đã tạo ${b.boqNo}.`); onClose(); nav(`/boqs/${b.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Tạo dự toán (BOQ)"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={create}>Tạo</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        {pickProject && <Field label="Dự án" required error={errs.projectId}>
          <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} /></Field>}
        <Field label="Tên BOQ" required error={errs.boqName}><Input value={f.boqName} onChange={e => setF({ ...f, boqName: e.target.value })} /></Field>
        <Field label="Loại" error={errs.boqType}><Select value={f.boqType} onChange={e => setF({ ...f, boqType: e.target.value })}>{types.map(t => <option key={t} value={t}>{boqType[t]}</option>)}</Select></Field>
      </div>
    </Modal>
  );
}
