import { useLayoutEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Eye, ListChecks, Pause, Pencil, Play, Plus, RefreshCw, Save } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { Info } from '../../modules/purchasing/shared';
import { glIssueCode, glNature, glRunMode, glRunStatus, glSource, glSourcePath, vnToday } from '../../modules/accounting/labels';
import { glApi } from '../../services/accountingApi';
import { HttpError } from '../../services/http';
import type { GlAccountDto, GlIssue, GlIssueDto, GlPreview, GlReconItem, GlRoleDto, GlRunDto, GlSettingDto } from '../../types/accounting';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { accountLabel } from '../../modules/accounting/hooks';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: Math.max(items.length, 1), total: items.length });

// ------------------------------------------------------------------ reconciliation
export function ReconTable({ items, caption }: { items: GlReconItem[]; caption: string }) {
  const [onlyOpen, setOnlyOpen] = useState(true);
  const shown = onlyOpen ? items.filter(i => i.unexplained !== 0 || !i.code.startsWith('BANK:')) : items;
  return (
    <div>
      <div className="mb-2"><Checkbox label="Ẩn tài khoản tiền đã khớp" checked={onlyOpen} onChange={setOnlyOpen} /></div>
      <div className="overflow-x-auto">
        <table className="w-full min-w-[760px] text-sm">
          <caption className="sr-only">{caption}</caption>
          <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr>
            <th scope="col" className="px-3 py-2">Khoản mục</th><th scope="col" className="px-3 py-2 text-right">Sổ chi tiết</th>
            <th scope="col" className="px-3 py-2 text-right">Sổ cái</th><th scope="col" className="px-3 py-2 text-right">Chênh lệch</th>
            <th scope="col" className="px-3 py-2">Giải thích</th></tr></thead>
          <tbody>
            {shown.map(i => (
              <tr key={i.code} className="border-t border-line align-top">
                <th scope="row" className="px-3 py-2 text-left font-medium">{i.label}</th>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(i.subledger)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(i.ledger)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(i.difference)}</td>
                <td className="px-3 py-2">
                  {i.explained.length > 0 && <ul className="mb-1 space-y-0.5 text-xs">{i.explained.map((e, k) => <li key={k}>{e.label}: <span className="tabular-nums">{fmtMoney(e.amount)}</span></li>)}</ul>}
                  {i.unexplained === 0
                    ? <Badge tone="success">Khớp sau giải thích</Badge>
                    : <Badge tone="warning">Chưa giải thích {fmtMoney(i.unexplained)}</Badge>}
                  <p className="mt-1 text-xs text-ink-muted">{i.note}</p>
                </td>
              </tr>
            ))}
            {shown.length === 0 && <tr><td colSpan={5} className="px-3 py-6 text-center text-ink-muted">Mọi khoản mục đều khớp.</td></tr>}
          </tbody>
        </table>
      </div>
    </div>
  );
}

function IssueList({ issues }: { issues: GlIssue[] }) {
  if (issues.length === 0) return <Alert tone="success">Không có chứng từ lỗi: mọi chứng từ đều định khoản được.</Alert>;
  return (
    <ul className="divide-y divide-line rounded-lg border border-line text-sm">
      {issues.map((i, k) => {
        const to = glSourcePath(i.sourceType, i.sourceId);
        return <li key={k} className="flex flex-wrap gap-2 p-2"><Badge tone="warning">{glIssueCode[i.code] ?? i.code}</Badge>
          <span>{glSource[i.sourceType] ?? i.sourceType} {to ? <Link to={to} className="text-primary hover:underline">{i.sourceNo ?? `#${i.sourceId}`}</Link> : i.sourceNo ?? `#${i.sourceId}`}
            {i.entryDate ? ` (${fmtDate(i.entryDate)})` : ''}: {i.message}</span></li>;
      })}
    </ul>
  );
}

// ------------------------------------------------------------------ E18 / E20: inventory method and fiscal year
const MONTHS = Array.from({ length: 12 }, (_, i) => i + 1);

