import { useLayoutEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CloudDownload, KeyRound } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, ErrorState, Field, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { connectionErrors, type ConnectionForm } from '../../modules/finance/bankStatements';
import { useActiveBanks } from '../../modules/finance/hooks';
import { useCan } from '../../hooks/usePermission';
import { bankConnectionApi } from '../../services/financeApi';
import { HttpError } from '../../services/http';
import type { BankConnectionDto, BankConnectionRunDto } from '../../types/finance';
import { P } from '../../types/permissions';
import { SePayWebhookSection } from './SePayWebhookSection';
import { fmtDate, fmtDateTime } from '../../utils/format';

const runStatus: Record<string, { label: string; tone: 'success' | 'neutral' | 'danger' | 'info' }> = {
  OK: { label: 'Đã lấy', tone: 'success' }, NO_NEW: { label: 'Không có giao dịch mới', tone: 'neutral' }, FAILED: { label: 'Lỗi', tone: 'danger' },
  RUNNING: { label: 'Đang lấy', tone: 'info' },
};

const blank = (): ConnectionForm => ({ providerCode: '', baseUrl: '', clientId: '', secret: '', syncIntervalMinutes: '', lookbackDays: '3', isActive: false });
const fromDto = (c: BankConnectionDto): ConnectionForm => ({
  providerCode: c.providerCode, baseUrl: c.baseUrl ?? '', clientId: c.clientId ?? '', secret: '', syncIntervalMinutes: c.syncIntervalMinutes ? String(c.syncIntervalMinutes) : '',
  lookbackDays: String(c.lookbackDays), isActive: c.isActive,
});

/**
 * Connection of a bank account to its bank's API: statements are fetched on demand ("Lấy sao kê ngay") or on a schedule and go through the same
 * duplicate check, balance check and auto-match as an imported file. The secret is write-only (never shown again); changing the server asks for it again.
 * Configuring needs bank management and integration rights; fetching needs bank management.
 */
