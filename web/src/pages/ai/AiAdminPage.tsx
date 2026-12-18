import { useLayoutEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Bot, Coins, Edit3, Gauge, Plug, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { StatCard } from '../../components/StatCard';
import { HttpError } from '../../services/http';
import { aiAdminApi } from '../../services/analyticsApi';
import type { AiProvider } from '../../types/analytics';
import { fmtDate, fmtNumber, parseNumber } from '../../utils/format';
import { aiProvider } from '../../utils/labels';
import { today } from '../../modules/purchasing/shared';
import { WorkAiSettingCard } from '../../modules/work/WorkAiPanels';

const currentPeriod = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`; };
const nextPeriod = () => { const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() + 1); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`; };
const usd = (v: number | null | undefined) => (v == null ? '—' : `$${fmtNumber(Math.round(v * 10000) / 10000)}`);

function ProviderDialog({ open, onClose, initial }: { open: boolean; onClose: () => void; initial?: AiProvider }) {
  const qc = useQueryClient();
  const empty = { code: 'ANTHROPIC', name: '', baseUrl: '', key: '', model: 'claude-opus-5-5', active: true, inCost: '', outCost: '' };
  const [f, setF] = useState(empty);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined);
    setF(initial ? { code: initial.providerCode, name: initial.displayName, baseUrl: initial.baseUrl ?? '', key: '', model: initial.defaultModel, active: initial.isActive,
      inCost: initial.inputCostPerMTok?.toString() ?? '', outCost: initial.outputCostPerMTok?.toString() ?? '' } : empty);
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const needsUrl = f.code === 'AZURE_OPENAI' || f.code === 'COMPATIBLE';
  const save = async () => {
    if (!f.name.trim() || !f.model.trim()) return setErr('Nhập tên hiển thị và mô hình.');
    if (!initial && !f.key.trim()) return setErr('Nhập khóa API.');
    if (needsUrl && !f.baseUrl.trim()) return setErr('Nhà cung cấp này cần địa chỉ máy chủ.');
    setBusy(true); setErr(undefined);
    const body = { providerCode: f.code, displayName: f.name.trim(), baseUrl: f.baseUrl.trim() || null, apiKey: f.key.trim() || null, defaultModel: f.model.trim(),
      isActive: f.active, inputCostPerMTok: f.inCost ? parseNumber(f.inCost) : null, outputCostPerMTok: f.outCost ? parseNumber(f.outCost) : null, rowVersion: initial?.rowVersion ?? null };
    try {
      if (initial) await aiAdminApi.updateProvider(initial.id, body); else await aiAdminApi.createProvider(body);
      toast.success('Đã lưu cấu hình.');
      void qc.invalidateQueries({ queryKey: ['ai-providers'] }); void qc.invalidateQueries({ queryKey: ['ai-status'] });
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={initial ? `Sửa ${initial.displayName}` : 'Thêm nhà cung cấp AI'}
      description="Khóa API được mã hóa khi lưu và không bao giờ hiển thị lại. Chỉ một nhà cung cấp được bật tại một thời điểm."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Nhà cung cấp" required><Select value={f.code} onChange={e => setF({ ...f, code: e.target.value })}>
          {Object.entries(aiProvider).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Tên hiển thị" required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Mô hình mặc định" required hint={f.code === 'AZURE_OPENAI' ? 'Tên deployment trên Azure' : undefined}><Input value={f.model} maxLength={100} onChange={e => setF({ ...f, model: e.target.value })} /></Field>
        <Field label="Địa chỉ máy chủ" required={needsUrl} hint="https://… (để trống để dùng địa chỉ chính thức)"><Input value={f.baseUrl} maxLength={500} onChange={e => setF({ ...f, baseUrl: e.target.value })} /></Field>
        <Field label="Khóa API" required={!initial} hint={initial ? `Hiện tại: ${initial.apiKeyHint} – để trống nếu không đổi` : undefined} className="sm:col-span-2">
          <Input type="password" autoComplete="off" value={f.key} maxLength={500} onChange={e => setF({ ...f, key: e.target.value })} />
        </Field>
        <Field label="Đơn giá đầu vào (USD / 1 triệu token)"><Input inputMode="decimal" value={f.inCost} onChange={e => setF({ ...f, inCost: e.target.value })} /></Field>
        <Field label="Đơn giá đầu ra (USD / 1 triệu token)"><Input inputMode="decimal" value={f.outCost} onChange={e => setF({ ...f, outCost: e.target.value })} /></Field>
        <div className="sm:col-span-2"><Checkbox label="Dùng nhà cung cấp này (tắt các nhà cung cấp khác)" checked={f.active} onChange={v => setF({ ...f, active: v })} /></div>
      </div>
    </Modal>
  );
}

function BudgetCard() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['ai-budgets'], queryFn: aiAdminApi.budgets });
  const [period, setPeriod] = useState(currentPeriod());
  const [tokens, setTokens] = useState('');
  const [cost, setCost] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const cur = q.data?.find(b => b.periodMonth === currentPeriod());
  useLayoutEffect(() => {
    const b = q.data?.find(x => x.periodMonth === period);
    setTokens(b?.tokenLimit?.toString() ?? ''); setCost(b?.costLimit?.toString() ?? '');
  }, [period, q.data]);
  const save = async () => {
    const t = tokens.trim() ? parseNumber(tokens) : null, c = cost.trim() ? parseNumber(cost) : null;
    if ((tokens.trim() && t == null) || (cost.trim() && c == null)) return setErr('Giới hạn phải là số.');
    setBusy(true); setErr(undefined);
    try { await aiAdminApi.setBudget(period, { tokenLimit: t, costLimit: c }); toast.success('Đã lưu ngân sách.'); void qc.invalidateQueries({ queryKey: ['ai-budgets'] }); void qc.invalidateQueries({ queryKey: ['ai-status'] }); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Ngân sách sử dụng" subtitle="Kiểm tra trước mỗi lần gọi AI. Tháng mới tự kế thừa giới hạn của tháng gần nhất; để trống = không giới hạn theo tiêu chí đó." />
      <CardBody className="space-y-4">
        {q.error && <ErrorState error={q.error} onRetry={() => q.refetch()} />}
        <div className="grid gap-3 sm:grid-cols-2">
          <StatCard label={`Token đã dùng (${currentPeriod()})`} value={fmtNumber(cur?.usedTokens ?? 0)} hint={cur?.tokenLimit != null ? `/ ${fmtNumber(cur.tokenLimit)}` : 'Không giới hạn'} icon={<Gauge className="h-5 w-5" />} />
          <StatCard label="Chi phí ước tính" value={usd(cur?.usedCost ?? 0)} hint={cur?.costLimit != null ? `/ ${usd(cur.costLimit)}` : 'Không giới hạn'} icon={<Coins className="h-5 w-5" />} />
        </div>
        {!cur && !q.isLoading && <Alert tone="warning">Chưa thiết lập ngân sách – trợ lý AI sẽ không chạy cho tới khi có ngân sách.</Alert>}
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-[auto_1fr_1fr_auto] sm:items-end">
          <Field label="Tháng"><Select value={period} onChange={e => setPeriod(e.target.value)}><option value={currentPeriod()}>{currentPeriod()}</option><option value={nextPeriod()}>{nextPeriod()}</option></Select></Field>
          <Field label="Giới hạn token"><Input inputMode="numeric" value={tokens} onChange={e => setTokens(e.target.value)} /></Field>
          <Field label="Giới hạn chi phí (USD)"><Input inputMode="decimal" value={cost} onChange={e => setCost(e.target.value)} /></Field>
          <Button loading={busy} onClick={save}>Lưu</Button>
        </div>
      </CardBody>
    </Card>
  );
}

