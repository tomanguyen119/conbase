import { useLayoutEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Building, Edit3, GitFork, MapPin, Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { HttpError } from '../../services/http';
import { orgApi } from '../../services/platformApi';
import { adminApi } from '../../services/api';
import { useCurrencies } from '../../hooks/useLookups';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import type { BranchDto, CompanyDto, DepartmentDto } from '../../types/platform';
import { orgStatus } from '../../utils/labels';
import { treeOrder } from '../../utils/tree';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const nul = (s: string) => (s.trim() ? s.trim() : null);

// ------------------------------------------------------------------ companies
function CompanyDialog({ open, onClose, initial, companies }: { open: boolean; onClose: () => void; initial?: CompanyDto; companies: CompanyDto[] }) {
  const qc = useQueryClient();
  const currencies = useCurrencies();
  const empty = { code: '', name: '', short: '', tax: '', address: '', phone: '', email: '', parent: '', currency: 'VND' };
  const [f, setF] = useState(empty);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined);
    setF(initial ? {
      code: initial.companyCode, name: initial.companyName, short: initial.shortName ?? '', tax: initial.taxCode ?? '', address: initial.address ?? '',
      phone: initial.phone ?? '', email: initial.email ?? '', parent: initial.parentCompanyId?.toString() ?? '',
      currency: currencies.data?.find(c => c.id === initial.baseCurrencyId)?.code ?? 'VND',
    } : empty);
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = async () => {
    if (!f.code.trim() || !f.name.trim()) return setErr('Nhập mã và tên công ty.');
    setBusy(true); setErr(undefined);
    try {
      await orgApi.saveCompany(initial?.id ?? null, {
        companyCode: f.code.trim(), companyName: f.name.trim(), shortName: nul(f.short), taxCode: nul(f.tax), address: nul(f.address), phone: nul(f.phone),
        email: nul(f.email), parentCompanyId: f.parent ? Number(f.parent) : null, baseCurrencyCode: f.currency,
      });
      toast.success('Đã lưu công ty.'); void qc.invalidateQueries({ queryKey: ['org-companies'] }); onClose();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={initial ? `Sửa ${initial.companyName}` : 'Thêm công ty'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã công ty" required><Input value={f.code} maxLength={50} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên công ty" required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Tên viết tắt"><Input value={f.short} maxLength={100} onChange={e => setF({ ...f, short: e.target.value })} /></Field>
        <Field label="Mã số thuế"><Input value={f.tax} maxLength={20} onChange={e => setF({ ...f, tax: e.target.value })} /></Field>
        <Field label="Địa chỉ" className="sm:col-span-2"><Input value={f.address} maxLength={500} onChange={e => setF({ ...f, address: e.target.value })} /></Field>
        <Field label="Điện thoại"><Input value={f.phone} maxLength={30} onChange={e => setF({ ...f, phone: e.target.value })} /></Field>
        <Field label="Email"><Input type="email" value={f.email} maxLength={255} onChange={e => setF({ ...f, email: e.target.value })} /></Field>
        <Field label="Công ty mẹ"><Select value={f.parent} onChange={e => setF({ ...f, parent: e.target.value })}>
          <option value="">— Không —</option>
          {companies.filter(c => c.id !== initial?.id).map(c => <option key={c.id} value={c.id}>{c.companyName}</option>)}
        </Select></Field>
        <Field label="Tiền tệ hạch toán" hint={initial ? 'Không đổi được sau khi đã phát sinh giao dịch.' : undefined}>
          <Select value={f.currency} disabled={!!initial} onChange={e => setF({ ...f, currency: e.target.value })}>
            {(currencies.data ?? [{ id: 0, code: 'VND', name: 'VND', sortOrder: 0 }]).map(c => <option key={c.code} value={c.code}>{c.code} – {c.name}</option>)}
          </Select>
        </Field>
      </div>
    </Modal>
  );
}

function CompaniesTab() {
  const canManage = useCan(P.core.companyManage);
  const q = useQuery({ queryKey: ['org-companies'], queryFn: orgApi.companies });
  const [dialog, setDialog] = useState<{ open: boolean; c?: CompanyDto }>({ open: false });
  const rows = useMemo(() => treeOrder(q.data ?? [], c => c.parentCompanyId), [q.data]);
  return (
    <Card>
      <div className="flex items-center justify-between gap-3 px-4 py-3 sm:px-5">
        <p className="text-sm text-ink-muted">Pháp nhân trong tập đoàn. Dữ liệu nghiệp vụ được tách theo công ty.</p>
        {canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setDialog({ open: true })}>Thêm công ty</Button>}
      </div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <ul className="divide-y divide-line border-t border-line">
          {rows.map(({ item: c, depth }) => (
            <li key={c.id} className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5" style={{ paddingLeft: `calc(1rem + ${depth * 1.5}rem)` }}>
              <Building className="h-4 w-4 shrink-0 text-ink-muted" aria-hidden />
              <div className="min-w-0 flex-1">
                <p className="font-medium text-ink">{c.companyName} <span className="text-sm font-normal text-ink-muted">({c.companyCode})</span></p>
                <p className="text-sm text-ink-muted">{[c.taxCode && `MST ${c.taxCode}`, c.address].filter(Boolean).join(' · ') || '—'}</p>
              </div>
              <Badge tone={orgStatus[c.status]?.tone}>{orgStatus[c.status]?.label ?? c.status}</Badge>
              {canManage && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDialog({ open: true, c })}>Sửa</Button>}
            </li>
          ))}
        </ul>
      )}
      <CompanyDialog open={dialog.open} initial={dialog.c} companies={q.data ?? []} onClose={() => setDialog({ open: false })} />
    </Card>
  );
}