function OptionsCard({ s }: { s: GlSettingDto }) {
  const qc = useQueryClient();
  const [method, setMethod] = useState<string>(s.inventoryMethod);
  const [month, setMonth] = useState(s.fiscalYearStartMonth);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const changed = method !== s.inventoryMethod || month !== s.fiscalYearStartMonth;
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      await glApi.setOptions({ inventoryMethod: method, fiscalYearStartMonth: month, rowVersion: s.rowVersion });
      toast.success('Đã lưu phương pháp kế toán.');
      qc.invalidateQueries({ queryKey: ['gl-setting'] });
    } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  return (
    <Card><CardHeader title="Phương pháp kế toán" subtitle="Chỉ đổi khi chưa kết chuyển kỳ nào hoặc ngay sau khi kết chuyển cuối năm tài chính." />
      <CardBody>
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="flex flex-col gap-3 sm:flex-row sm:items-end">
          <Field label="Hàng tồn kho, chi phí sản xuất" hint={method === 'PERIODIC' ? 'Khi kết chuyển: dở dang đầu kỳ và 621–627 → 631, giá vốn lấy từ 631, phần còn lại về 154.' : 'Khi kết chuyển: 621–627 → 154, giá vốn lấy từ 154.'}>
            <Select value={method} disabled={!s.canSetup} onChange={e => setMethod(e.target.value)}>
              <option value="PERPETUAL">Kê khai thường xuyên</option>
              <option value="PERIODIC">Kiểm kê định kỳ (TK 631)</option>
            </Select>
          </Field>
          <Field label="Năm tài chính bắt đầu từ" hint="Kết chuyển lợi nhuận sang lũy kế, cột “số đầu năm” của B01 và tờ khai TNDN theo năm tài chính này; tờ khai GTGT vẫn theo tháng/quý dương lịch.">
            <Select value={String(month)} disabled={!s.canSetup} onChange={e => setMonth(Number(e.target.value))}>
              {MONTHS.map(m => <option key={m} value={m}>Tháng {m}{m === 1 ? ' (năm dương lịch)' : ''}</option>)}
            </Select>
          </Field>
          {s.canSetup && <Button icon={<Save className="h-4 w-4" />} loading={busy} disabled={!changed} onClick={save}>Lưu</Button>}
        </div>
      </CardBody></Card>
  );
}

