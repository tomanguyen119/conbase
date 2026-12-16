import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Download, Save, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, ErrorState, Field, Input, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { cx } from '../../design-system/cx';
import { vnToday } from '../../modules/accounting/labels';
import { fmtFx, fxCsv, fxTotals, ratesInUse } from '../../modules/accounting/fx';
import { saveCsv } from '../../modules/finance/bankBook';
import { glApi } from '../../services/accountingApi';
import { HttpError } from '../../services/http';
import type { GlFxView, GlRateDto } from '../../types/accounting';
import { fmtDate, fmtDateTime, fmtNumber, parseNumber } from '../../utils/format';

/** Exchange rates (V057): entered by the accountant, used to convert foreign-currency documents and to revalue balances at period end. */
export default function GlFxPage() {
  const [sp, setSp] = useSearchParams();
  const asOf = sp.get('asOf') || vnToday();
  const currency = sp.get('currency') || '';
  const set = (k: string, v: string) => setSp(s => { if (v) s.set(k, v); else s.delete(k); return s; }, { replace: true });
  const q = useQuery({ queryKey: ['gl-fx', asOf, currency], queryFn: () => glApi.fx(asOf, currency), placeholderData: keepPreviousData });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const foreign = v.currencies.filter(c => !c.isBase);
  return (
    <>
      <PageHeader title="Tỷ giá & số dư ngoại tệ"
        subtitle={`Chứng từ ngoại tệ được quy đổi ${v.baseCurrency} theo tỷ giá gần nhất không quá ${v.maxRateAgeDays} ngày trước ngày chứng từ; cuối kỳ, kết chuyển đánh giá lại số dư tiền, công nợ, vay có gốc ngoại tệ theo tỷ giá ngày kết chuyển.`}
        actions={<Button variant="secondary" icon={<Download className="h-4 w-4" />} disabled={v.balances.length === 0}
          onClick={() => saveCsv(fxCsv(v), `so-du-ngoai-te-${asOf}.csv`)}>Tải CSV</Button>} />
      <div className="space-y-4">
        <Card>
          <CardBody>
            <div className="grid gap-3 sm:grid-cols-3 lg:w-2/3">
              <Field label="Tại ngày"><Input type="date" value={asOf} onChange={e => e.target.value && set('asOf', e.target.value)} /></Field>
              <Field label="Loại tiền">
                <Select value={currency} onChange={e => set('currency', e.target.value)}>
                  <option value="">Tất cả</option>
                  {foreign.map(c => <option key={c.id} value={c.code}>{c.code} – {c.name}</option>)}
                </Select>
              </Field>
            </div>
          </CardBody>
        </Card>
        <RatesInUse v={v} />
        {v.canManage && <RateForm v={v} />}
        <Balances v={v} />
        <RateList v={v} />
      </div>
    </>
  );
}

function RatesInUse({ v }: { v: GlFxView }) {
  const used = ratesInUse(v.rates, v.asOf, v.maxRateAgeDays);
  const missing = [...new Set(v.balances.filter(b => b.rate == null).map(b => b.currencyCode))];
  return (
    <Card>
      <CardBody>
        <h2 className="mb-2 text-sm font-semibold">Tỷ giá dùng tại ngày {fmtDate(v.asOf)}</h2>
        {used.length === 0 ? <p className="text-sm text-ink-muted">Chưa nhập tỷ giá nào.</p> : (
          <ul className="flex flex-wrap gap-3 text-sm">
            {used.map(u => (
              <li key={u.currencyCode} className="rounded-md border border-line px-3 py-2">
                <span className="font-semibold">{u.currencyCode}</span>{' '}
                {u.rate ? <span className="tabular-nums">{fmtFx(u.rate.rate)} {v.baseCurrency}</span> : '—'}
                <span className="block text-xs text-ink-muted">{u.rate ? `ngày ${fmtDate(u.rate.rateDate)}` : 'chưa có tỷ giá đến ngày này'}</span>
                {u.stale && <Badge tone="warning" className="mt-1">Quá {v.maxRateAgeDays} ngày – không dùng được</Badge>}
              </li>
            ))}
          </ul>
        )}
        {missing.length > 0 && (
          <Alert tone="warning" className="mt-3">Chưa có tỷ giá dùng được cho {missing.join(', ')}: chứng từ bằng loại tiền này chờ định khoản (lỗi “Thiếu tỷ giá”) và kết chuyển cuối kỳ
            bị chặn cho đến khi nhập tỷ giá.</Alert>
        )}
      </CardBody>
    </Card>
  );
}

