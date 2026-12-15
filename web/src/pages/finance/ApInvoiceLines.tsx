import { useLayoutEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link2, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Field, IconButton, Input, Modal, Select } from '../../design-system';
import { Money } from '../../modules/finance/shared';
import { useFinAction } from '../../modules/finance/hooks';
import { apInvoiceApi } from '../../services/financeApi';
import type { ApInvoiceDetail, ApInvoiceLineDto, ApInvoiceMatchInput, PoLineForInvoice } from '../../types/finance';
import { fmtNumber, parseNumber } from '../../utils/format';
import { blankLine, fmtQty, lineTotals, newKey, numText, roundDong, type LineDraft } from '../../modules/finance/invoiceLines';

/*
 * Supplier invoice lines are typed exactly as printed on the invoice: the supplier's own description, unit and grouping, discount lines as negative
 * amounts. They are optional. Matching a line to purchase-order lines (quantity in the ORDER's unit) is a separate step on the invoice page.
 */

/** Line editor inside the invoice form. Amount follows quantity × price until the user types it (rounded invoices, grouped lines, discounts). */
export function InvoiceLinesEditor({ lines, setLines, subtotal, vat, onUseTotals }: {
  lines: LineDraft[]; setLines: (f: (ls: LineDraft[]) => LineDraft[]) => void; subtotal: number | null; vat: number | null; onUseTotals: (amount: number, vat: number) => void;
}) {
  const upd = (key: string, patch: Partial<LineDraft>) => setLines(ls => ls.map(l => {
    if (l.key !== key) return l;
    const next = { ...l, ...patch };
    if (('quantity' in patch || 'unitPrice' in patch)) {
      const q = parseNumber(next.quantity), p = parseNumber(next.unitPrice);
      if (q != null && p != null) next.amount = numText(roundDong(q * p));
    }
    return next;
  }));
  const t = lineTotals(lines);
  const off = lines.length > 0 && (subtotal == null || Math.abs(t.amount - subtotal) > 1 || Math.abs(t.vat - (vat ?? 0)) > Math.max(1, lines.length));
  return (
    <section aria-labelledby="inv-lines-h" className="mt-5">
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <div><h3 id="inv-lines-h" className="text-sm font-semibold">Dòng hàng trên hóa đơn ({lines.length})</h3>
          <p className="text-xs text-ink-muted">Không bắt buộc. Ghi đúng như in trên hóa đơn (tên, đơn vị tính của nhà cung cấp); chiết khấu ghi số âm.</p></div>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, blankLine(ls.at(-1)?.vatRate ?? '10')])}>Thêm dòng</Button>
      </div>
      {lines.length > 0 && <ol className="space-y-2">{lines.map((l, n) => (
        <li key={l.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
          <Field label={`Hàng hóa, dịch vụ dòng ${n + 1}`} className="sm:col-span-12 lg:col-span-4"><Input value={l.description} maxLength={500} onChange={e => upd(l.key, { description: e.target.value })} /></Field>
          <Field label="ĐVT" className="sm:col-span-2 lg:col-span-1"><Input value={l.uom} maxLength={30} onChange={e => upd(l.key, { uom: e.target.value })} /></Field>
          <Field label="Số lượng" className="sm:col-span-2 lg:col-span-1"><Input inputMode="decimal" value={l.quantity} onChange={e => upd(l.key, { quantity: e.target.value })} /></Field>
          <Field label="Đơn giá" className="sm:col-span-3 lg:col-span-2"><Input inputMode="decimal" value={l.unitPrice} onChange={e => upd(l.key, { unitPrice: e.target.value })} /></Field>
          <Field label="Thành tiền" className="sm:col-span-3 lg:col-span-2"><Input inputMode="decimal" value={l.amount} onChange={e => upd(l.key, { amount: e.target.value })} /></Field>
          <Field label="VAT %" className="sm:col-span-1"><Input inputMode="decimal" value={l.vatRate} onChange={e => upd(l.key, { vatRate: e.target.value })} /></Field>
          <div className="flex items-end justify-between gap-2 sm:col-span-1">
            {l.matches.length > 0 && <Badge tone="info" className="sm:hidden">Đã ghép {l.matches.length}</Badge>}
            <IconButton label={`Xóa dòng ${n + 1}`} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton>
          </div>
        </li>))}</ol>}
      {lines.length > 0 && (
        <div className={`mt-3 flex flex-wrap items-center justify-between gap-2 rounded-lg p-3 text-sm ${off ? 'bg-warning-soft' : 'bg-canvas'}`} role="status">
          <span>Cộng các dòng: tiền hàng <strong className="tabular-nums">{fmtNumber(t.amount)}</strong> · VAT <strong className="tabular-nums">{fmtNumber(t.vat)}</strong>
            {off && <> – khác tiền hàng / VAT của hóa đơn</>}</span>
          {off && <Button size="sm" variant="secondary" onClick={() => onUseTotals(t.amount, t.vat)}>Lấy tổng các dòng</Button>}
        </div>
      )}
    </section>
  );
}