// ------------------------------------------------------------------ overview: preview & enable
function Overview({ s }: { s: GlSettingDto }) {
  const qc = useQueryClient();
  const [start, setStart] = useState(s.startDate ?? `${vnToday().slice(0, 4)}-01-01`);
  const [preview, setPreview] = useState<GlPreview>();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState<null | 'enable' | 'disable'>(null);
  const refresh = () => ['gl-setting', 'gl-runs', 'gl-entries', 'gl-issues', 'gl-recon', 'gl-accounts', 'gl-roles'].forEach(k => qc.invalidateQueries({ queryKey: [k] }));
  const act = async (f: () => Promise<unknown>) => { setBusy(true); setErr(undefined); try { await f(); } catch (x) { setErr(errText(x)); } finally { setBusy(false); } };
  const ready = s.accountCount > 0 && s.mappedRoles === s.totalRoles;
  return (
    <div className="space-y-4">
      {err && <Alert tone="danger">{err}</Alert>}
      <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Info label="Chế độ kế toán">Thông tư 99/2025/TT-BTC</Info>
        <Info label="Định khoản tự động">{s.enabled ? <Badge tone="success">Đang bật</Badge> : <Badge tone="neutral">Chưa bật</Badge>}</Info>
        <Info label="Ngày bắt đầu ghi sổ">{s.startDate ? fmtDate(s.startDate) : '—'}</Info>
        <Info label="Lần chạy gần nhất">{s.lastRunAt ? fmtDateTime(s.lastRunAt) : '—'}</Info>
        <Info label="Hệ thống tài khoản">{s.accountCount} tài khoản</Info>
        <Info label="Tài khoản định khoản">{s.mappedRoles}/{s.totalRoles} vai trò đã gán</Info>
        <Info label="Bút toán">{s.entryCount.toLocaleString('vi-VN')}</Info>
        <Info label="Chứng từ chưa định khoản được">{s.issueCount.toLocaleString('vi-VN')}</Info>
      </dl>
      <OptionsCard s={s} />
      {s.accountCount === 0 && <Alert tone="info">Bước 1: nạp hệ thống tài khoản TT99 ở thẻ “Hệ thống tài khoản”. Bước 2: kiểm tra tài khoản định khoản. Bước 3: xem trước và bật.</Alert>}
      {s.canSetup && !s.enabled && (
        <Card><CardHeader title="Định khoản lại toàn bộ lịch sử" subtitle="Xem trước không ghi gì vào sổ. Khi bật, mọi chứng từ từ ngày bắt đầu được định khoản một lần theo ngày của chứng từ (kể cả kỳ đã khóa), sau đó hệ thống tự định khoản chứng từ mới khoảng 5 phút một lần." />
          <CardBody>
            <div className="flex flex-col gap-3 sm:flex-row sm:items-end">
              <Field label="Ngày bắt đầu ghi sổ" required hint={s.startDate ? 'Đã có bút toán tự động: giữ ngày bắt đầu cũ.' : 'Chứng từ trước ngày này cần bút toán số dư đầu kỳ.'}>
                <Input type="date" value={start} disabled={!!s.startDate && s.entryCount > 0} onChange={e => { setStart(e.target.value); setPreview(undefined); }} />
              </Field>
              <Button variant="secondary" icon={<Eye className="h-4 w-4" />} loading={busy} disabled={!ready}
                onClick={() => act(async () => setPreview(await glApi.preview(start)))}>Xem trước</Button>
              <Button icon={<Play className="h-4 w-4" />} disabled={!preview || preview.issueCount > 0 || busy} onClick={() => setConfirm('enable')}>Bật và định khoản</Button>
            </div>
            {!ready && <p className="mt-2 text-sm text-warning">Cần nạp hệ thống tài khoản và gán đủ tài khoản định khoản trước.</p>}
            {preview && (
              <div className="mt-4 space-y-4">
                <dl className="grid gap-3 sm:grid-cols-4">
                  <Info label="Bút toán sẽ ghi"><span className="tabular-nums">{preview.entryCount.toLocaleString('vi-VN')}</span></Info>
                  <Info label="Bút toán đảo"><span className="tabular-nums">{preview.reversalCount.toLocaleString('vi-VN')}</span></Info>
                  <Info label="Tổng phát sinh"><span className="tabular-nums">{fmtMoney(preview.totalDebit)}</span></Info>
                  <Info label="Ghi vào kỳ đã khóa"><span className="tabular-nums">{preview.closedPeriodEntries.toLocaleString('vi-VN')}</span></Info>
                </dl>
                {preview.issueCount > 0 && <Alert tone="warning">{preview.issueCount} chứng từ không định khoản được – xử lý trước khi bật (thường do thiếu tài khoản định khoản).</Alert>}
                <IssueList issues={preview.issues} />
                <div className="overflow-x-auto">
                  <table className="w-full min-w-[520px] text-sm"><caption className="text-left text-sm font-medium">Theo loại chứng từ</caption>
                    <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Chứng từ</th>
                      <th scope="col" className="px-3 py-2 text-right">Bút toán</th><th scope="col" className="px-3 py-2 text-right">Số tiền</th></tr></thead>
                    <tbody>{preview.sources.map(x => <tr key={x.sourceType} className="border-t border-line"><th scope="row" className="px-3 py-1.5 text-left font-normal">{x.label}</th>
                      <td className="px-3 py-1.5 text-right tabular-nums">{x.entries}</td><td className="px-3 py-1.5 text-right tabular-nums">{fmtMoney(x.amount)}</td></tr>)}</tbody>
                  </table>
                </div>
                <div className="overflow-x-auto">
                  <table className="w-full min-w-[520px] text-sm"><caption className="text-left text-sm font-medium">Theo tài khoản</caption>
                    <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Tài khoản</th>
                      <th scope="col" className="px-3 py-2 text-right">Nợ</th><th scope="col" className="px-3 py-2 text-right">Có</th></tr></thead>
                    <tbody>{preview.accounts.map(x => <tr key={x.accountCode} className="border-t border-line"><th scope="row" className="px-3 py-1.5 text-left font-normal">{x.accountCode} – {x.accountName}</th>
                      <td className="px-3 py-1.5 text-right tabular-nums">{fmtMoney(x.debit)}</td><td className="px-3 py-1.5 text-right tabular-nums">{fmtMoney(x.credit)}</td></tr>)}</tbody>
                  </table>
                </div>
                <div><h3 className="mb-2 text-sm font-medium">Đối chiếu sau khi định khoản</h3><ReconTable items={preview.reconciliation} caption="Đối chiếu sổ cái với sổ chi tiết sau khi định khoản" /></div>
              </div>
            )}
          </CardBody></Card>
      )}
      {s.enabled && (
        <div className="flex flex-wrap gap-2">
          {s.canManage && <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" />} loading={busy}
            onClick={() => act(async () => { const r = await glApi.run(); toast.success(`Đã định khoản ${r.entryCount} chứng từ mới.`); refresh(); })}>Định khoản ngay</Button>}
          {s.canSetup && <Button variant="secondary" icon={<Pause className="h-4 w-4" />} onClick={() => setConfirm('disable')}>Tạm dừng định khoản tự động</Button>}
        </div>
      )}
      <ConfirmDialog open={confirm === 'enable'} onClose={() => setConfirm(null)} title="Bật định khoản tự động" confirmLabel="Bật và định khoản"
        message={`Hệ thống sẽ ghi ${preview?.entryCount ?? 0} bút toán và ${preview?.reversalCount ?? 0} bút toán đảo cho chứng từ từ ngày ${fmtDate(start)}. Bút toán tự động không sửa, không xóa được; chỉ đảo theo chứng từ gốc. Ngày bắt đầu cố định sau lần này.`}
        onConfirm={async () => {
          const r = await glApi.enable(start);
          toast.success(`Đã định khoản ${r.entryCount} bút toán.`); setPreview(undefined); refresh();
        }} />
      <ConfirmDialog open={confirm === 'disable'} onClose={() => setConfirm(null)} title="Tạm dừng định khoản tự động" tone="danger" confirmLabel="Tạm dừng"
        message="Bút toán đã ghi giữ nguyên. Chứng từ mới chưa được định khoản cho đến khi bật lại (khi bật lại, hệ thống định khoản bù từ ngày bắt đầu cũ)."
        onConfirm={async () => { await glApi.disable(); toast.success('Đã tạm dừng định khoản tự động.'); refresh(); }} />
    </div>
  );
}