// ------------------------------------------------------------------ branches
function BranchDialog({ open, onClose, initial }: { open: boolean; onClose: () => void; initial?: BranchDto }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ code: '', name: '', address: '', status: 'ACTIVE' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined);
    setF(initial ? { code: initial.branchCode, name: initial.branchName, address: initial.address ?? '', status: initial.status } : { code: '', name: '', address: '', status: 'ACTIVE' });
  }, [open, initial]);
  const save = async () => {
    if (!f.code.trim() || !f.name.trim()) return setErr('Nhập mã và tên chi nhánh.');
    setBusy(true); setErr(undefined);
    try {
      await orgApi.saveBranch(initial?.id ?? null, { branchCode: f.code.trim(), branchName: f.name.trim(), address: nul(f.address), status: f.status });
      toast.success('Đã lưu chi nhánh.'); void qc.invalidateQueries({ queryKey: ['org-branches'] }); void qc.invalidateQueries({ queryKey: ['branches'] }); onClose();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={initial ? `Sửa ${initial.branchName}` : 'Thêm chi nhánh'} description="Chi nhánh thuộc công ty đang chọn."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã chi nhánh" required><Input value={f.code} maxLength={50} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên chi nhánh" required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Địa chỉ" className="sm:col-span-2"><Input value={f.address} maxLength={500} onChange={e => setF({ ...f, address: e.target.value })} /></Field>
        <Field label="Trạng thái"><Select value={f.status} onChange={e => setF({ ...f, status: e.target.value })}>
          {Object.entries(orgStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
      </div>
    </Modal>
  );
}

function BranchesTab() {
  const canManage = useCan(P.core.companyManage);
  const q = useQuery({ queryKey: ['org-branches'], queryFn: orgApi.branches });
  const [dialog, setDialog] = useState<{ open: boolean; b?: BranchDto }>({ open: false });
  return (
    <Card>
      <div className="flex items-center justify-between gap-3 px-4 py-3 sm:px-5">
        <p className="text-sm text-ink-muted">Chi nhánh của công ty đang chọn – dùng để phân phạm vi dữ liệu và quy trình duyệt.</p>
        {canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setDialog({ open: true })}>Thêm chi nhánh</Button>}
      </div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data!.length === 0
        ? <EmptyState icon={<MapPin className="h-6 w-6" />} title="Chưa có chi nhánh" /> : (
          <ul className="divide-y divide-line border-t border-line">
            {q.data!.map(b => (
              <li key={b.id} className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
                <div className="min-w-0 flex-1">
                  <p className="font-medium text-ink">{b.branchName} <span className="text-sm font-normal text-ink-muted">({b.branchCode})</span></p>
                  <p className="text-sm text-ink-muted">{b.address ?? '—'}</p>
                </div>
                <Badge tone={orgStatus[b.status]?.tone}>{orgStatus[b.status]?.label ?? b.status}</Badge>
                {canManage && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDialog({ open: true, b })}>Sửa</Button>}
              </li>
            ))}
          </ul>
        )}
      <BranchDialog open={dialog.open} initial={dialog.b} onClose={() => setDialog({ open: false })} />
    </Card>
  );
}

