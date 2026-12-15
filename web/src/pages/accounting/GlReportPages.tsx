import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Alert, Badge, Card, CardBody, EmptyState, ErrorState, Field, Input, PageLoader, Select, Tabs } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { PartnerPicker } from '../../components/PartnerPicker';
import { ProjectPicker } from '../../components/EntityPicker';
import { cx } from '../../design-system/cx';
import { vnToday } from '../../modules/accounting/labels';
import { glApi } from '../../services/accountingApi';
import type { GlTrialRow } from '../../types/accounting';
import { fmtDate, fmtNumber } from '../../utils/format';
import { accountLabel } from '../../modules/accounting/hooks';

const yearStart = () => `${vnToday().slice(0, 4)}-01-01`;
const n = (v: number) => (v ? fmtNumber(v) : '');

/** Range filter kept in the URL so a report can be reloaded and shared. */
function useRange() {
  const [sp, setSp] = useSearchParams();
  const from = sp.get('from') ?? yearStart();
  const to = sp.get('to') ?? vnToday();
  const set = (patch: Record<string, string | null>) => setSp(s => {
    for (const [k, v] of Object.entries(patch)) { if (v) s.set(k, v); else s.delete(k); }
    return s;
  }, { replace: true });
  return { sp, from, to, set };
}

function RangeInputs({ from, to, onChange }: { from: string; to: string; onChange: (p: { from?: string; to?: string }) => void }) {
  return (
    <>
      <Field label="Từ ngày"><Input type="date" value={from} max={to} onChange={e => e.target.value && onChange({ from: e.target.value })} /></Field>
      <Field label="Đến ngày"><Input type="date" value={to} min={from} onChange={e => e.target.value && onChange({ to: e.target.value })} /></Field>
    </>
  );
}

// ------------------------------------------------------------------ trial balance (Bảng cân đối số phát sinh)
function TrialBalance({ from, to, onOpen }: { from: string; to: string; onOpen: (code: string) => void }) {
  const q = useQuery({ queryKey: ['gl-trial', from, to], queryFn: () => glApi.trialBalance(from, to), placeholderData: keepPreviousData, enabled: from <= to });
  const [level, setLevel] = useState('9');
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const t = q.data;
  if (!t) return null;
  const rows = t.rows.filter(r => r.level <= Number(level));
  const cells = (r: GlTrialRow) => [r.openingDebit, r.openingCredit, r.periodDebit, r.periodCredit, r.closingDebit, r.closingCredit];
  return (
    <>
      <div className="mb-3 flex flex-wrap items-center gap-3">
        <Select aria-label="Cấp tài khoản hiển thị" value={level} onChange={e => setLevel(e.target.value)} className="w-56">
          <option value="1">Chỉ tài khoản cấp 1</option><option value="2">Đến cấp 2</option><option value="9">Mọi cấp</option>
        </Select>
        {t.balanced ? <Badge tone="success">Tổng Nợ = tổng Có</Badge> : <Badge tone="danger">Không cân – kiểm tra bút toán</Badge>}
      </div>
      {rows.length === 0 ? <EmptyState title="Chưa có số liệu trong kỳ" description="Bật định khoản tự động hoặc ghi bút toán số dư đầu kỳ." /> : (
        <div className="overflow-x-auto">
          <table className="min-w-[900px] w-full text-sm">
            <caption className="sr-only">Bảng cân đối số phát sinh từ {fmtDate(t.from)} đến {fmtDate(t.to)}</caption>
            <thead className="bg-slate-50 text-left text-xs text-ink-muted">
              <tr><th scope="col" rowSpan={2} className="px-3 py-2">Tài khoản</th><th scope="col" colSpan={2} className="px-3 py-2 text-center">Số dư đầu kỳ</th>
                <th scope="col" colSpan={2} className="px-3 py-2 text-center">Số phát sinh trong kỳ</th><th scope="col" colSpan={2} className="px-3 py-2 text-center">Số dư cuối kỳ</th></tr>
              <tr>{['Nợ', 'Có', 'Nợ', 'Có', 'Nợ', 'Có'].map((h, i) => <th key={i} scope="col" className="px-3 py-1 text-right">{h}</th>)}</tr>
            </thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={`${r.code}-${i}`} className={cx('border-t border-line', r.level === 1 && 'font-semibold')}>
                  <th scope="row" className="px-3 py-1.5 text-left font-normal" style={{ paddingLeft: `${0.75 + (r.level - 1) * 1}rem` }}>
                    {r.isPostable
                      ? <button type="button" className="text-left text-primary hover:underline" onClick={() => onOpen(r.code)}>{r.code}</button>
                      : <span className={r.level === 1 ? 'font-semibold' : ''}>{r.code}</span>}
                    <span className="ml-2 text-ink-muted">{r.name}</span>
                  </th>
                  {cells(r).map((v, j) => <td key={j} className="px-3 py-1.5 text-right tabular-nums">{n(v)}</td>)}
                </tr>
              ))}
              <tr className="border-t-2 border-ink font-semibold">
                <th scope="row" className="px-3 py-2 text-left">Tổng cộng</th>
                {cells(t.total).map((v, j) => <td key={j} className="px-3 py-2 text-right tabular-nums">{fmtNumber(v)}</td>)}
              </tr>
            </tbody>
          </table>
        </div>
      )}
      <p className="mt-2 text-xs text-ink-muted">Đơn vị: đồng. Tài khoản lưỡng tính (131, 331, 1388, 3388…) cộng số dư hai bên theo từng đối tượng, không bù trừ. Bấm mã tài khoản để xem sổ cái.</p>
    </>
  );
}

