import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { customFieldsApi, statusLabelsApi } from '../../services/customFieldsApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { applyStatusLabels, dataTypeLabel, defaultStatusLabel, fieldCodeError, statusDocTypeLabel, toDefinitionInput } from '../../modules/customFields/model';
import type { CustomFieldDataType, CustomFieldDefinition } from '../../types/customFields';

const empty = { entityType: 'PROJECT', fieldCode: '', label: '', dataType: 'TEXT' as CustomFieldDataType, isRequired: false, lookupTypeCode: '', maxLength: '', sortOrder: '0' };

function DefinitionsCard() {
  const qc = useQueryClient();
  const entities = useQuery({ queryKey: ['custom-fields', 'entities'], queryFn: customFieldsApi.entityTypes });
  const lookups = useQuery({ queryKey: ['custom-fields', 'lookups'], queryFn: customFieldsApi.lookupTypes });
  const defs = useQuery({ queryKey: ['custom-fields', 'definitions'], queryFn: () => customFieldsApi.definitions() });
  const [form, setForm] = useState(empty);
  const [busy, setBusy] = useState(false);
  const set = (k: keyof typeof empty, v: string | boolean) => setForm(f => ({ ...f, [k]: v }));
  const codeError = form.fieldCode ? fieldCodeError(form.fieldCode) : null;
  const reload = () => qc.invalidateQueries({ queryKey: ['custom-fields', 'definitions'] });

  const create = async () => {
    setBusy(true);
    try { await customFieldsApi.create(toDefinitionInput(form)); toast.success('Đã thêm trường.'); setForm({ ...empty, entityType: form.entityType }); await reload(); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  const update = async (d: CustomFieldDefinition, patch: Partial<{ isRequired: boolean; isActive: boolean }>) => {
    try {
      await customFieldsApi.update(d.id, { label: d.label, isRequired: patch.isRequired ?? d.isRequired, maxLength: d.maxLength, sortOrder: d.sortOrder, isActive: patch.isActive ?? d.isActive });
      await reload();
    } catch (e) { toast.error(e); }
  };
  const remove = async (d: CustomFieldDefinition) => {
    try { await customFieldsApi.remove(d.id); toast.success('Đã xóa trường.'); await reload(); } catch (e) { toast.error(e); }
  };
  const entityName = (code: string) => entities.data?.find(e => e.code === code)?.name ?? code;

  return (
    <Card>
      <CardHeader title="Trường tùy biến" subtitle="Thêm trường thông tin cho dự án, hợp đồng, đối tác, đơn mua hàng, nghiệm thu. Giá trị lưu đúng kiểu; trường bắt buộc chỉ kiểm khi lưu sau thời điểm bật; trường đã có giá trị chỉ ngừng dùng, không xóa." />
      <div className="space-y-4 p-4 sm:p-5">
        <div className="grid gap-3 sm:grid-cols-4">
          <Field label="Loại chứng từ">
            <Select value={form.entityType} onChange={e => set('entityType', e.target.value)}>
              {(entities.data ?? []).map(e => <option key={e.code} value={e.code}>{e.name}</option>)}
            </Select>
          </Field>
          <Field label="Mã trường" error={codeError ?? undefined}><Input value={form.fieldCode} onChange={e => set('fieldCode', e.target.value)} placeholder="SO_GIAY_PHEP" /></Field>
          <Field label="Tên hiển thị"><Input value={form.label} onChange={e => set('label', e.target.value)} /></Field>
          <Field label="Kiểu dữ liệu">
            <Select value={form.dataType} onChange={e => set('dataType', e.target.value)}>
              {(Object.keys(dataTypeLabel) as CustomFieldDataType[]).map(t => <option key={t} value={t}>{dataTypeLabel[t]}</option>)}
            </Select>
          </Field>
          {form.dataType === 'LOOKUP' && (
            <Field label="Danh mục">
              <Select value={form.lookupTypeCode} onChange={e => set('lookupTypeCode', e.target.value)}>
                <option value="">— Chọn —</option>
                {(lookups.data ?? []).map(l => <option key={l.id} value={l.typeCode}>{l.typeName}</option>)}
              </Select>
            </Field>
          )}
          {form.dataType === 'TEXT' && <Field label="Độ dài tối đa"><Input type="number" min={1} max={1000} value={form.maxLength} onChange={e => set('maxLength', e.target.value)} /></Field>}
          <Field label="Thứ tự"><Input type="number" value={form.sortOrder} onChange={e => set('sortOrder', e.target.value)} /></Field>
          <div className="flex items-end"><Checkbox label="Bắt buộc" checked={form.isRequired} onChange={v => set('isRequired', v)} /></div>
        </div>
        <Button loading={busy} disabled={!form.fieldCode || !!codeError || !form.label.trim()} onClick={create}>Thêm trường</Button>
        {defs.isLoading ? <PageLoader /> : defs.error ? <ErrorState error={defs.error} onRetry={() => defs.refetch()} /> : defs.data!.length === 0
          ? <EmptyState title="Chưa có trường tùy biến" />
          : (
            <ul className="divide-y divide-line rounded-lg border border-line">
              {defs.data!.map(d => (
                <li key={d.id} className="flex flex-wrap items-center gap-2 px-3 py-2 text-sm">
                  <Badge tone="neutral">{entityName(d.entityType)}</Badge>
                  <span className="font-medium text-ink">{d.label}</span>
                  <span className="text-ink-muted">{d.fieldCode} · {dataTypeLabel[d.dataType]}{d.lookupTypeCode ? ` (${d.lookupTypeCode})` : ''}</span>
                  {d.isRequired && <Badge tone="warning">Bắt buộc</Badge>}
                  {!d.isActive && <Badge tone="neutral">Ngừng dùng</Badge>}
                  <span className="text-ink-muted">{d.valueCount} giá trị</span>
                  <span className="ml-auto flex gap-2">
                    <Button size="sm" variant="ghost" onClick={() => update(d, { isRequired: !d.isRequired })}>{d.isRequired ? 'Bỏ bắt buộc' : 'Bắt buộc'}</Button>
                    <Button size="sm" variant="ghost" onClick={() => update(d, { isActive: !d.isActive })}>{d.isActive ? 'Ngừng dùng' : 'Dùng lại'}</Button>
                    {d.valueCount === 0 && <Button size="sm" variant="danger" onClick={() => remove(d)}>Xóa</Button>}
                  </span>
                </li>
              ))}
            </ul>
          )}
      </div>
    </Card>
  );
}

function StatusLabelsCard() {
  const qc = useQueryClient();
  const catalog = useQuery({ queryKey: ['status-labels', 'catalog'], queryFn: statusLabelsApi.catalog });
  const [docType, setDocType] = useState('PROJECT');
  const [drafts, setDrafts] = useState<Record<string, string>>({});
  const save = async (code: string) => {
    try {
      const labels = await statusLabelsApi.set(docType, code, drafts[code]?.trim() || null);
      applyStatusLabels(labels);
      toast.success('Đã lưu nhãn hiển thị.');
      await qc.invalidateQueries({ queryKey: ['status-labels'] });
    } catch (e) { toast.error(e); }
  };
  if (catalog.isLoading) return <PageLoader />;
  if (catalog.error) return <ErrorState error={catalog.error} onRetry={() => catalog.refetch()} />;
  const own = (code: string) => catalog.data!.labels.find(l => l.docType === docType && l.code === code)?.label ?? '';
  return (
    <Card>
      <CardHeader title="Nhãn trạng thái" subtitle="Chỉ đổi chữ hiển thị của trạng thái cho doanh nghiệp; mã trạng thái và quy tắc nghiệp vụ không đổi. Để trống = dùng nhãn mặc định." />
      <div className="space-y-3 p-4 sm:p-5">
        <Field label="Loại chứng từ" className="max-w-xs">
          <Select value={docType} onChange={e => { setDocType(e.target.value); setDrafts({}); }}>
            {Object.keys(catalog.data!.codes).map(k => <option key={k} value={k}>{statusDocTypeLabel[k] ?? k}</option>)}
          </Select>
        </Field>
        <ul className="divide-y divide-line rounded-lg border border-line">
          {(catalog.data!.codes[docType] ?? []).map(code => (
            <li key={code} className="flex flex-wrap items-center gap-2 px-3 py-2 text-sm">
              <span className="w-44 text-ink-muted">{code}</span>
              <span className="w-40">{defaultStatusLabel(docType, code)}</span>
              <Input className="max-w-xs" aria-label={`Nhãn ${code}`} placeholder="Nhãn riêng" value={drafts[code] ?? own(code)} onChange={e => setDrafts(d => ({ ...d, [code]: e.target.value }))} />
              <Button size="sm" variant="secondary" onClick={() => save(code)}>Lưu</Button>
            </li>
          ))}
        </ul>
      </div>
    </Card>
  );
}

/** Đợt 7 – trường tùy biến (core.customfield.manage) và nhãn trạng thái theo doanh nghiệp (core.config.manage). */
export default function CustomFieldsPage() {
  const canFields = useCan(P.core.customFieldManage);
  const canLabels = useCan(P.core.configManage);
  return (
    <>
      <PageHeader title="Trường tùy biến & nhãn trạng thái" subtitle="Cấu hình theo doanh nghiệp; mọi thay đổi được ghi nhật ký hệ thống." />
      <div className="space-y-4 sm:space-y-6">
        {canFields && <DefinitionsCard />}
        {canLabels && <StatusLabelsCard />}
      </div>
    </>
  );
}
