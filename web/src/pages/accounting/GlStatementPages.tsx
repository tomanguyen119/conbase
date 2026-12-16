import { useEffect, useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { CheckCircle2, Download, Printer, Save, XCircle } from 'lucide-react';
import { Alert, Button, Card, CardBody, ErrorState, Field, Input, PageLoader, Select, Tabs, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { cx } from '../../design-system/cx';
import { vnToday } from '../../modules/accounting/labels';
import { periodPresets, statementAmount, statementCsv, statementFileName, statementForms, type StatementForm } from '../../modules/accounting/statements';
import { saveCsv } from '../../modules/finance/bankBook';
import { glApi } from '../../services/accountingApi';
import { HttpError } from '../../services/http';
import type { GlStatement } from '../../types/accounting';
import { fmtDate, fmtDateTime, fmtNumber, parseNumber } from '../../utils/format';

/** Form and period from the address, shared by the screen and the print page. */
function useStatementParams() {
  const [sp, setSp] = useSearchParams();
  const t = vnToday();
  const form = (statementForms.some(x => x.key === sp.get('form')) ? sp.get('form') : 'b01') as StatementForm;
  const asOf = sp.get('asOf') || t;
  const from = sp.get('from') || `${t.slice(0, 4)}-01-01`;
  const to = sp.get('to') || t;
  const set = (patch: Record<string, string>) => setSp(s => { for (const [k, v] of Object.entries(patch)) s.set(k, v); return s; }, { replace: true });
  return { form, asOf, from, to, set, query: `form=${form}&asOf=${asOf}&from=${from}&to=${to}` };
}

function useStatement(form: StatementForm, asOf: string, from: string, to: string) {
  const valid = form === 'b01' ? !!asOf : !!from && !!to && from <= to;
  return useQuery({
    queryKey: ['gl-statement', form, form === 'b01' ? asOf : from, form === 'b01' ? '' : to], enabled: valid, placeholderData: keepPreviousData,
    queryFn: () => (form === 'b01' ? glApi.balanceSheet(asOf) : form === 'b02' ? glApi.incomeStatement(from, to) : glApi.cashFlow(from, to)),
  });
}

function StatementTable({ s, print }: { s: GlStatement; print?: boolean }) {
  return (
    <table className={cx('w-full text-sm', print ? 'border-collapse text-[12px]' : 'min-w-[760px]')}>
      <caption className="sr-only">{s.title} ({s.form})</caption>
      <thead className={print ? '' : 'bg-slate-50 text-left text-xs text-ink-muted'}>
        <tr className={print ? '[&>th]:border [&>th]:border-black [&>th]:px-2 [&>th]:py-1' : ''}>
          <th scope="col" className="px-3 py-2 text-left">Chỉ tiêu</th>
          <th scope="col" className="w-16 px-3 py-2 text-center">Mã số</th>
          <th scope="col" className="w-40 px-3 py-2 text-right">{s.currentLabel}</th>
          <th scope="col" className="w-40 px-3 py-2 text-right">{s.previousLabel}</th>
          {!print && <th scope="col" className="px-3 py-2 text-left">Tài khoản / cách lấy số</th>}
        </tr>
      </thead>
      <tbody>
        {s.lines.map(l => (
          <tr key={l.code} className={cx(print ? '[&>*]:border [&>*]:border-black [&>*]:px-2 [&>*]:py-0.5' : 'border-t border-line', l.bold && 'font-semibold')}>
            <th scope="row" className={cx('px-3 py-1 text-left', l.bold ? 'font-semibold' : 'font-normal')} style={{ paddingLeft: `${0.75 + l.level * 1}rem` }}>{l.name}</th>
            <td className="px-3 py-1 text-center">{/^[IV]+$/.test(l.code) ? '' : l.code}</td>
            <td className="px-3 py-1 text-right tabular-nums">{statementAmount(l.current)}</td>
            <td className="px-3 py-1 text-right tabular-nums">{statementAmount(l.previous)}</td>
            {!print && <td className="px-3 py-1 text-xs text-ink-muted">{l.source}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function Checks({ s }: { s: GlStatement }) {
  return (
    <div className="space-y-2">
      {s.checks.length > 0 && (
        <ul className="space-y-1 text-sm" aria-label="Kiểm tra số liệu">
          {s.checks.map(c => (
            <li key={c.label} className="flex items-start gap-2">
              {c.ok ? <CheckCircle2 aria-hidden className="mt-0.5 h-4 w-4 shrink-0 text-success" /> : <XCircle aria-hidden className="mt-0.5 h-4 w-4 shrink-0 text-danger" />}
              <span><span className="sr-only">{c.ok ? 'Đạt: ' : 'Không đạt: '}</span>{c.label} – {c.detail}</span>
            </li>
          ))}
        </ul>
      )}
      {s.warnings.map((w, i) => <Alert key={i} tone="warning">{w}</Alert>)}
    </div>
  );
}

/** Long-term part of short-term lines at the statement date (presentation only – no journal entry). */
function Reclass({ asOf }: { asOf: string }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['gl-reclass', asOf], queryFn: () => glApi.reclass(asOf), enabled: !!asOf });
  const [edits, setEdits] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  useEffect(() => {
    if (q.data) setEdits(Object.fromEntries(q.data.lines.map(l => [l.lineCode, l.amount ? String(l.amount) : ''])));
  }, [q.data]);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const rows = v.lines.filter(l => l.shortTermBalance > 0 || l.amount > 0);
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      const lines = v.lines.map(l => ({ lineCode: l.lineCode, amount: parseNumber(edits[l.lineCode] ?? '') ?? 0, note: l.note }))
        .filter(l => l.amount > 0);
      const saved = await glApi.saveReclass({ asOf, lines });
      qc.setQueryData(['gl-reclass', asOf], saved);
      await qc.invalidateQueries({ queryKey: ['gl-statement'] });
      toast.success('Đã lưu phân loại dài hạn.');
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <details className="mt-4 rounded-md border border-line" open={v.lines.some(l => l.amount > 0)}>
      <summary className="cursor-pointer px-4 py-2 text-sm font-semibold">Phân loại dài hạn tại ngày {fmtDate(asOf)}</summary>
      <div className="border-t border-line p-4">
        <p className="mb-3 text-sm text-ink-muted">Sổ cái không biết thời hạn của khoản phải thu, phải trả, vay: số dư được xếp vào chỉ tiêu ngắn hạn. Nhập phần còn thời hạn trên 12 tháng
          (hoặc trên một chu kỳ kinh doanh) để B01 chuyển sang chỉ tiêu dài hạn tương ứng. Chỉ thay đổi cách trình bày, không tạo bút toán.</p>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        {rows.length === 0 ? <p className="text-sm text-ink-muted">Không có chỉ tiêu ngắn hạn nào có số dư để phân loại.</p> : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[640px] text-sm">
              <caption className="sr-only">Phân loại dài hạn</caption>
              <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Chỉ tiêu ngắn hạn</th>
                <th scope="col" className="px-3 py-2 text-right">Số dư trước phân loại</th><th scope="col" className="w-48 px-3 py-2 text-right">Phần dài hạn</th>
                <th scope="col" className="px-3 py-2">Chuyển sang</th></tr></thead>
              <tbody>
                {rows.map(l => (
                  <tr key={l.lineCode} className="border-t border-line">
                    <th scope="row" className="px-3 py-1 text-left font-normal">[{l.lineCode}] {l.name}</th>
                    <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(l.shortTermBalance)}</td>
                    <td className="px-3 py-1 text-right">
                      {v.canManage
                        ? <Input inputMode="numeric" className="text-right" aria-label={`Phần dài hạn của chỉ tiêu ${l.lineCode}`} value={edits[l.lineCode] ?? ''}
                            onChange={e => setEdits(x => ({ ...x, [l.lineCode]: e.target.value }))} />
                        : <span className="tabular-nums">{fmtNumber(l.amount)}</span>}
                    </td>
                    <td className="px-3 py-1 text-ink-muted">[{l.longTermCode}] {l.longTermName}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <div className="mt-3 flex flex-wrap items-center gap-3">
          {v.canManage && rows.length > 0 && <Button icon={<Save className="h-4 w-4" />} loading={busy} onClick={save}>Lưu phân loại</Button>}
          {v.updatedAt && <span className="text-xs text-ink-muted">Cập nhật {fmtDateTime(v.updatedAt)}{v.updatedByName ? ` – ${v.updatedByName}` : ''}</span>}
        </div>
      </div>
    </details>
  );
}

export default function GlStatementsPage() {
  const { form, asOf, from, to, set, query } = useStatementParams();
  const q = useStatement(form, asOf, from, to);
  const s = q.data;
  const year = Number((form === 'b01' ? asOf : to).slice(0, 4)) || Number(vnToday().slice(0, 4));
  return (
    <>
      <PageHeader title="Báo cáo tài chính" subtitle="Lập từ sổ cái theo bố cục mẫu B01, B02, B03-DN. Kế toán trưởng đối chiếu với Thông tư 99/2025/TT-BTC trước khi ký, nộp."
        actions={s && <div className="flex gap-2">
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => saveCsv(statementCsv(s), statementFileName(s))}>Tải CSV</Button>
          <Link to={`/print/gl/statements?${query}`} target="_blank" rel="noopener"
            className="inline-flex items-center gap-2 rounded-md border border-line bg-surface px-3 py-2 text-sm font-medium hover:bg-slate-50">
            <Printer aria-hidden className="h-4 w-4" />In<span className="sr-only"> (mở tab mới)</span></Link>
        </div>} />
      <Card>
        <div className="border-b border-line px-4 pt-2">
          <Tabs idPrefix="fs" value={form} onChange={k => set({ form: k })} items={statementForms.map(x => ({ key: x.key, label: `${x.short} · ${x.label}` }))} />
        </div>
        <CardBody>
          <div className="mb-4 grid gap-3 sm:grid-cols-3 lg:w-3/4">
            {form === 'b01'
              ? <Field label="Tại ngày"><Input type="date" value={asOf} onChange={e => e.target.value && set({ asOf: e.target.value })} /></Field>
              : <>
                  <Field label="Kỳ báo cáo">
                    <Select value={periodPresets(year).find(p => p.from === from && p.to === to)?.key ?? ''}
                      onChange={e => { const p = periodPresets(year).find(x => x.key === e.target.value); if (p) set({ from: p.from, to: p.to }); }}>
                      <option value="">Tùy chọn…</option>{periodPresets(year).map(p => <option key={p.key} value={p.key}>{p.label}</option>)}
                    </Select>
                  </Field>
                  <Field label="Từ ngày"><Input type="date" value={from} max={to} onChange={e => e.target.value && set({ from: e.target.value })} /></Field>
                  <Field label="Đến ngày"><Input type="date" value={to} min={from} onChange={e => e.target.value && set({ to: e.target.value })} /></Field>
                </>}
          </div>
          {form !== 'b01' && from > to && <Alert tone="danger" className="mb-3">Đến ngày phải sau từ ngày.</Alert>}
          <div role="tabpanel" id={`fs-panel-${form}`} aria-labelledby={`fs-${form}`}>
            {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : s && (
              <>
                <div className="mb-3"><Checks s={s} /></div>
                <div className="overflow-x-auto"><StatementTable s={s} /></div>
                <p className="mt-3 text-xs text-ink-muted">Đơn vị: đồng. Số trong ngoặc là số âm. {s.basis}</p>
                {form === 'b01' && <Reclass asOf={asOf} />}
              </>
            )}
          </div>
        </CardBody>
      </Card>
    </>
  );
}

function PrintShell({ children }: { children: ReactNode }) {
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[210mm] p-[10mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden"><Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button></div>
        {children}
      </div>
    </div>
  );
}

export function GlStatementPrintPage() {
  const { form, asOf, from, to } = useStatementParams();
  const q = useStatement(form, asOf, from, to);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const s = q.data;
  const failed = s.checks.filter(c => !c.ok);
  return (
    <PrintShell>
      <div className="flex justify-between gap-6">
        <div><p className="font-semibold uppercase">{s.companyName}</p>{s.address && <p>{s.address}</p>}{s.taxCode && <p>Mã số thuế: {s.taxCode}</p>}</div>
        <div className="text-center"><p className="font-semibold">Mẫu số {s.form}</p><p className="text-xs italic">(Theo bố cục mẫu BCTC doanh nghiệp – đối chiếu TT99/2025/TT-BTC)</p></div>
      </div>
      <div className="mt-6 text-center">
        <h1 className="text-lg font-bold uppercase">{s.title}</h1>
        <p>{s.from ? `Từ ngày ${fmtDate(s.from)} đến ngày ${fmtDate(s.to)}` : `Tại ngày ${fmtDate(s.to)}`}</p>
        <p className="text-xs italic">Đơn vị tính: đồng Việt Nam</p>
      </div>
      {failed.length > 0 && <p className="mt-3 border border-black p-2 font-semibold print:hidden">Số liệu chưa khớp: {failed.map(c => c.label).join('; ')}. Kiểm tra trước khi ký.</p>}
      <div className="mt-4"><StatementTable s={s} print /></div>
      <div className="mt-8 grid grid-cols-3 text-center">
        <div><p className="font-semibold">Người lập biểu</p><p className="text-xs italic">(Ký, họ tên)</p></div>
        <div><p className="font-semibold">Kế toán trưởng</p><p className="text-xs italic">(Ký, họ tên)</p></div>
        <div><p className="italic">Lập, ngày …… tháng …… năm ……</p><p className="font-semibold">Người đại diện theo pháp luật</p><p className="text-xs italic">(Ký, họ tên, đóng dấu)</p></div>
      </div>
    </PrintShell>
  );
}
