import { useLayoutEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Printer } from 'lucide-react';
import { Alert, Button, ErrorState, Field, Input, Modal, PageLoader, Textarea, toast } from '../../design-system';
import { liquidationParties } from '../../modules/finance/liquidation';
import { amountInWords } from '../../modules/finance/receiptVouchers';
import { settlementApi } from '../../services/financeApi';
import { HttpError } from '../../services/http';
import type { LiquidationDto } from '../../types/finance';
import { fmtDate, fmtMoney } from '../../utils/format';

/** Place, representatives of both parties and the agreed terms of the liquidation minutes (terms only while the settlement is a draft). */
export function LiquidationDialog({ settlementId, open, onClose }: { settlementId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['settlement', 'liquidation', settlementId], queryFn: () => settlementApi.liquidation(settlementId), enabled: open });
  const [f, setF] = useState({ place: '', ownerRepName: '', ownerRepTitle: '', partnerRepName: '', partnerRepTitle: '', note: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const d = q.data;
  useLayoutEffect(() => {
    if (open && d) setF({ place: d.place ?? '', ownerRepName: d.ownerRepName ?? '', ownerRepTitle: d.ownerRepTitle ?? '',
      partnerRepName: d.partnerRepName ?? d.partnerLegalRepresentative ?? '', partnerRepTitle: d.partnerRepTitle ?? '', note: d.note ?? '' });
    if (open) setErr(undefined);
  }, [open, d]);
  const termsLocked = !!d && d.settlementStatus !== 'DRAFT';
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      const n = (v: string) => v.trim() || null;
      const r = await settlementApi.saveLiquidation(settlementId, { place: n(f.place), ownerRepName: n(f.ownerRepName), ownerRepTitle: n(f.ownerRepTitle),
        partnerRepName: n(f.partnerRepName), partnerRepTitle: n(f.partnerRepTitle), note: termsLocked ? d!.note : n(f.note) });
      qc.setQueryData(['settlement', 'liquidation', settlementId], r);
      toast.success(`Đã lưu biên bản thanh lý ${r.liquidationNo ?? ''}.`);
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  const parties = d ? liquidationParties(d) : null;
  return (
    <Modal open={open} onClose={onClose} title="Biên bản thanh lý hợp đồng" description="Số liệu lấy từ quyết toán; bổ sung địa điểm và người đại diện ký của hai bên trước khi in."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} disabled={!d} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : d && parties && (
        <div className="space-y-4">
          {d.liquidationNo && <p className="text-sm text-ink-muted">Số biên bản: <span className="font-medium text-ink">{d.liquidationNo}</span></p>}
          <Field label="Địa điểm ký"><Input maxLength={255} value={f.place} onChange={e => setF({ ...f, place: e.target.value })} /></Field>
          <fieldset className="grid gap-3 sm:grid-cols-2"><legend className="mb-1 text-sm font-medium">{`Đại diện ${d.companyName} (${parties.companySide})`}</legend>
            <Field label="Họ tên"><Input maxLength={150} value={f.ownerRepName} onChange={e => setF({ ...f, ownerRepName: e.target.value })} /></Field>
            <Field label="Chức vụ"><Input maxLength={150} value={f.ownerRepTitle} onChange={e => setF({ ...f, ownerRepTitle: e.target.value })} /></Field>
          </fieldset>
          <fieldset className="grid gap-3 sm:grid-cols-2"><legend className="mb-1 text-sm font-medium">{`Đại diện ${d.partnerName} (${parties.partnerSide})`}</legend>
            <Field label="Họ tên"><Input maxLength={150} value={f.partnerRepName} onChange={e => setF({ ...f, partnerRepName: e.target.value })} /></Field>
            <Field label="Chức vụ"><Input maxLength={150} value={f.partnerRepTitle} onChange={e => setF({ ...f, partnerRepTitle: e.target.value })} /></Field>
          </fieldset>
          <Field label="Nội dung thỏa thuận khác" hint={termsLocked ? 'Quyết toán đã trình / đã duyệt – nội dung thỏa thuận không sửa được.' : 'In ở mục thỏa thuận của biên bản.'}>
            <Textarea maxLength={4000} rows={4} disabled={termsLocked} value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
        </div>)}
    </Modal>
  );
}

const Line = ({ label, value }: { label: string; value: string | null | undefined }) => <p>{label}: {value || '……………………………………'}</p>;