export function BankConnectionDialog({ open, onClose, accountId }: { open: boolean; onClose: () => void; accountId?: number }) {
  const qc = useQueryClient();
  const canSync = useCan(P.pay.bankManage);
  const canIntegrate = useCan(P.core.integrationManage);
  const canConfigure = canSync && canIntegrate;
  const banks = useActiveBanks(open);
  const providers = useQuery({ queryKey: ['bank-providers'], queryFn: bankConnectionApi.providers, enabled: open, staleTime: 300_000 });
  const list = useQuery({ queryKey: ['bank-connections'], queryFn: bankConnectionApi.list, enabled: open, staleTime: 0 });
  const [bank, setBank] = useState('');
  const [f, setF] = useState<ConnectionForm>(blank);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState<null | 'save' | 'sync'>(null);
  const [lastRun, setLastRun] = useState<BankConnectionRunDto | null>(null);
  const conns = list.data ?? [];
  const conn = conns.find(c => String(c.bankAccountId) === bank) ?? null;
  const runs = useQuery({ queryKey: ['bank-connections', conn?.id, 'runs'], queryFn: () => bankConnectionApi.runs(conn!.id), enabled: open && !!conn });
  useLayoutEffect(() => { if (open) { setBank(accountId ? String(accountId) : ''); setErrs({}); setLastRun(null); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  useLayoutEffect(() => { setLastRun(null); }, [bank]);
  // reload the form when the saved connection changes (a fetch also updates it: keep the shown result)
  useLayoutEffect(() => { setF(conn ? fromDto(conn) : blank()); setErrs({}); }, [bank, conn?.rowVersion]); // eslint-disable-line react-hooks/exhaustive-deps
  const accounts = (banks.data ?? []).filter(b => b.accountType === 'BANK');
  const provider = providers.data?.find(p => p.code === f.providerCode);
  const set = (p: Partial<ConnectionForm>) => { setF(x => ({ ...x, ...p })); setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !(k in p) && k !== '_'))); };
  const save = async () => {
    const fe = connectionErrors(f, provider, conn);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    setBusy('save');
    try {
      await bankConnectionApi.save({
        bankAccountId: Number(bank), providerCode: f.providerCode, baseUrl: provider?.needsBaseUrl ? f.baseUrl.trim() : null,
        clientId: provider?.usesClientId ? f.clientId.trim() || null : null, secret: f.secret || null,
        syncIntervalMinutes: f.syncIntervalMinutes.trim() ? Number(f.syncIntervalMinutes) : null, lookbackDays: Number(f.lookbackDays), isActive: f.isActive,
        rowVersion: conn?.rowVersion ?? null,
      });
      set({ secret: '' });
      await qc.invalidateQueries({ queryKey: ['bank-connections'] });
      toast.success('Đã lưu kết nối ngân hàng.');
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(null); }
  };
  const sync = async () => {
    if (!conn) return;
    setBusy('sync'); setErrs({});
    try {
      const r = await bankConnectionApi.sync(conn.id);
      setLastRun(r);
      for (const k of ['bank-connections', 'bank-statements', 'bank-statement', 'statement-lines', 'bank-txns', 'banks']) qc.invalidateQueries({ queryKey: [k] });
      if (r.status === 'OK') toast.success(`Đã lấy ${r.lineCount} giao dịch mới.`);
      else if (r.status === 'NO_NEW') toast.success('Không có giao dịch mới.');
    } catch (e) { if (e instanceof HttpError) setErrs({ _: e.message }); else toast.error(e); } finally { setBusy(null); }
  };
  const dirty = !!conn && JSON.stringify({ ...fromDto(conn), secret: '' }) !== JSON.stringify({ ...f, secret: '' }) || !!f.secret;
  return (
    <Modal open={open} onClose={() => { if (!busy) onClose(); }} size="lg" title="Kết nối API ngân hàng"
      description="Lấy sao kê trực tiếp từ ngân hàng thay cho tải tệp. Giao dịch lấy về đi qua cùng bước loại trùng, kiểm tra số dư và tự ghép như sao kê nhập từ tệp; số dư sổ sách không thay đổi."
      footer={<>
        <Button variant="secondary" onClick={onClose} disabled={!!busy}>Đóng</Button>
        {conn && canSync && <Button variant="secondary" icon={<CloudDownload className="h-4 w-4" />} loading={busy === 'sync'} disabled={!!busy || !conn.isActive || dirty} onClick={sync}>Lấy sao kê ngay</Button>}
        {canConfigure && bank && <Button loading={busy === 'save'} disabled={!!busy} onClick={save}>Lưu kết nối</Button>}
      </>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      {lastRun && (lastRun.status === 'FAILED'
        ? <Alert tone="danger" className="mb-3">Lấy sao kê không thành công: {lastRun.message}</Alert>
        : <Alert tone={lastRun.status === 'OK' ? 'success' : 'info'} className="mb-3">
          {lastRun.status === 'OK' ? <>Đã lấy {lastRun.lineCount} giao dịch ({fmtDate(lastRun.fromDate)} – {fmtDate(lastRun.toDate)}), bỏ qua {lastRun.duplicates} đã có, tự ghép {lastRun.matched}. {lastRun.statementId && <Link className="underline" to={`/bank-statements/${lastRun.statementId}`}>Mở sao kê</Link>}</>
            : `Không có giao dịch mới từ ${fmtDate(lastRun.fromDate)} đến ${fmtDate(lastRun.toDate)}.`}
        </Alert>)}
      {!canConfigure && <Alert tone="info" className="mb-3">Chỉ người có quyền quản lý tài khoản ngân hàng và quản lý tích hợp mới cấu hình được kết nối.</Alert>}
      {providers.isPending || list.isPending ? <PageLoader /> : providers.error || list.error ? <ErrorState error={providers.error ?? list.error} onRetry={() => { providers.refetch(); list.refetch(); }} /> : <>
        <Field label="Tài khoản ngân hàng" required>
          <Select value={bank} disabled={!!accountId} onChange={e => setBank(e.target.value)}>
            <option value="">Chọn tài khoản…</option>
            {accounts.map(b => {
              const c = conns.find(x => x.bankAccountId === b.id);
              return <option key={b.id} value={b.id}>{b.accountCode} – {b.bankName} {b.accountNo}{c ? (c.isActive ? ' (đang kết nối)' : ' (tạm dừng)') : ''}</option>;
            })}
          </Select>
        </Field>
        {bank && <>
          {conn && (
            <p className="mt-3 flex flex-wrap items-center gap-2 text-sm">
              <Badge tone={conn.isActive ? 'success' : 'neutral'}>{conn.isActive ? 'Đang bật' : 'Tạm dừng'}</Badge>
              {conn.lastSyncAt ? <>Lần lấy gần nhất {fmtDateTime(conn.lastSyncAt)}{conn.lastSyncStatus && <Badge tone={runStatus[conn.lastSyncStatus].tone}>{runStatus[conn.lastSyncStatus].label}</Badge>}</> : <span className="text-ink-muted">Chưa lấy lần nào.</span>}
            </p>)}
          <fieldset disabled={!canConfigure} className="mt-4 grid gap-4 sm:grid-cols-2">
            <legend className="sr-only">Cấu hình kết nối</legend>
            <Field label="Chuẩn kết nối" required error={errs.providerCode} hint={provider?.description} className="sm:col-span-2">
              <Select value={f.providerCode} onChange={e => set({ providerCode: e.target.value })}>
                <option value="">Chọn…</option>
                {(providers.data ?? []).map(p => <option key={p.code} value={p.code}>{p.name}</option>)}
              </Select>
            </Field>
            {provider?.needsBaseUrl && <Field label="Địa chỉ API" required error={errs.baseUrl} hint="Do ngân hàng cung cấp, bắt đầu bằng https://" className="sm:col-span-2">
              <Input type="url" value={f.baseUrl} maxLength={500} placeholder="https://" onChange={e => set({ baseUrl: e.target.value })} /></Field>}
            {provider?.usesClientId && <Field label="Mã ứng dụng (client ID)" error={errs.clientId}><Input value={f.clientId} maxLength={200} autoComplete="off" onChange={e => set({ clientId: e.target.value })} /></Field>}
            {provider?.needsSecret && <Field label="Khóa bí mật (API key / token)" required={!conn?.hasSecret} error={errs.secret}
              hint={conn?.hasSecret ? 'Đã lưu (không hiển thị lại). Để trống để giữ nguyên.' : 'Lưu mã hóa; sau khi lưu không ai xem lại được.'}>
              <Input type="password" value={f.secret} autoComplete="new-password" placeholder={conn?.hasSecret ? conn.secretHint ?? '' : ''} onChange={e => set({ secret: e.target.value })} /></Field>}
            <Field label="Tự động lấy mỗi (phút)" error={errs.syncIntervalMinutes} hint="60 – 10.080. Để trống: chỉ lấy khi bấm.">
              <Input inputMode="numeric" value={f.syncIntervalMinutes} onChange={e => set({ syncIntervalMinutes: e.target.value })} /></Field>
            <Field label="Lấy lùi lại (ngày)" error={errs.lookbackDays} hint="Lấy lại vài ngày trước lần trước để không sót giao dịch ghi muộn; trùng được bỏ qua.">
              <Input inputMode="numeric" value={f.lookbackDays} onChange={e => set({ lookbackDays: e.target.value })} /></Field>
            <div className="sm:col-span-2"><Checkbox label="Bật kết nối" checked={f.isActive} onChange={v => set({ isActive: v })} /></div>
          </fieldset>
          {dirty && conn && <p className="mt-2 flex items-center gap-1 text-sm text-warning"><KeyRound className="h-4 w-4" aria-hidden />Lưu thay đổi trước khi lấy sao kê.</p>}
          {conn && (
            <section aria-labelledby="runs-h" className="mt-5">
              <h3 id="runs-h" className="mb-2 text-sm font-semibold">Lịch sử lấy sao kê</h3>
              {runs.isLoading ? <p className="text-sm text-ink-muted">Đang tải…</p> : (runs.data ?? []).length === 0 ? <p className="text-sm text-ink-muted">Chưa có.</p> : (
                <ul className="divide-y divide-line rounded-lg border border-line">{runs.data!.slice(0, 10).map(r => (
                  <li key={r.id} className="px-3 py-2 text-sm">
                    <p className="flex flex-wrap items-center gap-2"><Badge tone={runStatus[r.status].tone}>{runStatus[r.status].label}</Badge>{fmtDateTime(r.startedAt)}
                      <span className="text-ink-muted">· {r.triggerKind === 'SCHEDULE' ? 'Tự động' : r.createdByName ?? 'Thủ công'} · {fmtDate(r.fromDate)} – {fmtDate(r.toDate)}</span></p>
                    {r.status === 'OK' && <p className="text-xs text-ink-muted">{r.lineCount} giao dịch mới, {r.duplicates} trùng, tự ghép {r.matched}{r.statementId && <> · <Link className="text-primary underline" to={`/bank-statements/${r.statementId}`}>Mở sao kê</Link></>}</p>}
                    {r.status === 'FAILED' && r.message && <p className="text-xs text-danger">{r.message}</p>}
                  </li>))}</ul>)}
            </section>)}
          {conn && conn.providerCode === 'SEPAY' && f.providerCode === 'SEPAY' && <SePayWebhookSection conn={conn} canConfigure={canConfigure} />}
        </>}
      </>}
    </Modal>
  );
}