// ------------------------------------------------------------------ chart of accounts
function AccountDialog({ account, onClose }: { account: GlAccountDto | 'new' | null; onClose: () => void }) {
  const qc = useQueryClient();
  const isNew = account === 'new';
  const [f, setF] = useState({ code: '', name: '', nature: 'DEBIT', isActive: true, trackPartner: false, trackProject: false, note: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!account) return;
    setErr(undefined);
    setF(account === 'new' ? { code: '', name: '', nature: 'DEBIT', isActive: true, trackPartner: false, trackProject: false, note: '' }
      : { code: account.code, name: account.name, nature: account.nature, isActive: account.isActive, trackPartner: account.trackPartner, trackProject: account.trackProject, note: account.note ?? '' });
  }, [account]);
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      const input = { name: f.name.trim(), nature: f.nature, isActive: f.isActive, trackPartner: f.trackPartner, trackProject: f.trackProject, note: f.note.trim() || null };
      if (isNew) await glApi.createAccount({ ...input, code: f.code.trim() });
      else await glApi.updateAccount((account as GlAccountDto).id, { ...input, rowVersion: (account as GlAccountDto).rowVersion });
      qc.invalidateQueries({ queryKey: ['gl-accounts'] }); qc.invalidateQueries({ queryKey: ['gl-setting'] });
      toast.success(isNew ? 'Đã thêm tài khoản.' : 'Đã lưu tài khoản.'); onClose();
    } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  return (
    <Modal open={account !== null} onClose={onClose} title={isNew ? 'Thêm tài khoản chi tiết' : `Tài khoản ${f.code}`}
      description={isNew ? 'Mã tài khoản con bắt đầu bằng mã tài khoản cha (vd. 6271 dưới 627). Không mở tài khoản con cho tài khoản đã có phát sinh hoặc đang dùng để định khoản.' : undefined}
      footer={<><Button variant="secondary" onClick={onClose}>Đóng</Button><Button loading={busy} icon={<Save className="h-4 w-4" />} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Số hiệu tài khoản" required><Input value={f.code} disabled={!isNew} maxLength={20} inputMode="numeric" onChange={e => setF(x => ({ ...x, code: e.target.value }))} /></Field>
        <Field label="Tính chất số dư" required>
          <Select value={f.nature} onChange={e => setF(x => ({ ...x, nature: e.target.value }))}>{Object.entries(glNature).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
        </Field>
        <Field label="Tên tài khoản" required className="sm:col-span-2"><Input value={f.name} maxLength={255} onChange={e => setF(x => ({ ...x, name: e.target.value }))} /></Field>
        <div className="space-y-2 sm:col-span-2">
          <Checkbox label="Theo dõi theo đối tượng (khách hàng, nhà cung cấp…)" checked={f.trackPartner} onChange={v => setF(x => ({ ...x, trackPartner: v }))} />
          <Checkbox label="Theo dõi theo dự án" checked={f.trackProject} onChange={v => setF(x => ({ ...x, trackProject: v }))} />
          <Checkbox label="Đang sử dụng" checked={f.isActive} onChange={v => setF(x => ({ ...x, isActive: v }))} />
        </div>
        <Field label="Ghi chú" className="sm:col-span-2"><Textarea rows={2} maxLength={500} value={f.note} onChange={e => setF(x => ({ ...x, note: e.target.value }))} /></Field>
      </div>
    </Modal>
  );
}

function Chart({ s }: { s: GlSettingDto }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['gl-accounts'], queryFn: glApi.accounts });
  const [search, setSearch] = useState('');
  const [editing, setEditing] = useState<GlAccountDto | 'new' | null>(null);
  const [busy, setBusy] = useState(false);
  const rows = useMemo(() => {
    const t = search.trim().toLowerCase();
    return (q.data ?? []).filter(a => !t || a.code.startsWith(t) || a.name.toLowerCase().includes(t));
  }, [q.data, search]);
  const columns: Column<GlAccountDto>[] = [
    { key: 'code', header: 'Số hiệu', cell: a => <span className="font-medium tabular-nums" style={{ paddingLeft: `${Math.max(0, a.code.length - 3) * 0.5}rem` }}>{a.code}</span> },
    { key: 'name', header: 'Tên tài khoản', cell: a => <span className={a.isPostable ? '' : 'font-semibold'}>{a.name}</span> },
    { key: 'nat', header: 'Số dư', hideBelow: 'md', cell: a => glNature[a.nature] ?? a.nature },
    { key: 'flags', header: 'Đặc điểm', hideBelow: 'lg', cell: a => <span className="flex flex-wrap gap-1">
      {a.isPostable ? <Badge tone="info">Chi tiết</Badge> : <Badge tone="neutral">Tổng hợp</Badge>}
      {a.trackPartner && <Badge tone="neutral">Đối tượng</Badge>}{a.trackProject && <Badge tone="neutral">Dự án</Badge>}
      {!a.isActive && <Badge tone="warning">Ngưng dùng</Badge>}{a.isSystem && <Badge tone="primary">TT99</Badge>}</span> },
    { key: 'act', header: '', align: 'right', cell: a => s.canSetup ? <Button variant="ghost" size="sm" icon={<Pencil className="h-4 w-4" />} aria-label={`Sửa tài khoản ${a.code}`}
      onClick={e => { e.stopPropagation(); setEditing(a); }}>Sửa</Button> : null },
  ];
  return (
    <div>
      <div className="mb-3 flex flex-col gap-3 sm:flex-row sm:items-center">
        <SearchBox value={search} onChange={setSearch} placeholder="Số hiệu hoặc tên tài khoản…" label="Tìm tài khoản" />
        {s.canSetup && <div className="flex gap-2 sm:ml-auto">
          <Button variant="secondary" icon={<ListChecks className="h-4 w-4" />} loading={busy} onClick={async () => {
            setBusy(true);
            try { const n = await glApi.seed(); toast.success(n > 0 ? `Đã nạp thêm ${n} tài khoản TT99.` : 'Hệ thống tài khoản đã đủ.'); ['gl-accounts', 'gl-setting', 'gl-roles'].forEach(k => qc.invalidateQueries({ queryKey: [k] })); }
            catch (x) { toast.error(errText(x)); } finally { setBusy(false); }
          }}>Nạp hệ thống tài khoản TT99</Button>
          <Button icon={<Plus className="h-4 w-4" />} disabled={(q.data ?? []).length === 0} onClick={() => setEditing('new')}>Thêm tài khoản</Button>
        </div>}
      </div>
      <DataTable caption="Hệ thống tài khoản" columns={columns} data={paged(rows)} loading={q.isFetching && !q.data} error={q.error} onRetry={() => q.refetch()} rowKey={a => a.id}
        empty={<EmptyState title="Chưa có hệ thống tài khoản" description="Nạp danh mục tài khoản theo Thông tư 99/2025/TT-BTC rồi bổ sung tài khoản chi tiết nếu cần." />}
        mobileCard={a => <div className="flex justify-between gap-2"><p><span className="font-medium">{a.code}</span> {a.name}</p>{!a.isActive && <Badge tone="warning">Ngưng</Badge>}</div>} />
      <AccountDialog account={editing} onClose={() => setEditing(null)} />
    </div>
  );
}