// ------------------------------------------------------------------ departments
function DepartmentDialog({ open, onClose, initial, departments, branches }: { open: boolean; onClose: () => void; initial?: DepartmentDto; departments: DepartmentDto[]; branches: BranchDto[] }) {
  const qc = useQueryClient();
  const canSeeUsers = useCan(P.core.userView);
  const users = useQuery({ queryKey: ['users-pick'], queryFn: () => adminApi.users({ pageSize: 200, status: 'ACTIVE', sort: 'fullName' }), enabled: open && canSeeUsers, retry: false });
  const empty = { code: '', name: '', parent: '', branch: '', head: '', status: 'ACTIVE' };
  const [f, setF] = useState(empty);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined);
    setF(initial ? { code: initial.departmentCode, name: initial.departmentName, parent: initial.parentDepartmentId?.toString() ?? '', branch: initial.branchId?.toString() ?? '',
      head: initial.headUserId?.toString() ?? '', status: initial.status } : empty);
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = async () => {
    if (!f.code.trim() || !f.name.trim()) return setErr('Nhập mã và tên phòng ban.');
    setBusy(true); setErr(undefined);
    try {
      await orgApi.saveDepartment(initial?.id ?? null, {
        departmentCode: f.code.trim(), departmentName: f.name.trim(), parentDepartmentId: f.parent ? Number(f.parent) : null,
        branchId: f.branch ? Number(f.branch) : null, headUserId: f.head ? Number(f.head) : null, status: f.status,
      });
      toast.success('Đã lưu phòng ban.'); void qc.invalidateQueries({ queryKey: ['org-departments'] }); onClose();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={initial ? `Sửa ${initial.departmentName}` : 'Thêm phòng ban'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã phòng ban" required><Input value={f.code} maxLength={50} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên phòng ban" required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Trực thuộc"><Select value={f.parent} onChange={e => setF({ ...f, parent: e.target.value })}>
          <option value="">— Cấp cao nhất —</option>
          {departments.filter(d => d.id !== initial?.id).map(d => <option key={d.id} value={d.id}>{d.departmentName}</option>)}
        </Select></Field>
        <Field label="Chi nhánh"><Select value={f.branch} onChange={e => setF({ ...f, branch: e.target.value })}>
          <option value="">— Không —</option>
          {branches.map(b => <option key={b.id} value={b.id}>{b.branchName}</option>)}
        </Select></Field>
        <Field label="Trưởng phòng" hint={canSeeUsers ? 'Duyệt các bước "Trưởng phòng người trình".' : 'Bạn không có quyền xem danh sách người dùng.'}>
          <Select value={f.head} disabled={!canSeeUsers} onChange={e => setF({ ...f, head: e.target.value })}>
            <option value="">— Chưa chỉ định —</option>
            {initial?.headUserId && !users.data?.items.some(u => u.id === initial.headUserId) && <option value={initial.headUserId}>{initial.headUserName}</option>}
            {users.data?.items.map(u => <option key={u.id} value={u.id}>{u.fullName} ({u.userName})</option>)}
          </Select>
        </Field>
        <Field label="Trạng thái"><Select value={f.status} onChange={e => setF({ ...f, status: e.target.value })}>
          {Object.entries(orgStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
      </div>
    </Modal>
  );
}

function DepartmentsTab() {
  const canManage = useCan(P.core.companyManage);
  const q = useQuery({ queryKey: ['org-departments'], queryFn: orgApi.departments });
  const branches = useQuery({ queryKey: ['org-branches'], queryFn: orgApi.branches });
  const [dialog, setDialog] = useState<{ open: boolean; d?: DepartmentDto }>({ open: false });
  const rows = useMemo(() => treeOrder(q.data ?? [], d => d.parentDepartmentId), [q.data]);
  const branchName = (id: number | null) => branches.data?.find(b => b.id === id)?.branchName;
  return (
    <Card>
      <div className="flex items-center justify-between gap-3 px-4 py-3 sm:px-5">
        <p className="text-sm text-ink-muted">Khi đã kết nối HrOnline, phòng ban được đồng bộ từ HrOnline – nên sửa ở HrOnline để giữ một nguồn dữ liệu.</p>
        {canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setDialog({ open: true })}>Thêm phòng ban</Button>}
      </div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : rows.length === 0
        ? <EmptyState icon={<GitFork className="h-6 w-6" />} title="Chưa có phòng ban" /> : (
          <ul className="divide-y divide-line border-t border-line">
            {rows.map(({ item: d, depth }) => (
              <li key={d.id} className="flex flex-wrap items-center gap-3 py-3 pr-4 sm:pr-5" style={{ paddingLeft: `calc(1rem + ${Math.min(depth, 6) * 1.25}rem)` }}>
                <div className="min-w-0 flex-1">
                  <p className="font-medium text-ink">{depth > 0 && <span aria-hidden className="mr-1 text-ink-muted">└</span>}{d.departmentName} <span className="text-sm font-normal text-ink-muted">({d.departmentCode})</span></p>
                  <p className="text-sm text-ink-muted">{[d.headUserName && `Trưởng phòng: ${d.headUserName}`, branchName(d.branchId)].filter(Boolean).join(' · ') || '—'}</p>
                </div>
                <Badge tone={orgStatus[d.status]?.tone}>{orgStatus[d.status]?.label ?? d.status}</Badge>
                {canManage && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} aria-label={`Sửa ${d.departmentName}`} onClick={() => setDialog({ open: true, d })}>Sửa</Button>}
              </li>
            ))}
          </ul>
        )}
      <DepartmentDialog open={dialog.open} initial={dialog.d} departments={q.data ?? []} branches={branches.data ?? []} onClose={() => setDialog({ open: false })} />
    </Card>
  );
}

export default function OrgPage() {
  const [tab, setTab] = useState('departments');
  return (
    <>
      <PageHeader title="Cơ cấu tổ chức" subtitle="Công ty, chi nhánh và phòng ban – nền tảng cho phân quyền theo phạm vi và quy trình phê duyệt." />
      <div className="mb-4"><Tabs idPrefix="org" value={tab} onChange={setTab}
        items={[{ key: 'departments', label: 'Phòng ban' }, { key: 'branches', label: 'Chi nhánh' }, { key: 'companies', label: 'Công ty' }]} /></div>
      <div role="tabpanel" id={`org-panel-${tab}`} aria-labelledby={`org-${tab}`}>
        {tab === 'departments' ? <DepartmentsTab /> : tab === 'branches' ? <BranchesTab /> : <CompaniesTab />}
      </div>
    </>
  );
}
