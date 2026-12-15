import { useEffect, useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Save } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { PartnerPicker } from '../../components/PartnerPicker';
import { useBranches, useCurrencies, useLookup } from '../../hooks/useLookups';
import { adminApi, projectApi } from '../../services/api';
import { tenderApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import type { ProjectInput } from '../../types/api';
import { fmtNumber, parseNumber } from '../../utils/format';

interface FormState {
  projectCode: string; projectName: string; investorPartnerId: number | null; investorName: string | null; mainContractorPartnerId: number | null; mainContractorName: string | null;
  projectTypeId: string; branchId: string; location: string; contractValue: string; budgetAmount: string; currencyCode: string; startDate: string; plannedEndDate: string;
  projectManagerUserId: string; description: string; rowVersion: string | null;
}
const empty: FormState = { projectCode: '', projectName: '', investorPartnerId: null, investorName: null, mainContractorPartnerId: null, mainContractorName: null, projectTypeId: '', branchId: '', location: '', contractValue: '', budgetAmount: '', currencyCode: 'VND', startDate: '', plannedEndDate: '', projectManagerUserId: '', description: '', rowVersion: null };

function MoneyInput({ value, onChange, ...rest }: { value: string; onChange: (v: string) => void; id?: string; invalid?: boolean }) {
  return <Input inputMode="decimal" value={value} onChange={e => onChange(e.target.value.replace(/[^\d.,]/g, ''))}
    onBlur={() => { const n = parseNumber(value); if (n != null) onChange(fmtNumber(n)); }} className="text-right tabular-nums" {...rest} />;
}

export default function ProjectFormPage() {
  const { id } = useParams();
  const editId = id ? Number(id) : null;
  const nav = useNavigate();
  const qc = useQueryClient();
  const [f, setF] = useState<FormState>(empty);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [formError, setFormError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const types = useLookup('PROJECT_TYPE');
  const currencies = useCurrencies();
  const canSeeUsers = useCan(P.core.userView);
  const branches = useBranches(useCan(P.core.companyView));
  const users = useQuery({ queryKey: ['users-pick'], queryFn: () => adminApi.users({ pageSize: 200, status: 'ACTIVE', sort: 'fullName' }), enabled: canSeeUsers, retry: false });
  const existing = useQuery({ queryKey: ['project', editId], queryFn: () => projectApi.get(editId!), enabled: !!editId });
  // "Khởi tạo dự án" from a won tender package: /projects/new?tenderId=…
  const [sp] = useSearchParams();
  const tenderId = !editId && sp.get('tenderId') ? Number(sp.get('tenderId')) : null;
  const tender = useQuery({ queryKey: ['tender', tenderId], queryFn: () => tenderApi.get(tenderId!), enabled: !!tenderId });
  const valueFromContract = !!existing.data?.investorContract;

  useEffect(() => {
    const t = tender.data;
    if (!t) return;
    setF(s => ({ ...s, projectName: s.projectName || t.packageName, investorPartnerId: t.investorPartnerId, investorName: t.investorName,
      contractValue: s.contractValue || (t.bidPrice != null ? fmtNumber(t.bidPrice) : '') }));
  }, [tender.data]);

  useEffect(() => {
    const p = existing.data;
    if (!p) return;
    setF({ projectCode: p.projectCode, projectName: p.projectName, investorPartnerId: p.investorPartnerId, investorName: p.investorName,
      mainContractorPartnerId: p.mainContractorPartnerId, mainContractorName: p.mainContractorName, projectTypeId: p.projectTypeId ? String(p.projectTypeId) : '',
      branchId: p.branchId ? String(p.branchId) : '', location: p.location ?? '', contractValue: fmtNumber(p.contractValue), budgetAmount: fmtNumber(p.budgetAmount),
      currencyCode: p.currencyCode, startDate: p.startDate ?? '', plannedEndDate: p.plannedEndDate ?? '', projectManagerUserId: p.projectManagerUserId ? String(p.projectManagerUserId) : '',
      description: p.description ?? '', rowVersion: p.rowVersion });
  }, [existing.data]);

  const set = <K extends keyof FormState>(k: K, v: FormState[K]) => setF(s => ({ ...s, [k]: v }));

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const er: Record<string, string> = {};
    if (!f.projectName.trim()) er.projectName = 'Nhập tên dự án.';
    if (!f.investorPartnerId) er.investorPartnerId = 'Chọn chủ đầu tư.';
    const cv = parseNumber(f.contractValue) ?? 0, bu = parseNumber(f.budgetAmount) ?? 0;
    if (cv < 0) er.contractValue = 'Giá trị không được âm.';
    if (bu < 0) er.budgetAmount = 'Ngân sách không được âm.';
    if (f.startDate && f.plannedEndDate && f.plannedEndDate < f.startDate) er.plannedEndDate = 'Ngày hoàn thành phải sau ngày khởi công.';
    setErrors(er); setFormError(undefined);
    if (Object.keys(er).length) return;
    const input: ProjectInput = {
      projectCode: f.projectCode.trim() || null, projectName: f.projectName.trim(), investorPartnerId: f.investorPartnerId!, mainContractorPartnerId: f.mainContractorPartnerId,
      projectTypeId: f.projectTypeId ? Number(f.projectTypeId) : null, branchId: f.branchId ? Number(f.branchId) : null, opportunityId: existing.data?.opportunityId ?? tender.data?.opportunityId ?? null,
      location: f.location.trim() || null, contractValue: cv, budgetAmount: bu, currencyCode: f.currencyCode, startDate: f.startDate || null, plannedEndDate: f.plannedEndDate || null,
      projectManagerUserId: f.projectManagerUserId ? Number(f.projectManagerUserId) : null, description: f.description.trim() || null, rowVersion: f.rowVersion,
    };
    setBusy(true);
    try {
      const saved = editId ? await projectApi.update(editId, input) : tenderId ? await tenderApi.createProject(tenderId, input) : await projectApi.create(input);
      if (tenderId) { qc.invalidateQueries({ queryKey: ['tender', tenderId] }); qc.invalidateQueries({ queryKey: ['tenders'] }); }
      qc.invalidateQueries({ queryKey: ['projects'] }); qc.invalidateQueries({ queryKey: ['project', saved.id] }); qc.invalidateQueries({ queryKey: ['dashboard'] });
      toast.success(editId ? 'Đã cập nhật dự án.' : `Đã tạo dự án ${saved.projectCode}.`);
      nav(`/projects/${saved.id}`, { replace: true });
    } catch (err) {
      if (err instanceof HttpError) { setErrors(err.fieldErrors); setFormError(err.message); } else setFormError(String(err));
    } finally { setBusy(false); }
  };

  if ((editId && existing.isLoading) || (tenderId && tender.isLoading)) return <PageLoader />;
  if (existing.error) return <ErrorState error={existing.error} />;
  if (tender.error) return <ErrorState error={tender.error} />;
  const t = tender.data;
  const tenderBlocked = !!t && (t.status !== 'WON' || t.projectId != null);

  return (
    <form onSubmit={submit} noValidate>
      <PageHeader title={editId ? `Sửa dự án ${existing.data?.projectCode ?? ''}` : t ? 'Khởi tạo dự án từ gói thầu' : 'Tạo dự án'}
        subtitle={editId ? undefined : 'Dự án mới ở trạng thái Chuẩn bị; cần trình duyệt để chuyển sang Đang thi công.'}
        actions={<><Button variant="secondary" onClick={() => nav(-1)}>Hủy</Button><Button type="submit" loading={busy} disabled={tenderBlocked} icon={<Save className="h-4 w-4" />}>Lưu</Button></>} />
      {t && !tenderBlocked && <Alert tone="info" className="mb-4">Khởi tạo từ gói thầu đã trúng <Link className="font-medium text-primary hover:underline" to={`/tenders/${t.id}`}>{t.packageCode} – {t.packageName}</Link>: chủ đầu tư và cơ hội lấy theo gói thầu; giá trị gợi ý theo giá dự thầu đã duyệt. Sau khi tạo, lập hợp đồng chủ đầu tư cho dự án.</Alert>}
      {t && tenderBlocked && <Alert tone="warning" className="mb-4">{t.projectId != null ? `Gói thầu ${t.packageCode} đã có dự án ${t.projectCode ?? ''}.` : `Gói thầu ${t.packageCode} chưa trúng thầu – chưa khởi tạo dự án được.`}</Alert>}
      {formError && <Alert tone="danger" className="mb-4">{formError}</Alert>}
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Thông tin chung" />
          <CardBody className="grid gap-4 sm:grid-cols-2">
            <Field label="Mã dự án" hint="Để trống để hệ thống tự sinh (DA-YYYY-00001)." error={errors.projectCode}>
              <Input value={f.projectCode} onChange={e => set('projectCode', e.target.value.toUpperCase())} maxLength={50} disabled={!!editId} />
            </Field>
            <Field label="Loại dự án" error={errors.projectTypeId}>
              <Select value={f.projectTypeId} onChange={e => set('projectTypeId', e.target.value)}>
                <option value="">— Chọn —</option>
                {types.data?.map(t => <option key={t.id} value={t.id}>{t.name}</option>)}
              </Select>
            </Field>
            <Field label="Tên dự án" required error={errors.projectName} className="sm:col-span-2">
              <Input value={f.projectName} onChange={e => set('projectName', e.target.value)} maxLength={300} />
            </Field>
            <Field label="Chủ đầu tư" required error={errors.investorPartnerId}>
              {t ? <Input value={f.investorName ?? ''} disabled aria-label="Chủ đầu tư" /> :
                <PartnerPicker role="INVESTOR" value={f.investorPartnerId} valueLabel={f.investorName} onChange={(v, l) => setF(s => ({ ...s, investorPartnerId: v, investorName: l }))} />}
            </Field>
            <Field label="Tổng thầu (nếu là thầu phụ)" error={errors.mainContractorPartnerId}>
              <PartnerPicker value={f.mainContractorPartnerId} valueLabel={f.mainContractorName} onChange={(v, l) => setF(s => ({ ...s, mainContractorPartnerId: v, mainContractorName: l }))} />
            </Field>
            <Field label="Địa điểm" error={errors.location} className="sm:col-span-2">
              <Input value={f.location} onChange={e => set('location', e.target.value)} maxLength={500} />
            </Field>
            <Field label="Mô tả" error={errors.description} className="sm:col-span-2">
              <Textarea value={f.description} onChange={e => set('description', e.target.value)} rows={4} />
            </Field>
          </CardBody>
        </Card>
        <div className="space-y-4">
          <Card>
            <CardHeader title="Giá trị & tiến độ" />
            <CardBody className="grid gap-4">
              <div className="grid grid-cols-[1fr_110px] gap-3">
                <Field label="Giá trị hợp đồng" error={errors.contractValue}
                  hint={valueFromContract ? `Theo HĐ chủ đầu tư ${existing.data!.investorContract!.contractNo} (gồm phát sinh đã duyệt).` : undefined}>
                  {valueFromContract ? <Input value={f.contractValue} disabled className="text-right tabular-nums" /> : <MoneyInput value={f.contractValue} onChange={v => set('contractValue', v)} />}
                </Field>
                <Field label="Tiền tệ" error={errors.currencyCode}>
                  <Select value={f.currencyCode} onChange={e => set('currencyCode', e.target.value)}>
                    {(currencies.data ?? [{ id: 0, code: 'VND', name: 'VND', sortOrder: 0 }]).map(c => <option key={c.code} value={c.code}>{c.code}</option>)}
                  </Select>
                </Field>
              </div>
              <Field label="Ngân sách dự kiến" hint="Ngân sách chi tiết theo hạng mục được quản lý ở module Tài chính." error={errors.budgetAmount}><MoneyInput value={f.budgetAmount} onChange={v => set('budgetAmount', v)} /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Ngày khởi công" error={errors.startDate}><Input type="date" value={f.startDate} onChange={e => set('startDate', e.target.value)} /></Field>
                <Field label="Hoàn thành KH" error={errors.plannedEndDate}><Input type="date" value={f.plannedEndDate} onChange={e => set('plannedEndDate', e.target.value)} /></Field>
              </div>
            </CardBody>
          </Card>
          <Card>
            <CardHeader title="Tổ chức" />
            <CardBody className="grid gap-4">
              <Field label="Chi nhánh" error={errors.branchId}>
                <Select value={f.branchId} onChange={e => set('branchId', e.target.value)}>
                  <option value="">— Không —</option>
                  {branches.data?.map(b => <option key={b.id} value={b.id}>{b.branchName}</option>)}
                </Select>
              </Field>
              <Field label="Quản lý dự án" error={errors.projectManagerUserId} hint={canSeeUsers ? 'Được tự động thêm vào thành viên dự án.' : 'Bạn không có quyền xem danh sách người dùng.'}>
                <Select value={f.projectManagerUserId} onChange={e => set('projectManagerUserId', e.target.value)} disabled={!canSeeUsers}>
                  <option value="">— Chưa chỉ định —</option>
                  {existing.data?.projectManagerUserId && !users.data?.items.some(u => u.id === existing.data!.projectManagerUserId) &&
                    <option value={existing.data.projectManagerUserId}>{existing.data.projectManagerName}</option>}
                  {users.data?.items.filter(u => u.userType === 'INTERNAL').map(u => <option key={u.id} value={u.id}>{u.fullName} ({u.userName})</option>)}
                </Select>
              </Field>
            </CardBody>
          </Card>
        </div>
      </div>
    </form>
  );
}