// ------------------------------------------------------------------ posting roles
function Roles({ s }: { s: GlSettingDto }) {
  const qc = useQueryClient();
  const roles = useQuery({ queryKey: ['gl-roles'], queryFn: glApi.roles });
  const accounts = useQuery({ queryKey: ['gl-accounts'], queryFn: glApi.accounts });
  const [draft, setDraft] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const postable = (accounts.data ?? []).filter(a => a.isPostable && a.isActive);
  const changed = Object.entries(draft).filter(([k, v]) => v && String(roles.data?.find(r => r.roleCode === k)?.accountId ?? '') !== v);
  const columns: Column<GlRoleDto>[] = [
    { key: 'role', header: 'Nghiệp vụ', cell: r => <div><p>{r.label}{r.group === 'CLOSING' && <Badge tone="info" className="ml-2">Kết chuyển</Badge>}</p>
      <p className="text-xs text-ink-muted">Mặc định TT99: {r.defaultAccount}</p></div> },
    { key: 'acc', header: 'Tài khoản định khoản', cell: r => s.canSetup
      ? <Select aria-label={`Tài khoản cho ${r.label}`} value={draft[r.roleCode] ?? (r.accountId ? String(r.accountId) : '')} onChange={e => setDraft(d => ({ ...d, [r.roleCode]: e.target.value }))}>
          <option value="">Chưa gán…</option>{postable.map(a => <option key={a.id} value={a.id}>{accountLabel(a)}</option>)}
        </Select>
      : <span>{r.accountCode ? `${r.accountCode} – ${r.accountName}` : '—'}</span> },
    { key: 'ok', header: 'Trạng thái', cell: r => (r.valid ? <Badge tone="success">Hợp lệ</Badge> : <Badge tone="warning">Cần gán tài khoản chi tiết</Badge>) },
  ];
  return (
    <div>
      <p className="mb-3 text-sm text-ink-muted">Mỗi nghiệp vụ định khoản vào một tài khoản chi tiết. Đổi tài khoản chỉ áp dụng cho bút toán ghi sau đó; bút toán đã ghi giữ nguyên.
        Các dòng “Kết chuyển” chỉ dùng khi kết chuyển cuối kỳ; định khoản tự động không cần chúng.</p>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <DataTable caption="Tài khoản định khoản theo nghiệp vụ" columns={columns} data={roles.data && paged(roles.data)} loading={roles.isFetching && !roles.data}
        error={roles.error} onRetry={() => roles.refetch()} rowKey={r => r.roleCode}
        empty={<EmptyState title="Chưa có hệ thống tài khoản" description="Nạp hệ thống tài khoản TT99 trước." />}
        mobileCard={r => <div><p>{r.label}</p><p className="text-xs text-ink-muted">{r.accountCode ?? 'Chưa gán'}</p></div>} />
      {s.canSetup && <div className="mt-3 flex justify-end">
        <Button icon={<Save className="h-4 w-4" />} disabled={changed.length === 0} loading={busy} onClick={async () => {
          setBusy(true); setErr(undefined);
          try {
            qc.setQueryData(['gl-roles'], await glApi.setRoles(changed.map(([roleCode, v]) => ({ roleCode, accountId: Number(v) }))));
            setDraft({}); qc.invalidateQueries({ queryKey: ['gl-setting'] }); toast.success('Đã lưu tài khoản định khoản.');
          } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
        }}>Lưu {changed.length > 0 ? `(${changed.length})` : ''}</Button>
      </div>}
    </div>
  );
}

