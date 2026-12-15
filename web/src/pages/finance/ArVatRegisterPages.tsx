import { useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Download, FileSpreadsheet, Printer } from 'lucide-react';
import { Button, Card, EmptyState, ErrorState, Field, Input, PageLoader } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ProjectPicker } from '../../components/EntityPicker';
import { today } from '../../modules/purchasing/shared';
import { invoiceLabel, monthOf, REGISTER_GROUP_TITLE, registerCsv, registerNote } from '../../modules/finance/arInvoices';
import { saveCsv } from '../../modules/finance/bankBook';
import { arInvoiceApi } from '../../services/financeApi';
import type { ArVatRegister } from '../../types/finance';
import { fmtDate, fmtMoney } from '../../utils/format';

/** Period and project from the address (shared by the screen and the print page); the current month by default. */
function useRegisterParams() {
  const [sp, setSp] = useSearchParams();
  const m = monthOf(today());
  const from = sp.get('from') || m.from;
  const to = sp.get('to') || m.to;
  const projectId = sp.get('projectId') ? Number(sp.get('projectId')) : undefined;
  return { from, to, projectId, setSp };
}

const query = (from: string, to: string, projectId?: number) => ({
  queryKey: ['ar-invoices', 'vat-register', from, to, projectId], queryFn: () => arInvoiceApi.vatRegister({ from, to, ...(projectId ? { projectId } : {}) }),
  enabled: !!from && !!to && to >= from, placeholderData: keepPreviousData,
});

function RegisterTable({ r, print }: { r: ArVatRegister; print?: boolean }) {
  const td = print ? 'border border-black px-1.5 py-1' : 'px-3 py-2';
  const tdn = `${td} whitespace-nowrap text-right tabular-nums`;
  const head = print ? `${td} font-semibold` : 'px-3 py-2 text-left text-xs font-medium uppercase text-ink-muted';
  let stt = 0;
  return (
    <table className={print ? 'mt-3 w-full border-collapse text-[12px]' : 'w-full text-sm'}>
      <caption className="sr-only">Bảng kê hóa đơn bán ra từ {fmtDate(r.from)} đến {fmtDate(r.to)}</caption>
      <thead className={print ? '' : 'bg-surface-muted'}>
        <tr><th scope="col" className={head}>STT</th><th scope="col" className={head}>Ký hiệu – số hóa đơn</th><th scope="col" className={head}>Ngày</th>
          <th scope="col" className={head}>Tên người mua</th><th scope="col" className={head}>MST người mua</th>
          <th scope="col" className={`${head} text-right`}>Doanh thu chưa thuế</th><th scope="col" className={`${head} text-right`}>Thuế GTGT</th>
          <th scope="col" className={head}>Ghi chú</th></tr>
      </thead>
      {r.groups.map((g, gi) => (
        <tbody key={g.vatRateCode} className={print ? '' : 'divide-y divide-line border-t border-line'}>
          <tr><th scope="rowgroup" colSpan={8} className={`${td} text-left font-semibold`}>{gi + 1}. {REGISTER_GROUP_TITLE[g.vatRateCode] ?? g.vatRateCode}</th></tr>
          {g.rows.map(x => {
            stt += 1;
            return (
              <tr key={`${x.invoiceId}-${g.vatRateCode}`}>
                <td className={`${td} text-center`}>{stt}</td>
                <td className={td}>{print ? invoiceLabel(x.invoiceSeries, x.invoiceNo)
                  : <Link to={`/ar-invoices/${x.invoiceId}`} className="text-primary hover:underline">{invoiceLabel(x.invoiceSeries, x.invoiceNo)}</Link>}</td>
                <td className={`${td} whitespace-nowrap`}>{fmtDate(x.invoiceDate)}</td>
                <td className={td}>{x.partnerName}</td><td className={td}>{x.partnerTaxCode}</td>
                <td className={tdn}>{fmtMoney(x.amount)}</td><td className={tdn}>{fmtMoney(x.vatAmount)}</td>
                <td className={td}>{[registerNote(x), x.projectCode].filter(Boolean).join(' · ')}</td>
              </tr>
            );
          })}
          <tr className="font-semibold"><td className={td} colSpan={5}>Tổng nhóm {gi + 1}</td><td className={tdn}>{fmtMoney(g.amount)}</td>
            <td className={tdn}>{fmtMoney(g.vatAmount)}</td><td className={td} /></tr>
        </tbody>
      ))}
      <tfoot>
        <tr className="font-semibold"><td className={td} colSpan={5}>Tổng doanh thu hàng hóa, dịch vụ bán ra</td><td className={tdn}>{fmtMoney(r.amount)}</td>
          <td className={tdn}>{fmtMoney(r.vatAmount)}</td><td className={td} /></tr>
      </tfoot>
    </table>
  );
}