// ------------------------------------------------------------------ account ledger (Sổ cái / sổ chi tiết)
function AccountLedger({ from, to, accountCode, onAccount }: { from: string; to: string; accountCode: string | null; onAccount: (code: string) => void }) {
  const accounts = useQuery({ queryKey: ['gl-accounts'], queryFn: glApi.accounts, staleTime: 60_000 });
  const [partner, setPartner] = useState<{ id: number | null; name: string | null }>({ id: null, name: null });
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const acc = (accounts.data ?? []).find(a => a.code === accountCode);
  const q = useQuery({ queryKey: ['gl-ledger', acc?.id, from, to, partner.id, project.id], enabled: !!acc && from <= to, placeholderData: keepPreviousData,
    queryFn: () => glApi.accountLedger(acc!.id, from, to, partner.id, project.id) });
  const l = q.data;
  return (
    <>
      <div className="mb-4 grid gap-3 md:grid-cols-3">
        <Field label="Tài khoản" required>
          <Select value={accountCode ?? ''} onChange={e => onAccount(e.target.value)}>
            <option value="">Chọn tài khoản…</option>{(accounts.data ?? []).filter(a => a.isActive).map(a => <option key={a.id} value={a.code}>{accountLabel(a)}</option>)}
          </Select>
        </Field>
        <Field label="Đối tượng"><PartnerPicker value={partner.id} valueLabel={partner.name} onChange={(id, name) => setPartner({ id, name })} /></Field>
        <Field label="Dự án"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, label) => setProject({ id, label })} /></Field>
      </div>
      {!acc ? <EmptyState title="Chọn tài khoản để xem sổ" /> : q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : l && (
        <>
          <dl className="mb-3 grid gap-3 sm:grid-cols-4">
            {[['Số dư đầu kỳ', l.openingBalance], ['Phát sinh Nợ', l.periodDebit], ['Phát sinh Có', l.periodCredit], ['Số dư cuối kỳ', l.closingBalance]].map(([k, v]) => (
              <div key={k as string} className="rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">{k}</dt>
                <dd className="font-semibold tabular-nums">{fmtNumber(Math.abs(v as number))} {(k as string).startsWith('Số dư') && (v as number) !== 0 ? ((v as number) > 0 ? 'Nợ' : 'Có') : ''}</dd></div>
            ))}
          </dl>
          {l.truncated && <Alert tone="warning" className="mb-3">Kỳ có quá nhiều dòng – chỉ hiển thị 5.000 dòng đầu; thu hẹp khoảng ngày hoặc lọc theo đối tượng.</Alert>}
          <div className="overflow-x-auto">
            <table className="min-w-[900px] w-full text-sm">
              <caption className="sr-only">Sổ cái tài khoản {l.accountCode} từ {fmtDate(l.from)} đến {fmtDate(l.to)}</caption>
              <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">Ngày</th><th scope="col" className="px-3 py-2">Bút toán</th><th scope="col" className="px-3 py-2">Diễn giải</th>
                <th scope="col" className="px-3 py-2">TK đối ứng</th><th scope="col" className="px-3 py-2 text-right">Nợ</th><th scope="col" className="px-3 py-2 text-right">Có</th>
                <th scope="col" className="px-3 py-2 text-right">Số dư</th></tr></thead>
              <tbody>
                {l.rows.length === 0 && <tr><td colSpan={7} className="px-3 py-6 text-center text-ink-muted">Không có phát sinh trong kỳ.</td></tr>}
                {l.rows.map((r, i) => (
                  <tr key={`${r.entryId}-${i}`} className="border-t border-line">
                    <td className="px-3 py-1.5 whitespace-nowrap">{fmtDate(r.entryDate)}</td>
                    <td className="px-3 py-1.5"><Link to={`/gl/journal/${r.entryId}`} className="text-primary hover:underline">{r.entryNo}</Link>
                      {r.sourceNo && <p className="text-xs text-ink-muted">{r.sourceNo}</p>}</td>
                    <td className="px-3 py-1.5"><p>{r.description}</p>{(r.partnerName || r.projectCode) && <p className="text-xs text-ink-muted">{[r.partnerName, r.projectCode].filter(Boolean).join(' · ')}</p>}</td>
                    <td className="px-3 py-1.5 text-xs">{r.contraAccounts}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{n(r.debit)}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{n(r.credit)}</td>
                    <td className="px-3 py-1.5 text-right tabular-nums">{fmtNumber(Math.abs(r.balance))} {r.balance > 0 ? 'Nợ' : r.balance < 0 ? 'Có' : ''}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </>
  );
}

export default function GlReportsPage() {
  const { sp, from, to, set } = useRange();
  const tab = sp.get('tab') ?? 'trial';
  const account = sp.get('account');
  return (
    <>
      <PageHeader title="Sổ cái & bảng cân đối phát sinh" subtitle="Số liệu lấy từ sổ nhật ký chung (TT99/2025). Đơn vị: đồng." />
      <Card>
        <div className="border-b border-line px-4 pt-2">
          <Tabs idPrefix="glr" value={tab} onChange={k => set({ tab: k })}
            items={[{ key: 'trial', label: 'Bảng cân đối số phát sinh' }, { key: 'ledger', label: 'Sổ cái tài khoản' }]} />
        </div>
        <CardBody>
          <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:w-1/2"><RangeInputs from={from} to={to} onChange={p => set(p)} /></div>
          {from > to && <Alert tone="danger" className="mb-3">Đến ngày phải sau từ ngày.</Alert>}
          <div role="tabpanel" id={`glr-panel-${tab}`} aria-labelledby={`glr-${tab}`}>
            {tab === 'ledger'
              ? <AccountLedger from={from} to={to} accountCode={account} onAccount={code => set({ account: code })} />
              : <TrialBalance from={from} to={to} onOpen={code => set({ tab: 'ledger', account: code })} />}
          </div>
        </CardBody>
      </Card>
    </>
  );
}