// ------------------------------------------------------------------ runs, issues, reconciliation
function Runs() {
  const q = useQuery({ queryKey: ['gl-runs'], queryFn: glApi.runs });
  const columns: Column<GlRunDto>[] = [
    { key: 'at', header: 'Thời điểm', cell: r => <span>{fmtDateTime(r.startedAt)}</span> },
    { key: 'mode', header: 'Kiểu', cell: r => glRunMode[r.mode] ?? r.mode },
    { key: 'n', header: 'Bút toán', align: 'right', cell: r => <span className="tabular-nums">{r.entryCount}</span> },
    { key: 'iss', header: 'Lỗi', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{r.issueCount}</span> },
    { key: 'amt', header: 'Phát sinh', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{fmtMoney(r.totalDebit)}</span> },
    { key: 'by', header: 'Người chạy', hideBelow: 'lg', cell: r => r.createdByName ?? 'Hệ thống' },
    { key: 'st', header: 'Kết quả', cell: r => <div><LabelBadge map={glRunStatus} status={r.status} dot />{r.message && <p className="text-xs text-ink-muted">{r.message}</p>}</div> },
  ];
  return <DataTable caption="Các lượt định khoản" columns={columns} data={q.data && paged(q.data)} loading={q.isFetching && !q.data} error={q.error} onRetry={() => q.refetch()}
    rowKey={r => r.id} empty={<EmptyState title="Chưa có lượt định khoản" />}
    mobileCard={r => <div className="flex justify-between gap-2"><p>{fmtDateTime(r.startedAt)} · {r.entryCount} bút toán</p><LabelBadge map={glRunStatus} status={r.status} /></div>} />;
}