/** Output VAT register of a period: posted sales invoices by VAT rate, adjustments signed, replaced and cancelled invoices left out. */
export default function ArVatRegisterPage() {
  const { from, to, projectId, setSp } = useRegisterParams();
  const [projectLabel, setProjectLabel] = useState<string | null>(null);
  const q = useQuery(query(from, to, projectId));
  const set = (p: Record<string, string | undefined>) =>
    setSp(Object.fromEntries(Object.entries({ from, to, projectId: projectId ? String(projectId) : undefined, ...p }).filter(([, v]) => v)) as Record<string, string>, { replace: true });
  const printUrl = `/print/ar-invoices/vat-register?from=${from}&to=${to}${projectId ? `&projectId=${projectId}` : ''}`;
  const r = q.data;
  return (
    <>
      <PageHeader title="Bảng kê thuế GTGT đầu ra"
        subtitle="Hóa đơn bán ra đã ghi sổ trong kỳ, theo thuế suất: hóa đơn điều chỉnh ghi theo số tăng / giảm; hóa đơn đã hủy hoặc đã bị thay thế không đưa vào. Dùng để đối chiếu khi lập tờ khai thuế GTGT."
        actions={<>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} disabled={!r} onClick={() => r && saveCsv(registerCsv(r), `bang-ke-gtgt-dau-ra-${r.from}-${r.to}.csv`)}>Tải CSV</Button>
          <Button variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(printUrl, '_blank', 'noopener')}>In bảng kê</Button>
        </>} />
      <Card className="mb-4">
        <div className="grid gap-3 p-4 sm:grid-cols-3">
          <Field label="Từ ngày"><Input type="date" value={from} onChange={e => set({ from: e.target.value })} /></Field>
          <Field label="Đến ngày" error={to < from ? 'Đến ngày phải sau từ ngày.' : undefined}><Input type="date" min={from} value={to} onChange={e => set({ to: e.target.value })} /></Field>
          <Field label="Dự án"><ProjectPicker value={projectId ?? null} valueLabel={projectLabel}
            onChange={(id, l) => { setProjectLabel(l); set({ projectId: id ? String(id) : undefined }); }} /></Field>
        </div>
      </Card>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : r && (
        <Card>
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line p-4 text-sm">
            <p>{r.invoices.toLocaleString('vi-VN')} hóa đơn · {fmtDate(r.from)} – {fmtDate(r.to)}</p>
            <p>Doanh thu chưa thuế <span className="font-semibold tabular-nums">{fmtMoney(r.amount)}</span> · Thuế GTGT <span className="font-semibold tabular-nums">{fmtMoney(r.vatAmount)}</span></p>
          </div>
          {r.groups.length === 0
            ? <EmptyState icon={<FileSpreadsheet className="h-6 w-6" />} title="Không có hóa đơn bán ra đã ghi sổ trong kỳ" />
            : <div className="overflow-x-auto"><RegisterTable r={r} /></div>}
        </Card>
      )}
    </>
  );
}

function PrintShell({ children }: { children: ReactNode }) {
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[297mm] p-[10mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden"><Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button></div>
        {children}
      </div>
    </div>
  );
}

export function ArVatRegisterPrintPage() {
  const { from, to, projectId } = useRegisterParams();
  const q = useQuery(query(from, to, projectId));
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const r = q.data;
  return (
    <PrintShell>
      <div className="flex justify-between gap-6">
        <div><p className="font-semibold uppercase">{r.companyName}</p>{r.companyAddress && <p>{r.companyAddress}</p>}{r.companyTaxCode && <p>MST: {r.companyTaxCode}</p>}</div>
        <div className="text-center"><p className="font-semibold">Theo mẫu 01-1/GTGT</p><p className="text-xs italic">(Bảng kê nội bộ để đối chiếu tờ khai thuế GTGT)</p></div>
      </div>
      <div className="mt-6 text-center">
        <h1 className="text-xl font-bold uppercase tracking-wide">Bảng kê hóa đơn, chứng từ hàng hóa, dịch vụ bán ra</h1>
        <p>Từ ngày {fmtDate(r.from)} đến ngày {fmtDate(r.to)}{projectId && r.groups[0]?.rows[0] ? ` · Dự án ${r.groups[0].rows[0].projectCode}` : ''}</p>
        <p className="text-xs italic">Đơn vị tính: đồng Việt Nam</p>
      </div>
      {r.groups.length === 0 ? <p className="mt-6 text-center">Không có hóa đơn bán ra đã ghi sổ trong kỳ.</p> : <RegisterTable r={r} print />}
      <div className="mt-8 grid grid-cols-2 text-center">
        <div><p className="font-semibold">Người lập</p><p className="text-xs italic">(Ký, họ tên)</p></div>
        <div><p className="italic">Ngày …… tháng …… năm ……</p><p className="font-semibold">Kế toán trưởng</p><p className="text-xs italic">(Ký, họ tên)</p></div>
      </div>
    </PrintShell>
  );
}
