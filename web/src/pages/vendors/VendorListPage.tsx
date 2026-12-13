import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy, KeyRound } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, ErrorState, Field, Input, Modal, Select, Skeleton, Tabs, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { vendorApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { ApproveRegistrationResult, VendorListItem, VendorRegistrationDto } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { approvalStatus, legalDocType, registrationStatus, vendorType } from '../../utils/labels';

function Vendors() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState({ sort: 'partnerName' });
  const q = useQuery({ queryKey: ['vendors', params], queryFn: () => vendorApi.list(params), placeholderData: keepPreviousData });
  const columns: Column<VendorListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'partnerCode', cell: r => <span className="font-medium text-primary">{r.partnerCode}</span> },
    { key: 'name', header: 'Tên', sortKey: 'partnerName', cell: r => <div><p className="font-medium">{r.partnerName}</p><p className="text-xs text-ink-muted">{r.taxCode ? `MST ${r.taxCode}` : 'Chưa có MST'}</p></div> },
    { key: 'kind', header: 'Vai trò', cell: r => <div className="flex flex-wrap gap-1">{r.isSupplier && <Badge tone="info">NCC</Badge>}{r.isSubcontractor && <Badge tone="primary">Thầu phụ</Badge>}</div> },
    { key: 'docs', header: 'Pháp lý', cell: r => <div className="flex flex-wrap gap-1"><Badge>{r.legalDocuments} giấy tờ</Badge>{r.expiringDocuments > 0 && <Badge tone="warning">{r.expiringDocuments} sắp hết hạn</Badge>}{r.expiredDocuments > 0 && <Badge tone="danger">{r.expiredDocuments} hết hạn</Badge>}</div>, hideBelow: 'xl' },
    { key: 'mat', header: 'Mặt hàng', cell: r => r.materials, align: 'right', hideBelow: 'xl' },
    { key: 'portal', header: 'Cổng NCC', cell: r => r.portalUsers > 0 ? <Badge tone="success">{r.portalUsers} tài khoản</Badge> : <span className="text-xs text-ink-muted">Chưa có</span> },
    { key: 'approval', header: 'Phê duyệt', sortKey: 'approvalStatus', cell: r => { const s = approvalStatus[r.approvalStatus ?? 'NONE']; return <Badge tone={s?.tone} dot>{s?.label}</Badge>; } },
  ];
  return (
    <Card>
      <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
        <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên, MST…" label="Tìm nhà cung cấp" />
        <Select aria-label="Lọc theo vai trò" value={(params.kind as string) ?? ''} onChange={e => update({ kind: e.target.value })} className="md:w-44">
          <option value="">NCC & thầu phụ</option><option value="SUPPLIER">Nhà cung cấp</option><option value="SUBCONTRACTOR">Thầu phụ</option>
        </Select>
        <Select aria-label="Lọc theo phê duyệt" value={(params.approval as string) ?? ''} onChange={e => update({ approval: e.target.value })} className="md:w-44">
          <option value="">Mọi trạng thái duyệt</option>{Object.entries(approvalStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select>
        {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} đơn vị</p>}
      </div>
      <DataTable caption="Danh sách nhà cung cấp và thầu phụ" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.partnerId}
        onRowClick={r => nav(`/vendors/${r.partnerId}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
        onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
        mobileCard={r => (
          <div>
            <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.partnerName}</p><Badge tone={approvalStatus[r.approvalStatus ?? 'NONE']?.tone}>{approvalStatus[r.approvalStatus ?? 'NONE']?.label}</Badge></div>
            <p className="text-xs text-ink-muted">{r.partnerCode}{r.taxCode ? ` · MST ${r.taxCode}` : ''}</p>
            {(r.expiringDocuments > 0 || r.expiredDocuments > 0) && <p className="mt-1 text-xs text-warning">{r.expiringDocuments} giấy tờ sắp hết hạn · {r.expiredDocuments} đã hết hạn</p>}
          </div>
        )} />
    </Card>
  );
}

function ApproveDialog({ reg, onClose }: { reg: VendorRegistrationDto | null; onClose: () => void }) {
  const qc = useQueryClient();
  const [portal, setPortal] = useState(true);
  const [userName, setUserName] = useState('');
  const [fullName, setFullName] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<Record<string, string>>({});
  const [result, setResult] = useState<ApproveRegistrationResult | null>(null);
  const close = () => { setResult(null); setErr({}); setUserName(''); setFullName(''); onClose(); };
  const approve = async () => {
    if (!reg) return;
    setBusy(true); setErr({});
    try {
      const r = await vendorApi.approveRegistration(reg.id, { createPortalUser: portal, userName: userName.trim() || null, fullName: fullName.trim() || null });
      qc.invalidateQueries({ queryKey: ['vendor-registrations'] }); qc.invalidateQueries({ queryKey: ['vendors'] });
      setResult(r);
      if (!r.temporaryPassword) { toast.success(`Đã duyệt – đối tác ${r.partnerCode}.`); close(); }
    } catch (e) { if (e instanceof HttpError) setErr({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!reg} onClose={close} title={result ? 'Đã duyệt hồ sơ' : `Duyệt hồ sơ ${reg?.registrationNo ?? ''}`} size="md"
      footer={result ? <Button onClick={close}>Tôi đã lưu thông tin</Button> : <><Button variant="secondary" onClick={close}>Hủy</Button><Button variant="success" loading={busy} onClick={approve}>Duyệt</Button></>}>
      {result ? (
        <div className="space-y-3">
          <Alert tone="warning">Mật khẩu tạm chỉ hiển thị <b>một lần</b>. Gửi cho nhà cung cấp qua kênh an toàn; tài khoản bắt buộc đổi mật khẩu ở lần đăng nhập đầu.</Alert>
          <dl className="grid gap-2 text-sm">
            <div className="flex justify-between gap-2"><dt className="text-ink-muted">Đối tác</dt><dd className="font-medium">{result.partnerCode}</dd></div>
            <div className="flex justify-between gap-2"><dt className="text-ink-muted">Tên đăng nhập</dt><dd className="font-mono">{result.portalUserName}</dd></div>
            <div className="flex items-center justify-between gap-2"><dt className="text-ink-muted">Mật khẩu tạm</dt>
              <dd className="flex items-center gap-2"><KeyRound className="h-4 w-4 text-ink-muted" aria-hidden /><span className="font-mono">{result.temporaryPassword}</span>
                <Button size="sm" variant="ghost" icon={<Copy className="h-4 w-4" />} onClick={() => navigator.clipboard?.writeText(result.temporaryPassword ?? '').then(() => toast.info('Đã sao chép.'))}>Sao chép</Button></dd></div>
          </dl>
        </div>
      ) : reg && (
        <div className="space-y-4">
          {err._ && <Alert tone="danger">{err._}</Alert>}
          <dl className="grid gap-2 text-sm sm:grid-cols-2">
            <div><dt className="text-ink-muted">Đơn vị</dt><dd className="font-medium">{reg.companyName}</dd></div>
            <div><dt className="text-ink-muted">Mã số thuế</dt><dd className="font-medium">{reg.taxCode}</dd></div>
            <div><dt className="text-ink-muted">Loại</dt><dd>{vendorType[reg.vendorType] ?? reg.vendorType}</dd></div>
            <div><dt className="text-ink-muted">Email</dt><dd>{reg.email}</dd></div>
          </dl>
          <p className="text-sm text-ink-muted">Nếu MST đã có trong danh mục đối tác, hệ thống gắn vào đối tác đó (không tạo trùng). Đối tác bị cấm giao dịch sẽ bị từ chối.</p>
          <Checkbox label="Tạo tài khoản cổng nhà cung cấp" checked={portal} onChange={setPortal} />
          {portal && <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Tên đăng nhập" hint="Để trống: dùng mã số thuế." error={err.userName}><Input value={userName} onChange={e => setUserName(e.target.value)} /></Field>
            <Field label="Họ tên người dùng" hint="Để trống: dùng tên đơn vị." error={err.fullName}><Input value={fullName} onChange={e => setFullName(e.target.value)} /></Field>
          </div>}
        </div>
      )}
    </Modal>
  );
}

function Registrations() {
  const { params, update } = useListState();
  const p = { ...params, status: (params.status as string) ?? 'SUBMITTED' };
  const q = useQuery({ queryKey: ['vendor-registrations', p], queryFn: () => vendorApi.registrations(p), placeholderData: keepPreviousData });
  const qc = useQueryClient();
  const canApprove = useCan(P.sup.approve);
  const [approve, setApprove] = useState<VendorRegistrationDto | null>(null);
  const [reject, setReject] = useState<VendorRegistrationDto | null>(null);
  const columns: Column<VendorRegistrationDto>[] = [
    { key: 'no', header: 'Số hồ sơ', cell: r => <span className="font-mono text-sm">{r.registrationNo}</span> },
    { key: 'name', header: 'Đơn vị', cell: r => <div><p className="font-medium">{r.companyName}</p><p className="text-xs text-ink-muted">MST {r.taxCode} · {vendorType[r.vendorType] ?? r.vendorType}</p></div> },
    { key: 'contact', header: 'Liên hệ', cell: r => <div className="text-xs"><p>{r.email}</p><p className="text-ink-muted">{r.phone ?? ''}</p></div>, hideBelow: 'xl' },
    { key: 'at', header: 'Ngày gửi', cell: r => fmtDateTime(r.createdAt) },
    { key: 'status', header: 'Trạng thái', cell: r => <div><Badge tone={registrationStatus[r.status]?.tone}>{registrationStatus[r.status]?.label ?? r.status}</Badge>{r.reviewedByName && <p className="mt-0.5 text-xs text-ink-muted">{r.reviewedByName}</p>}</div> },
    { key: 'act', header: 'Thao tác', cell: r => r.status === 'SUBMITTED' && canApprove ? <div className="flex gap-2"><Button size="sm" variant="success" onClick={() => setApprove(r)}>Duyệt</Button><Button size="sm" variant="secondary" onClick={() => setReject(r)}>Từ chối</Button></div> : null },
  ];
  return (
    <Card>
      <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
        <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo tên, MST, email, số hồ sơ…" label="Tìm hồ sơ đăng ký" />
        <Select aria-label="Lọc theo trạng thái" value={p.status} onChange={e => update({ status: e.target.value })} className="md:w-44">
          {Object.entries(registrationStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select>
      </div>
      <DataTable caption="Hồ sơ đăng ký nhà cung cấp" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
        onPage={x => update({ page: x }, false)} onPageSize={s => update({ pageSize: s })}
        empty={<EmptyState title="Không có hồ sơ" description="Nhà cung cấp tự đăng ký tại trang công khai /vendor-registration." />}
        mobileCard={r => (
          <div className="space-y-1">
            <p className="font-medium">{r.companyName}</p><p className="text-xs text-ink-muted">MST {r.taxCode} · {fmtDateTime(r.createdAt)}</p>
            {r.status === 'SUBMITTED' && canApprove && <div className="flex gap-2 pt-1"><Button size="sm" variant="success" onClick={() => setApprove(r)}>Duyệt</Button><Button size="sm" variant="secondary" onClick={() => setReject(r)}>Từ chối</Button></div>}
          </div>
        )} />
      <ApproveDialog reg={approve} onClose={() => setApprove(null)} />
      <ConfirmDialog open={!!reject} onClose={() => setReject(null)} title="Từ chối hồ sơ đăng ký" message={`Từ chối hồ sơ của ${reject?.companyName ?? ''}?`} confirmLabel="Từ chối" tone="danger" requireReason
        onConfirm={async r => { await vendorApi.rejectRegistration(reject!.id, r); qc.invalidateQueries({ queryKey: ['vendor-registrations'] }); toast.success('Đã từ chối hồ sơ.'); }} />
    </Card>
  );
}

function Expiring() {
  const nav = useNavigate();
  const [days, setDays] = useState(30);
  const q = useQuery({ queryKey: ['vendor-expiring', days], queryFn: () => vendorApi.expiring(days) });
  return (
    <Card>
      <div className="flex items-center gap-3 border-b border-line p-4">
        <Select aria-label="Khoảng thời gian" value={days} onChange={e => setDays(Number(e.target.value))} className="w-56">
          {[15, 30, 60, 90].map(d => <option key={d} value={d}>Hết hạn trong {d} ngày (và đã hết hạn)</option>)}
        </Select>
      </div>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.isLoading ? <div className="space-y-2 p-4"><Skeleton className="h-4 w-2/3" /><Skeleton className="h-4 w-1/2" /></div>
        : !q.data?.length ? <EmptyState title="Không có giấy tờ sắp hết hạn" /> : (
          <ul className="divide-y divide-line">{q.data.map(d => (
            <li key={d.id}><button type="button" onClick={() => nav(`/vendors/${d.partnerId}`)} className="flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-slate-50">
              <div className="min-w-0 flex-1"><p className="truncate font-medium">{d.partnerName}</p><p className="text-xs text-ink-muted">{legalDocType[d.docType] ?? d.docType}{d.docNo ? ` · Số ${d.docNo}` : ''} · hết hạn {fmtDate(d.expiryDate)}</p></div>
              <Badge tone={d.daysLeft < 0 ? 'danger' : d.daysLeft <= 15 ? 'warning' : 'info'}>{d.daysLeft < 0 ? `Quá ${-d.daysLeft} ngày` : `Còn ${d.daysLeft} ngày`}</Badge>
            </button></li>))}</ul>
        )}
    </Card>
  );
}

export default function VendorListPage() {
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'vendors';
  return (
    <>
      <PageHeader title="Nhà cung cấp & thầu phụ" subtitle="Hồ sơ năng lực, pháp lý, phê duyệt và tài khoản cổng nhà cung cấp. Chỉ đơn vị đã duyệt mới được mời báo giá." />
      <div className="mb-4"><Tabs idPrefix="vnd" value={tab} onChange={k => setSp(new URLSearchParams({ tab: k }), { replace: true })}
        items={[{ key: 'vendors', label: 'Danh sách' }, { key: 'registrations', label: 'Hồ sơ đăng ký' }, { key: 'expiring', label: 'Giấy tờ sắp hết hạn' }]} /></div>
      <div role="tabpanel" id={`vnd-panel-${tab}`} aria-labelledby={`vnd-${tab}`}>
        {tab === 'vendors' && <Vendors />}
        {tab === 'registrations' && <Registrations />}
        {tab === 'expiring' && <Expiring />}
      </div>
    </>
  );
}