function UsageCard() {
  const first = `${currentPeriod()}-01`;
  const [from, setFrom] = useState(first);
  const [to, setTo] = useState(today);
  const q = useQuery({ queryKey: ['ai-usage', from, to], queryFn: () => aiAdminApi.usage(from || undefined, to || undefined) });
  return (
    <Card>
      <CardHeader title="Nhật ký sử dụng" subtitle="Mỗi lần gọi mô hình đều được ghi: người dùng, mô hình, chức năng, token và chi phí." />
      <CardBody>
        <div className="mb-3 grid max-w-md grid-cols-2 gap-3">
          <Field label="Từ ngày"><Input type="date" value={from} onChange={e => setFrom(e.target.value)} /></Field>
          <Field label="Đến ngày"><Input type="date" value={to} onChange={e => setTo(e.target.value)} /></Field>
        </div>
        {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : q.data.rows.length === 0 ? <EmptyState title="Chưa có lượt sử dụng trong khoảng này" /> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Sử dụng AI theo ngày và người dùng</caption>
              <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted"><tr>
                <th className="px-3 py-2">Ngày</th><th className="px-3 py-2">Người dùng</th><th className="px-3 py-2">Chức năng</th><th className="px-3 py-2">Mô hình</th>
                <th className="px-3 py-2 text-right">Lượt</th><th className="px-3 py-2 text-right">Token vào</th><th className="px-3 py-2 text-right">Token ra</th><th className="px-3 py-2 text-right">Chi phí</th></tr></thead>
              <tbody className="divide-y divide-line">
                {q.data.rows.map((r, i) => (
                  <tr key={i}><td className="px-3 py-2">{fmtDate(r.day)}</td><td className="px-3 py-2">{r.userName ?? '—'}</td><td className="px-3 py-2">{r.feature}</td><td className="px-3 py-2">{r.model}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.calls)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.tokensIn)}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.tokensOut)}</td><td className="px-3 py-2 text-right tabular-nums">{usd(r.cost)}</td></tr>
                ))}
              </tbody>
              <tfoot className="font-medium"><tr><td className="px-3 py-2" colSpan={5}>Tổng</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.tokensIn)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.tokensOut)}</td><td className="px-3 py-2 text-right tabular-nums">{usd(q.data.cost)}</td></tr></tfoot>
            </table>
          </div>
        )}
      </CardBody>
    </Card>
  );
}