function Issues() {
  const [page, setPage] = useState(1);
  const q = useQuery({ queryKey: ['gl-issues', page], queryFn: () => glApi.issues({ page, pageSize: 50 }), placeholderData: keepPreviousData });
  const columns: Column<GlIssueDto>[] = [
    { key: 'src', header: 'Chứng từ', cell: i => { const to = glSourcePath(i.sourceType, i.sourceId); return <div><p>{glSource[i.sourceType] ?? i.sourceType}</p>
      <p className="text-xs">{to ? <Link to={to} onClick={e => e.stopPropagation()} className="text-primary hover:underline">{i.sourceNo ?? `#${i.sourceId}`}</Link> : i.sourceNo ?? `#${i.sourceId}`}</p></div>; } },
    { key: 'd', header: 'Ngày', hideBelow: 'md', cell: i => fmtDate(i.entryDate) },
    { key: 'c', header: 'Lý do', cell: i => <div><Badge tone="warning">{glIssueCode[i.code] ?? i.code}</Badge><p className="text-sm">{i.message}</p></div> },
    { key: 'seen', header: 'Phát hiện', hideBelow: 'lg', cell: i => <span className="text-xs">{fmtDateTime(i.firstSeenAt)}</span> },
  ];
  return <DataTable caption="Chứng từ chưa định khoản được" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={i => i.id}
    onPage={setPage} empty={<EmptyState title="Không có chứng từ lỗi" description="Mọi chứng từ đều đã định khoản được." />}
    mobileCard={i => <div><p>{glSource[i.sourceType] ?? i.sourceType} {i.sourceNo}</p><p className="text-xs text-ink-muted">{i.message}</p></div>} />;
}

function Reconciliation() {
  const q = useQuery({ queryKey: ['gl-recon'], queryFn: glApi.reconciliation });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return <ReconTable items={q.data} caption="Đối chiếu sổ cái với sổ chi tiết" />;
}

export default function GlSetupPage() {
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'overview';
  const q = useQuery({ queryKey: ['gl-setting'], queryFn: glApi.setting });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const s = q.data;
  const tabs = [
    { key: 'overview', label: 'Tổng quan' }, { key: 'chart', label: 'Hệ thống tài khoản', count: s.accountCount },
    { key: 'roles', label: 'Tài khoản định khoản' }, { key: 'recon', label: 'Đối chiếu' }, { key: 'runs', label: 'Lượt định khoản' },
    { key: 'issues', label: 'Chứng từ lỗi', count: s.issueCount },
  ];
  return (
    <>
      <PageHeader title="Thiết lập kế toán" subtitle="Hệ thống tài khoản TT99/2025, tài khoản định khoản theo nghiệp vụ, bật định khoản tự động và đối chiếu sổ cái với sổ chi tiết." />
      <Card>
        <div className="border-b border-line px-4 pt-2"><Tabs idPrefix="gls" value={tab} onChange={k => setSp({ tab: k }, { replace: true })} items={tabs} /></div>
        <CardBody>
          <div role="tabpanel" id={`gls-panel-${tab}`} aria-labelledby={`gls-${tab}`}>
            {tab === 'chart' ? <Chart s={s} /> : tab === 'roles' ? <Roles s={s} /> : tab === 'recon' ? <Reconciliation />
              : tab === 'runs' ? <Runs /> : tab === 'issues' ? <Issues /> : <Overview s={s} />}
          </div>
        </CardBody>
      </Card>
    </>
  );
}