/** Printable "biên bản thanh lý hợp đồng". */
export function LiquidationPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['settlement', 'liquidation', id], queryFn: () => settlementApi.liquidation(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const d: LiquidationDto = q.data;
  const p = liquidationParties(d);
  const [y, m, day] = d.settlementDate.split('-');
  const td = 'border border-black px-2 py-1';
  const company = (
    <><p className="font-semibold uppercase">{d.companyName}</p><Line label="Địa chỉ" value={d.companyAddress} /><Line label="Mã số thuế" value={d.companyTaxCode} />
      <Line label="Đại diện" value={d.ownerRepName ? `Ông/Bà ${d.ownerRepName}${d.ownerRepTitle ? ` – ${d.ownerRepTitle}` : ''}` : null} /></>);
  const partner = (
    <><p className="font-semibold uppercase">{d.partnerName}</p><Line label="Địa chỉ" value={d.partnerAddress} /><Line label="Mã số thuế" value={d.partnerTaxCode} />
      <Line label="Đại diện" value={d.partnerRepName ? `Ông/Bà ${d.partnerRepName}${d.partnerRepTitle ? ` – ${d.partnerRepTitle}` : ''}` : null} /></>);
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[210mm] p-[12mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden"><Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button></div>
        <div className="text-center">
          <p className="font-semibold uppercase">Cộng hòa xã hội chủ nghĩa Việt Nam</p>
          <p className="font-semibold">Độc lập – Tự do – Hạnh phúc</p>
          <h1 className="mt-6 text-xl font-bold uppercase tracking-wide">Biên bản thanh lý hợp đồng</h1>
          <p>Số: <span className="font-semibold">{d.liquidationNo ?? '…………'}</span>{d.liquidationStatus !== 'APPROVED' && <span className="ml-2 italic">(dự thảo – quyết toán chưa được duyệt)</span>}</p>
          <p className="italic">Căn cứ Hợp đồng số {d.contractNo}{d.signedDate ? ` ký ngày ${fmtDate(d.signedDate)}` : ''} – {d.contractName}</p>
        </div>
        <p className="mt-4">Hôm nay, ngày {day} tháng {m} năm {y}{d.place ? `, tại ${d.place}` : ''}, chúng tôi gồm:</p>
        <div className="mt-2 space-y-3">
          <div><p className="font-semibold">BÊN A ({p.partyALabel}):</p>{d.companyIsPartyA ? company : partner}</div>
          <div><p className="font-semibold">BÊN B ({p.partyBLabel}):</p>{d.companyIsPartyA ? partner : company}</div>
        </div>
        <p className="mt-3">Hai bên thống nhất thanh lý hợp đồng số {d.contractNo} thuộc dự án {d.projectCode} – {d.projectName} với các nội dung sau:</p>
        <p className="mt-2 font-semibold">Điều 1. Giá trị hợp đồng và giá trị quyết toán</p>
        <table className="mt-1 w-full border-collapse">
          <thead><tr><th className={td}>STT</th><th className={td}>Nội dung</th><th className={td}>Giá trị (đồng)</th></tr></thead>
          <tbody>
            {[
              ['1', 'Giá trị hợp đồng ký kết', d.contractValue],
              ['2', 'Giá trị phát sinh đã được phê duyệt', d.variationValue],
              ['3', 'Giá trị quyết toán (theo khối lượng nghiệm thu)', d.acceptedValue],
              ['4', `Giá trị Bên A đã thanh toán cho Bên B`, d.paidValue],
              ['5', `Giá trị giữ lại bảo hành (${d.warrantyMonths} tháng)`, d.retentionValue],
              ['6', 'Giá trị còn phải thanh toán (6 = 3 − 4 − 5)', d.remaining],
            ].map(([no, label, v]) => (
              <tr key={no as string}><td className={`${td} text-center`}>{no}</td><td className={td}>{label}</td><td className={`${td} text-right`}>{fmtMoney(v as number)}</td></tr>))}
          </tbody>
        </table>
        <p className="mt-1 italic">Giá trị quyết toán bằng chữ: {amountInWords(d.acceptedValue)}</p>
        <p className="mt-3 font-semibold">Điều 2. Nghĩa vụ của các bên</p>
        <p>– Hai bên đã thực hiện xong các nghĩa vụ theo hợp đồng, trừ nghĩa vụ bảo hành của Bên B và việc hoàn trả giá trị giữ lại bảo hành của Bên A.</p>
        {d.retentionValue > 0 && <p>– Giá trị giữ lại bảo hành {fmtMoney(d.retentionValue)} đồng được hoàn trả{d.retentionDueDate ? ` vào ngày ${fmtDate(d.retentionDueDate)}` : ' khi hết thời hạn bảo hành'}{d.retentionDebtNo ? ` (công nợ ${d.retentionDebtNo})` : ''}.</p>}
        {d.remaining !== 0 && <p>– Giá trị còn phải thanh toán {fmtMoney(Math.abs(d.remaining))} đồng được {d.remaining > 0 ? 'Bên A thanh toán cho Bên B' : 'Bên B hoàn trả cho Bên A'} theo thỏa thuận.</p>}
        <p className="mt-3 font-semibold">Điều 3. Thỏa thuận khác</p>
        <p className="whitespace-pre-line">{d.note || 'Không có.'}</p>
        <p className="mt-3">Biên bản được lập thành 04 bản có giá trị pháp lý như nhau, mỗi bên giữ 02 bản. Hợp đồng số {d.contractNo} được thanh lý kể từ ngày ký biên bản này.</p>
        <div className="mt-10 grid grid-cols-2 gap-4 text-center">
          {[p.partyALabel, p.partyBLabel].map((t, i) => {
            const ours = (i === 0) === d.companyIsPartyA;
            return <div key={t}><p className="font-semibold uppercase">Đại diện bên {i === 0 ? 'A' : 'B'}</p><p className="italic">(Ký, ghi rõ họ tên, đóng dấu)</p><div className="h-24" />
              <p className="font-semibold">{ours ? d.ownerRepName : d.partnerRepName}</p><p>{ours ? d.ownerRepTitle : d.partnerRepTitle}</p></div>;
          })}
        </div>
      </div>
    </div>
  );
}