/** Lines of a recorded invoice with their matching to order lines. */
export function InvoiceLinesCard({ invoice, canMatch }: { invoice: ApInvoiceDetail; canMatch: boolean }) {
  const [line, setLine] = useState<ApInvoiceLineDto | null>(null);
  const matchable = canMatch && invoice.poId != null && invoice.status !== 'CANCELLED';
  const matched = invoice.lines.reduce((s, l) => s + l.matchedAmount, 0);
  if (invoice.lines.length === 0) {
    return (
      <Card className="mt-4"><CardHeader title="Dòng hàng trên hóa đơn" /><CardBody>
        <p className="text-sm text-ink-muted">Hóa đơn chỉ ghi tổng tiền.{invoice.status === 'DRAFT' && canMatch ? ' Bấm “Sửa” để nhập các dòng như trên hóa đơn nếu cần đối chiếu theo mặt hàng.' : ''}</p>
      </CardBody></Card>
    );
  }
  return (
    <Card className="mt-4">
      <CardHeader title="Dòng hàng trên hóa đơn"
        subtitle={invoice.poId ? `Đã ghép ${fmtNumber(matched)} / ${fmtNumber(invoice.subtotalAmount)} tiền hàng với dòng đơn hàng ${invoice.poNo}` : 'Hóa đơn không theo đơn mua hàng'} />
      <ul aria-label="Dòng hàng trên hóa đơn" className="divide-y divide-line border-t border-line">{invoice.lines.map(l => (
        <li key={l.id} className="grid gap-2 px-4 py-3 text-sm md:grid-cols-12 md:items-start">
          <div className="min-w-0 md:col-span-5">
            <p className="font-medium"><span className="tabular-nums text-ink-muted">{l.lineNo}.</span> {l.description}</p>
            <p className="text-xs text-ink-muted tabular-nums">
              {l.quantity != null ? `${fmtQty(l.quantity)} ${l.uomText ?? ''}` : 'Không ghi số lượng'}{l.unitPrice != null ? ` × ${fmtNumber(l.unitPrice)}` : ''}
              {' · '}VAT {fmtNumber(l.vatAmount)}{l.vatRate != null ? ` (${fmtQty(l.vatRate)}%)` : ''}</p>
          </div>
          <p className={`tabular-nums md:col-span-2 md:text-right ${l.amount < 0 ? 'text-danger' : ''}`}><span className="sr-only">Thành tiền </span>{fmtNumber(l.amount)}</p>
          <div className="min-w-0 md:col-span-4">{l.amount < 0 ? <span className="text-xs text-ink-muted">Chiết khấu – không ghép</span>
            : l.matches.length === 0 ? <span className="text-xs text-ink-muted">Chưa ghép</span>
            : <ul className="space-y-0.5">{l.matches.map(m => <li key={m.id} className="text-xs">
                <span className="font-medium">#{m.poLineNo} {m.materialName}</span> · {fmtQty(m.quantity)} {m.uomCode} · <Money v={m.amount} /></li>)}
                {l.matchedAmount < l.amount && <li className="text-xs text-ink-muted">Chưa ghép {fmtNumber(l.amount - l.matchedAmount)}</li>}</ul>}</div>
          {matchable && <div className="md:col-span-1 md:text-right">{l.amount > 0 &&
            <Button size="sm" variant="secondary" icon={<Link2 className="h-4 w-4" />} onClick={() => setLine(l)} aria-label={`Ghép dòng ${l.lineNo} với đơn hàng`}>Ghép</Button>}</div>}
        </li>))}</ul>
      {matchable && <MatchDialog invoice={invoice} line={line} onClose={() => setLine(null)} />}
    </Card>
  );
}

interface MatchDraft { key: string; poLineId: string; quantity: string; amount: string }

/** Spreads one invoice line over order lines: quantity in the order line's unit, part of the line amount. */
export function MatchDialog({ invoice, line, onClose }: { invoice: ApInvoiceDetail; line: ApInvoiceLineDto | null; onClose: () => void }) {
  const open = line != null;
  const pl = useQuery({
    queryKey: ['ap-invoice-po-lines', invoice.poId, invoice.id], enabled: open && invoice.poId != null,
    queryFn: () => apInvoiceApi.poLines(invoice.poId!, invoice.id),
  });
  const [rows, setRows] = useState<MatchDraft[]>([]);
  const a = useFinAction(onClose);
  useLayoutEffect(() => {
    if (!line) return;
    a.setErr(undefined);
    setRows(line.matches.length > 0
      ? line.matches.map(m => ({ key: newKey(), poLineId: String(m.poLineId), quantity: numText(m.quantity), amount: numText(m.amount) }))
      : [{ key: newKey(), poLineId: '', quantity: '', amount: '' }]);
  }, [line]); // eslint-disable-line react-hooks/exhaustive-deps
  if (!line) return null;
  const poLines = pl.data ?? [];
  const byId = new Map(poLines.map(p => [p.id, p]));
  // what the OTHER lines of this invoice already took from each order line
  const otherLines = new Map<number, number>();
  for (const l of invoice.lines) if (l.id !== line.id) for (const m of l.matches) otherLines.set(m.poLineId, (otherLines.get(m.poLineId) ?? 0) + m.quantity);
  const available = (p: PoLineForInvoice, exceptKey: string) =>
    p.quantity - p.matchedElsewhere - (otherLines.get(p.id) ?? 0) - rows.filter(r => r.key !== exceptKey && Number(r.poLineId) === p.id).reduce((s, r) => s + (parseNumber(r.quantity) ?? 0), 0);
  const used = rows.reduce((s, r) => s + (parseNumber(r.amount) ?? 0), 0);
  const upd = (key: string, patch: Partial<MatchDraft>) => setRows(rs => rs.map(r => r.key === key ? { ...r, ...patch } : r));
  const choose = (r: MatchDraft, id: string) => {
    const p = byId.get(Number(id));
    const patch: Partial<MatchDraft> = { poLineId: id };
    if (p && !r.amount) {
      const rest = line.amount - rows.filter(x => x.key !== r.key).reduce((s, x) => s + (parseNumber(x.amount) ?? 0), 0);
      if (rest > 0) patch.amount = numText(rest);
      const sameUnit = line.uomText && line.uomText.trim().toLowerCase() === p.uomCode.toLowerCase();
      if (sameUnit && line.quantity != null && rows.length === 1) patch.quantity = numText(line.quantity);
    }
    upd(r.key, patch);
  };
  const save = () => {
    const matches: ApInvoiceMatchInput[] = [];
    for (const [n, r] of rows.entries()) {
      if (!r.poLineId && !r.quantity && !r.amount) continue;
      const q = parseNumber(r.quantity), m = parseNumber(r.amount);
      if (!r.poLineId) return a.setErr(`Dòng ghép ${n + 1}: chọn dòng đơn hàng.`);
      if (q == null || q <= 0 || m == null || m <= 0) return a.setErr(`Dòng ghép ${n + 1}: số lượng và số tiền phải > 0.`);
      matches.push({ poLineId: Number(r.poLineId), quantity: q, amount: m });
    }
    if (matches.reduce((s, x) => s + x.amount, 0) > line.amount) return a.setErr(`Số tiền ghép vượt thành tiền của dòng (${fmtNumber(line.amount)}).`);
    void a.run(() => apInvoiceApi.matches(invoice.id, { rowVersion: invoice.rowVersion, lines: [{ lineId: line.id, matches }] }), 'Đã lưu ghép dòng đơn hàng.');
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={`Ghép dòng ${line.lineNo} với đơn hàng ${invoice.poNo ?? ''}`}
      description="Chỉ để đối chiếu theo mặt hàng: không thay đổi số tiền hóa đơn hay công nợ. Một dòng hóa đơn có thể ghép nhiều dòng đơn hàng và ngược lại."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="mb-3 rounded-lg bg-canvas p-3 text-sm">
        <p className="font-medium">{line.description}</p>
        <p className="text-ink-muted">{line.quantity != null ? `${fmtQty(line.quantity)} ${line.uomText ?? ''} · ` : ''}Thành tiền {fmtNumber(line.amount)} · Đang ghép {fmtNumber(used)}</p>
      </div>
      <Alert tone="info" className="mb-3">Số lượng nhập theo <strong>đơn vị tính của dòng đơn hàng</strong>. Hóa đơn ghi đơn vị khác thì quy đổi, ví dụ hóa đơn 2 tấn xi măng, đơn hàng tính bao 50 kg → nhập 40.</Alert>
      {pl.error && <Alert tone="danger" className="mb-3">Không tải được dòng đơn hàng.</Alert>}
      <ol className="space-y-2">{rows.map((r, n) => {
        const p = byId.get(Number(r.poLineId));
        const left = p ? available(p, r.key) : null;
        return (
          <li key={r.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
            <Field label={`Dòng đơn hàng ${n + 1}`} className="sm:col-span-6"
              hint={p ? `Đặt ${fmtQty(p.quantity)} · đã nhận ${fmtQty(p.netReceived)} · hóa đơn khác đã ghép ${fmtQty(p.matchedElsewhere)} ${p.uomCode}` : undefined}>
              <Select value={r.poLineId} onChange={e => choose(r, e.target.value)} disabled={pl.isLoading}>
                <option value="">— Chọn —</option>
                {poLines.map(x => <option key={x.id} value={x.id}>#{x.lineNo} {x.materialName} ({x.uomCode}, giá {fmtNumber(x.unitPrice)})</option>)}
              </Select></Field>
            <Field label={`Số lượng${p ? ` (${p.uomCode})` : ''}`} className="sm:col-span-2"
              hint={left != null ? `Còn ghép được ${fmtQty(Math.max(0, left))}` : undefined}
              error={left != null && (parseNumber(r.quantity) ?? 0) > left ? 'Vượt số lượng đặt' : undefined}>
              <Input inputMode="decimal" value={r.quantity} onChange={e => upd(r.key, { quantity: e.target.value })} /></Field>
            <Field label="Số tiền" className="sm:col-span-3"><Input inputMode="decimal" value={r.amount} onChange={e => upd(r.key, { amount: e.target.value })} /></Field>
            <div className="flex items-end sm:col-span-1"><IconButton label={`Bỏ dòng ghép ${n + 1}`} onClick={() => setRows(rs => rs.filter(x => x.key !== r.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
          </li>);
      })}</ol>
      <Button className="mt-2" size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />}
        onClick={() => setRows(rs => [...rs, { key: newKey(), poLineId: '', quantity: '', amount: '' }])}>Thêm dòng đơn hàng</Button>
    </Modal>
  );
}