export default function AiAdminPage() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['ai-providers'], queryFn: aiAdminApi.providers });
  const [dialog, setDialog] = useState<{ open: boolean; p?: AiProvider }>({ open: false });
  const [removing, setRemoving] = useState<AiProvider>();
  const [testing, setTesting] = useState<number>();
  const test = async (p: AiProvider) => {
    setTesting(p.id);
    try { const r = await aiAdminApi.testProvider(p.id); if (r.ok) toast.success(`${r.message} (${r.tokensIn + r.tokensOut} token)`); else toast.error(r.message); }
    catch (e) { toast.error(e); } finally { setTesting(undefined); }
  };
  return (
    <>
      <PageHeader title="Cấu hình AI" subtitle="Nhà cung cấp, ngân sách và nhật ký sử dụng của trợ lý AI."
        actions={<Button icon={<Plus className="h-4 w-4" />} onClick={() => setDialog({ open: true })}>Thêm nhà cung cấp</Button>} />
      <div className="space-y-4">
        <Card>
          <CardHeader title="Nhà cung cấp" />
          {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data!.length === 0
            ? <EmptyState icon={<Bot className="h-6 w-6" />} title="Chưa cấu hình nhà cung cấp AI" description="Thêm một nhà cung cấp và ngân sách để bật trợ lý." />
            : (
              <ul className="divide-y divide-line">
                {q.data!.map(p => (
                  <li key={p.id} className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
                    <div className="min-w-0 flex-1">
                      <p className="font-medium text-ink">{p.displayName} {p.isActive ? <Badge tone="success">Đang dùng</Badge> : <Badge>Tắt</Badge>}</p>
                      <p className="text-sm text-ink-muted">{aiProvider[p.providerCode] ?? p.providerCode} · {p.defaultModel} · khóa {p.apiKeyHint}{p.baseUrl ? ` · ${p.baseUrl}` : ''}</p>
                      <p className="text-xs text-ink-muted">Đơn giá: vào {p.inputCostPerMTok != null ? `$${p.inputCostPerMTok}` : '—'} / ra {p.outputCostPerMTok != null ? `$${p.outputCostPerMTok}` : '—'} cho 1 triệu token</p>
                    </div>
                    <div className="flex gap-2">
                      <Button size="sm" variant="secondary" icon={<Plug className="h-4 w-4" />} loading={testing === p.id} onClick={() => test(p)}>Kiểm tra</Button>
                      <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDialog({ open: true, p })}>Sửa</Button>
                      <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} onClick={() => setRemoving(p)}>Xóa</Button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
        </Card>
        <BudgetCard />
        <WorkAiSettingCard />
        <UsageCard />
      </div>
      <ProviderDialog open={dialog.open} initial={dialog.p} onClose={() => setDialog({ open: false })} />
      <ConfirmDialog open={!!removing} onClose={() => setRemoving(undefined)} title="Xóa nhà cung cấp" confirmLabel="Xóa" tone="danger"
        message={`Xóa “${removing?.displayName ?? ''}”? Khóa API đã lưu sẽ không dùng được nữa. Nhật ký sử dụng vẫn được giữ.`}
        onConfirm={async () => { await aiAdminApi.removeProvider(removing!.id); toast.success('Đã xóa.'); void qc.invalidateQueries({ queryKey: ['ai-providers'] }); void qc.invalidateQueries({ queryKey: ['ai-status'] }); }} />
    </>
  );
}