function RateForm({ v }: { v: GlFxView }) {
  const qc = useQueryClient();
  const foreign = v.currencies.filter(c => !c.isBase);
  const [code, setCode] = useState(foreign.find(c => c.code === 'USD')?.code ?? foreign[0]?.code ?? '');
  const [date, setDate] = useState(vnToday());
  const [rate, setRate] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const save = async () => {
    const r = parseNumber(rate);
    if (!code || !date || r == null || r <= 0) { setErr('Chọn loại tiền, ngày và nhập tỷ giá dương.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await glApi.saveRate({ currencyCode: code, rateDate: date, rate: r, note: note.trim() || null });
      await qc.invalidateQueries({ queryKey: ['gl-fx'] });
      setRate(''); setNote('');
      toast.success(`Đã lưu tỷ giá ${code} ngày ${fmtDate(date)}.`);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardBody>
        <h2 className="mb-1 text-sm font-semibold">Nhập tỷ giá</h2>
        <p className="mb-3 text-sm text-ink-muted">Số {v.baseCurrency} cho 1 đơn vị ngoại tệ (thường là tỷ giá mua chuyển khoản của ngân hàng giao dịch). Nhập lại cùng ngày sẽ thay tỷ giá cũ.
          Đổi tỷ giá không sửa bút toán đã ghi; chứng từ đang chờ tỷ giá được định khoản ở lần chạy sau.</p>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          <Field label="Loại tiền" required>
            <Select value={code} onChange={e => setCode(e.target.value)}>
              {foreign.map(c => <option key={c.id} value={c.code}>{c.code} – {c.name}</option>)}
            </Select>
          </Field>
          <Field label="Ngày áp dụng" required><Input type="date" value={date} max={vnToday()} onChange={e => setDate(e.target.value)} /></Field>
          <Field label="Tỷ giá" required hint="Dấu phẩy cho phần thập phân, ví dụ 25.380,50">
            <Input inputMode="decimal" className="text-right" value={rate} onChange={e => setRate(e.target.value)} />
          </Field>
          <Field label="Ghi chú" className="lg:col-span-2"><Input value={note} maxLength={300} onChange={e => setNote(e.target.value)} /></Field>
        </div>
        <Button className="mt-3" icon={<Save className="h-4 w-4" />} loading={busy} onClick={save}>Lưu tỷ giá</Button>
      </CardBody>
    </Card>
  );
}

function Balances({ v }: { v: GlFxView }) {
  const t = fxTotals(v.balances);
  return (
    <Card>
      <CardBody>
        <h2 className="mb-1 text-sm font-semibold">Số dư có gốc ngoại tệ trên sổ cái tại ngày {fmtDate(v.asOf)}</h2>
        <p className="mb-3 text-sm text-ink-muted">Giá trị ghi sổ so với nguyên tệ × tỷ giá ngày này: đây là bút toán “Đánh giá lại số dư ngoại tệ” mà{' '}
          <Link className="text-primary underline" to="/gl/closing">kết chuyển cuối kỳ</Link> sẽ ghi (lãi vào 515, lỗ vào 635). Số dư nguyên tệ bằng 0 nhưng còn giá trị là chênh lệch đã thực hiện.</p>
        {v.balances.length === 0 ? <p className="text-sm text-ink-muted">Không có số dư ngoại tệ.</p> : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[900px] text-sm">
              <caption className="sr-only">Số dư ngoại tệ và chênh lệch đánh giá lại</caption>
              <thead className="bg-slate-50 text-left text-xs text-ink-muted">
                <tr>
                  <th scope="col" className="px-3 py-2">Tài khoản</th><th scope="col" className="px-3 py-2">Đối tượng / tài khoản tiền</th>
                  <th scope="col" className="px-3 py-2">Loại tiền</th><th scope="col" className="px-3 py-2 text-right">Nguyên tệ</th>
                  <th scope="col" className="px-3 py-2 text-right">Giá trị ghi sổ</th><th scope="col" className="px-3 py-2 text-right">Tỷ giá</th>
                  <th scope="col" className="px-3 py-2 text-right">Theo tỷ giá</th><th scope="col" className="px-3 py-2 text-right">Chênh lệch</th>
                </tr>
              </thead>
              <tbody>
                {v.balances.map((b, i) => (
                  <tr key={i} className="border-t border-line">
                    <th scope="row" className="px-3 py-1 text-left font-normal">{b.accountCode}</th>
                    <td className="px-3 py-1">{b.partnerName ?? b.bankAccountCode ?? '—'}</td>
                    <td className="px-3 py-1">{b.currencyCode}</td>
                    <td className="px-3 py-1 text-right tabular-nums">{fmtFx(b.fxBalance)}</td>
                    <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(b.vndBalance)}</td>
                    <td className="px-3 py-1 text-right tabular-nums">{b.rate == null ? <Badge tone="warning">Thiếu tỷ giá</Badge> : fmtFx(b.rate)}</td>
                    <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(b.revalued)}</td>
                    <td className={cx('px-3 py-1 text-right tabular-nums', (b.difference ?? 0) < 0 && 'text-danger')}>{fmtNumber(b.difference)}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr className="border-t-2 border-line font-semibold">
                  <th scope="row" colSpan={7} className="px-3 py-2 text-right">Chênh lệch thuần ({t.difference >= 0 ? 'lãi' : 'lỗ'})</th>
                  <td className={cx('px-3 py-2 text-right tabular-nums', t.difference < 0 && 'text-danger')}>{fmtNumber(t.difference)}</td>
                </tr>
              </tfoot>
            </table>
          </div>
        )}
      </CardBody>
    </Card>
  );
}

function RateList({ v }: { v: GlFxView }) {
  const qc = useQueryClient();
  const [del, setDel] = useState<GlRateDto | null>(null);
  return (
    <Card>
      <CardBody>
        <h2 className="mb-2 text-sm font-semibold">Bảng tỷ giá đã nhập</h2>
        {v.rates.length === 0 ? <p className="text-sm text-ink-muted">Chưa có tỷ giá.</p> : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[640px] text-sm">
              <caption className="sr-only">Bảng tỷ giá</caption>
              <thead className="bg-slate-50 text-left text-xs text-ink-muted">
                <tr><th scope="col" className="px-3 py-2">Ngày</th><th scope="col" className="px-3 py-2">Loại tiền</th><th scope="col" className="px-3 py-2 text-right">Tỷ giá</th>
                  <th scope="col" className="px-3 py-2">Ghi chú</th><th scope="col" className="px-3 py-2">Cập nhật</th>{v.canManage && <th scope="col" className="px-3 py-2"><span className="sr-only">Thao tác</span></th>}</tr>
              </thead>
              <tbody>
                {v.rates.map(r => (
                  <tr key={r.id} className="border-t border-line">
                    <th scope="row" className="px-3 py-1 text-left font-normal">{fmtDate(r.rateDate)}</th>
                    <td className="px-3 py-1">{r.currencyCode}</td>
                    <td className="px-3 py-1 text-right tabular-nums">{fmtFx(r.rate)}</td>
                    <td className="px-3 py-1 text-ink-muted">{r.note}</td>
                    <td className="px-3 py-1 text-xs text-ink-muted">{fmtDateTime(r.updatedAt)}{r.updatedByName ? ` – ${r.updatedByName}` : ''}</td>
                    {v.canManage && <td className="px-3 py-1 text-right">
                      <Button variant="ghost" size="sm" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDel(r)}
                        aria-label={`Xóa tỷ giá ${r.currencyCode} ngày ${fmtDate(r.rateDate)}`}>Xóa</Button>
                    </td>}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </CardBody>
      <ConfirmDialog open={!!del} onClose={() => setDel(null)} tone="danger" confirmLabel="Xóa tỷ giá" title="Xóa tỷ giá"
        message={del ? `Xóa tỷ giá ${del.currencyCode} ngày ${fmtDate(del.rateDate)} (${fmtFx(del.rate)})? Bút toán đã ghi theo tỷ giá này không thay đổi.` : ''}
        onConfirm={async () => { await glApi.deleteRate(del!.id); await qc.invalidateQueries({ queryKey: ['gl-fx'] }); toast.success('Đã xóa tỷ giá.'); }} />
    </Card>
  );
}
