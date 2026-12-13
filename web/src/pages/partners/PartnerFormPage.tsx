import { useEffect, useState, type FormEvent } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Save } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useCountries } from '../../hooks/useLookups';
import { partnerApi } from '../../services/api';
import { HttpError } from '../../services/http';
import type { PartnerInput } from '../../types/api';
import { partnerRoles } from '../../utils/labels';
import { partnerStatus as statusLabel } from '../../utils/labels';

const blank: PartnerInput = {
  partnerCode: null, partnerName: '', shortName: null, partnerType: 'ORGANIZATION', taxCode: null, address: null, countryId: null, phone: null, email: null,
  website: null, legalRepresentative: null, isCustomer: false, isInvestor: false, isSupplier: false, isSubcontractor: false, isCompetitor: false, note: null, status: 'ACTIVE', rowVersion: null,
};

export default function PartnerFormPage() {
  const { id } = useParams();
  const editId = id ? Number(id) : null;
  const nav = useNavigate();
  const qc = useQueryClient();
  const countries = useCountries();
  const existing = useQuery({ queryKey: ['partner', editId], queryFn: () => partnerApi.get(editId!), enabled: !!editId });
  const [f, setF] = useState<PartnerInput>(blank);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [formErr, setFormErr] = useState<string>();
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const d = existing.data; if (!d) return;
    // eslint-disable-next-line @typescript-eslint/no-unused-vars
    const { id: _i, contacts: _c, bankAccounts: _b, ...rest } = d;
    setF(rest);
  }, [existing.data]);

  const set = <K extends keyof PartnerInput>(k: K, v: PartnerInput[K]) => setF(s => ({ ...s, [k]: v }));
  const str = (k: keyof PartnerInput) => (f[k] as string | null) ?? '';
  const txt = (k: keyof PartnerInput) => (e: { target: { value: string } }) => set(k, (e.target.value || null) as never);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const er: Record<string, string> = {};
    if (!f.partnerName.trim()) er.partnerName = 'Nhập tên đối tác.';
    if (f.email && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email.trim())) er.email = 'Email không hợp lệ.';
    if (!partnerRoles.some(r => f[r.key])) er.roles = 'Chọn ít nhất một vai trò.';
    setErrors(er); setFormErr(undefined);
    if (Object.keys(er).length) return;
    setBusy(true);
    try {
      const saved = editId ? await partnerApi.update(editId, f) : await partnerApi.create(f);
      qc.invalidateQueries({ queryKey: ['partners'] }); qc.invalidateQueries({ queryKey: ['partner', saved.id] });
      toast.success(editId ? 'Đã cập nhật đối tác.' : `Đã tạo đối tác ${saved.partnerCode}.`);
      nav(`/partners/${saved.id}`, { replace: true });
    } catch (err) { if (err instanceof HttpError) { setErrors(err.fieldErrors); setFormErr(err.message); } else setFormErr(String(err)); }
    finally { setBusy(false); }
  };

  if (editId && existing.isLoading) return <PageLoader />;
  if (existing.error) return <ErrorState error={existing.error} />;
  return (
    <form onSubmit={submit} noValidate>
      <PageHeader title={editId ? `Sửa đối tác ${existing.data?.partnerCode ?? ''}` : 'Thêm đối tác'} subtitle="Hệ thống chặn trùng mã số thuế để mỗi pháp nhân chỉ có một bản ghi."
        actions={<><Button variant="secondary" onClick={() => nav(-1)}>Hủy</Button><Button type="submit" loading={busy} icon={<Save className="h-4 w-4" />}>Lưu</Button></>} />
      {formErr && <Alert tone="danger" className="mb-4">{formErr}</Alert>}
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Thông tin pháp nhân" />
          <CardBody className="grid gap-4 sm:grid-cols-2">
            <Field label="Mã đối tác" hint="Để trống để tự sinh." error={errors.partnerCode}><Input value={str('partnerCode')} onChange={e => set('partnerCode', e.target.value.toUpperCase() || null)} disabled={!!editId} maxLength={50} /></Field>
            <Field label="Loại" error={errors.partnerType}><Select value={f.partnerType} onChange={e => set('partnerType', e.target.value)}><option value="ORGANIZATION">Tổ chức</option><option value="INDIVIDUAL">Cá nhân</option></Select></Field>
            <Field label="Tên đối tác" required error={errors.partnerName} className="sm:col-span-2"><Input value={f.partnerName} onChange={e => set('partnerName', e.target.value)} maxLength={300} /></Field>
            <Field label="Tên viết tắt" error={errors.shortName}><Input value={str('shortName')} onChange={txt('shortName')} maxLength={100} /></Field>
            <Field label="Mã số thuế" error={errors.taxCode}><Input value={str('taxCode')} onChange={txt('taxCode')} inputMode="numeric" maxLength={20} /></Field>
            <Field label="Người đại diện pháp luật" error={errors.legalRepresentative}><Input value={str('legalRepresentative')} onChange={txt('legalRepresentative')} /></Field>
            <Field label="Quốc gia" error={errors.countryId}><Select value={f.countryId ?? ''} onChange={e => set('countryId', e.target.value ? Number(e.target.value) : null)}><option value="">—</option>{countries.data?.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
            <Field label="Địa chỉ" error={errors.address} className="sm:col-span-2"><Input value={str('address')} onChange={txt('address')} maxLength={500} /></Field>
            <Field label="Điện thoại" error={errors.phone}><Input type="tel" value={str('phone')} onChange={txt('phone')} /></Field>
            <Field label="Email" error={errors.email}><Input type="email" value={str('email')} onChange={txt('email')} /></Field>
            <Field label="Website" error={errors.website} className="sm:col-span-2"><Input value={str('website')} onChange={txt('website')} /></Field>
            <Field label="Ghi chú" error={errors.note} className="sm:col-span-2"><Textarea value={str('note')} onChange={txt('note')} /></Field>
          </CardBody>
        </Card>
        <Card>
          <CardHeader title="Vai trò & trạng thái" />
          <CardBody>
            <fieldset aria-describedby={errors.roles ? 'roles-err' : undefined}>
              <legend className="mb-1 text-sm font-medium">Vai trò <span className="text-danger" aria-hidden>*</span></legend>
              <div className="flex flex-col">{partnerRoles.map(r => <Checkbox key={r.key} label={r.label} checked={f[r.key]} onChange={v => set(r.key, v)} />)}</div>
              {errors.roles && <p id="roles-err" role="alert" className="mt-1 text-xs font-medium text-danger">{errors.roles}</p>}
            </fieldset>
            <Field label="Trạng thái" className="mt-4" error={errors.status}><Select value={f.status} onChange={e => set('status', e.target.value)}>{Object.entries(statusLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          </CardBody>
        </Card>
      </div>
    </form>
  );
}
