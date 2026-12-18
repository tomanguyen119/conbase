import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Eye, FileDown, ImagePlus, Plus, RotateCcw, Save, Trash2 } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, IconButton, Input, Modal, Select, Skeleton, Tabs, Textarea, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { UserPicker } from '../../components/EntityPicker';
import { buildTile } from '../../components/watermarkTile';
import { HttpError } from '../../services/http';
import { watermarkApi } from '../../services/watermarkApi';
import { fmtDateTime } from '../../utils/format';
import type {
  WatermarkAsset, WatermarkCatalog, WatermarkPolicyInput, WatermarkPreviewResult, WatermarkRule, WatermarkSettingsView, WatermarkTemplate,
} from '../../types/watermark';
import {
  blockedVariables, capabilities, classificationLabels, draftOf, effectiveToggle, errorLocation, formatLabel, layerLabels, newRule, newTemplate,
  positionLabels, purposeLabels, ruleScope, sampleRender, scopeLabels, tenantRuleIndex, toggles, triParse, triValue,
} from './watermarkModel';

type Allow = { email: boolean; ip: boolean; session: boolean };
const allowOf = (d: WatermarkPolicyInput): Allow => ({ email: d.settings.allowUserEmail, ip: d.settings.allowIpAddress, session: d.settings.allowSessionId });

/** Cài đặt → Bảo mật → Watermark (sec.watermark.manage). Every save creates a new immutable policy version; files exported earlier keep theirs. */
export default function WatermarkSettingsPage() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['watermark', 'settings'], queryFn: watermarkApi.get });
  const [draft, setDraft] = useState<WatermarkPolicyInput | null>(null);
  const [tab, setTab] = useState('general');
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [dirty, setDirty] = useState(false);
  const loadedVersion = useRef<string | null>(null);

  useEffect(() => {
    if (!q.data) return;
    const key = `${q.data.policy.versionNo}:${q.data.rowVersion}`;
    if (loadedVersion.current === key) return;
    loadedVersion.current = key;
    setDraft(draftOf(q.data));
    setDirty(false);
  }, [q.data]);

  if (q.isError) return <><Header /><ErrorState error={q.error} onRetry={() => q.refetch()} /></>;
  if (!q.data || !draft) return <><Header /><Skeleton className="h-96" /></>;
  const view = q.data;

  const change = (fn: (d: WatermarkPolicyInput) => WatermarkPolicyInput) => { setDraft(d => (d ? fn(d) : d)); setDirty(true); };
  const applied = (v: WatermarkSettingsView, message: string) => {
    qc.setQueryData(['watermark', 'settings'], v);
    void qc.invalidateQueries({ queryKey: ['watermark', 'versions'] });
    void qc.invalidateQueries({ queryKey: ['watermark', 'ui'] });
    setErrors({});
    toast.success(message);
  };
  const save = async () => {
    setBusy(true); setErrors({});
    try {
      const v = await watermarkApi.save({ ...draft, rowVersion: view.rowVersion });
      applied(v, `Đã lưu phiên bản ${v.policy.versionNo}. Các file đã xuất trước đó giữ watermark cũ.`);
    } catch (x) {
      if (x instanceof HttpError) {
        const fe = x.fieldErrors;
        setErrors(Object.keys(fe).length ? fe : { '': x.message });
        if (x.error.code === 'CONCURRENCY_CONFLICT') toast.error('Chính sách vừa được người khác thay đổi. Hãy tải lại trang.');
      } else toast.error(x);
    } finally { setBusy(false); }
  };

  return (
    <>
      <Header />
      <div className="space-y-4">
        {!view.operatorEnabled && <Alert tone="warning">Watermark đang bị tắt cho toàn hệ thống bởi đơn vị vận hành ConBase (cấu hình máy chủ). Chính sách bên dưới vẫn được lưu nhưng chưa có hiệu lực.</Alert>}
        {view.isSystemDefault
          ? <Alert tone="info">Doanh nghiệp đang dùng mặc định của hệ thống: <b>watermark tắt</b>, file xuất giữ nguyên. Lưu lần đầu sẽ tạo phiên bản 1 cho doanh nghiệp.</Alert>
          : <p className="text-sm text-ink-muted">Phiên bản hiện tại <b>v{view.policy.versionNo}</b>{view.updatedAt && <> · cập nhật {fmtDateTime(view.updatedAt)}{view.updatedByName && <> bởi {view.updatedByName}</>}</>}</p>}
        <ErrorList errors={errors} />
        <Tabs idPrefix="wm" value={tab} onChange={setTab} label="Cấu hình watermark" items={[
          { key: 'general', label: 'Bật / tắt' },
          { key: 'designer', label: 'Mẫu & thiết kế', count: draft.templates.length || undefined },
          { key: 'rules', label: 'Phạm vi áp dụng', count: draft.rules.filter((_, i) => i !== tenantRuleIndex(draft.rules)).length || undefined },
          { key: 'screens', label: 'Giao diện & quyền riêng tư' },
          { key: 'logos', label: 'Logo' },
          { key: 'history', label: 'Lịch sử phiên bản' },
        ]} />
        <div role="tabpanel" id={`wm-panel-${tab}`} aria-labelledby={`wm-${tab}`}>
          {tab === 'general' ? <GeneralPanel draft={draft} view={view} change={change} />
            : tab === 'designer' ? <DesignerPanel draft={draft} view={view} change={change} errors={errors} />
            : tab === 'rules' ? <RulesPanel draft={draft} catalog={view.catalog} change={change} errors={errors} />
            : tab === 'screens' ? <ScreensPanel draft={draft} catalog={view.catalog} change={change} />
            : tab === 'logos' ? <LogosPanel />
            : <HistoryPanel view={view} dirty={dirty} onRestored={v => { loadedVersion.current = null; applied(v, `Đã khôi phục thành phiên bản mới v${v.policy.versionNo}.`); }} />}
        </div>
        {tab !== 'history' && tab !== 'logos' && (
          <div className="sticky bottom-[calc(4rem+env(safe-area-inset-bottom))] z-20 -mx-4 border-t border-line bg-surface/95 px-4 py-3 backdrop-blur sm:-mx-6 sm:px-6 lg:bottom-0 lg:mx-0 lg:rounded-lg lg:border">
            <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
              <label className="sr-only" htmlFor="wm-note">Ghi chú thay đổi</label>
              <Input id="wm-note" className="sm:flex-1" placeholder="Ghi chú thay đổi (không bắt buộc)" maxLength={500} value={draft.changeNote ?? ''}
                onChange={e => change(d => ({ ...d, changeNote: e.target.value || null }))} />
              <div className="flex gap-2">
                <Button variant="secondary" disabled={!dirty || busy} onClick={() => { setDraft(draftOf(view)); setDirty(false); setErrors({}); }}>Hủy thay đổi</Button>
                <Button icon={<Save className="h-4 w-4" aria-hidden />} loading={busy} disabled={!dirty} onClick={save}>Lưu phiên bản mới</Button>
              </div>
            </div>
          </div>
        )}
      </div>
    </>
  );
}

function Header() {
  return <PageHeader title="Watermark" subtitle="Cài đặt → Bảo mật → Watermark: đánh dấu màn hình và file xuất để truy vết nguồn phát tán tài liệu." />;
}

function ErrorList({ errors }: { errors: Record<string, string> }) {
  const list = Object.entries(errors);
  if (!list.length) return null;
  return (
    <Alert tone="danger">
      <p className="font-medium">Chưa lưu được:</p>
      <ul className="mt-1 list-disc pl-5">{list.map(([k, m]) => <li key={k}>{errorLocation(k) && <b>{errorLocation(k)}: </b>}{m}</li>)}</ul>
    </Alert>
  );
}

// ------------------------------------------------------------------ Bật / tắt (tenant-wide rule)
function GeneralPanel({ draft, view, change }: { draft: WatermarkPolicyInput; view: WatermarkSettingsView; change: (fn: (d: WatermarkPolicyInput) => WatermarkPolicyInput) => void }) {
  const idx = tenantRuleIndex(draft.rules);
  const rule = idx >= 0 ? draft.rules[idx] : newRule('TENANT');
  const setToggle = (key: (typeof toggles)[number]['key'], value: boolean | null) => change(d => {
    const i = tenantRuleIndex(d.rules);
    const rules = [...d.rules];
    if (i >= 0) rules[i] = { ...rules[i], [key]: value };
    else rules.unshift({ ...newRule('TENANT'), [key]: value, note: 'Chính sách chung của doanh nghiệp' });
    return { ...d, rules };
  });
  return (
    <Card>
      <CardHeader title="Chính sách chung của doanh nghiệp" subtitle="Áp dụng cho mọi người dùng, phân hệ và định dạng. Có thể ghi đè cho vai trò, người dùng, phân hệ, loại tài liệu hoặc mức bảo mật ở tab “Phạm vi áp dụng”." />
      <CardBody>
        <ul className="divide-y divide-line">
          {toggles.map(t => {
            const sys = effectiveToggle(null, view.systemDefaults.rules, t.key);
            const eff = effectiveToggle(rule[t.key], view.systemDefaults.rules, t.key);
            return (
              <li key={t.key} className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:justify-between">
                <div className="min-w-0">
                  <p className="font-medium text-ink">{t.label} <Badge tone={eff ? 'success' : 'neutral'}>{eff ? 'Đang bật' : 'Đang tắt'}</Badge></p>
                  <p className="text-sm text-ink-muted">{t.hint} Mặc định hệ thống: {sys ? 'bật' : 'tắt'}.</p>
                </div>
                <div className="sm:w-56">
                  <Select aria-label={t.label} value={triValue(rule[t.key])} onChange={e => setToggle(t.key, triParse(e.target.value))}>
                    <option value="">Theo mặc định hệ thống</option>
                    <option value="on">Bật</option>
                    <option value="off">Tắt</option>
                  </Select>
                </div>
              </li>
            );
          })}
        </ul>
        <Field label="Mẫu mặc định của doanh nghiệp" hint="Không chọn: dùng mẫu dựng sẵn theo mức bảo mật (Nội bộ / Mật / Tối mật); tài liệu Công khai không có watermark." className="mt-4">
          <Select value={rule.templateKey ?? ''} onChange={e => change(d => {
            const i = tenantRuleIndex(d.rules);
            const rules = [...d.rules];
            if (i >= 0) rules[i] = { ...rules[i], templateKey: e.target.value || null };
            else rules.unshift({ ...newRule('TENANT'), templateKey: e.target.value || null });
            return { ...d, rules };
          })}>
            <option value="">Mẫu dựng sẵn theo mức bảo mật</option>
            {draft.templates.map(t => <option key={t.templateKey} value={t.templateKey}>{t.templateName} ({t.templateKey})</option>)}
          </Select>
        </Field>
      </CardBody>
    </Card>
  );
}

// ------------------------------------------------------------------ Designer
function DesignerPanel({ draft, view, change, errors }: {
  draft: WatermarkPolicyInput; view: WatermarkSettingsView; change: (fn: (d: WatermarkPolicyInput) => WatermarkPolicyInput) => void; errors: Record<string, string>;
}) {
  const [sel, setSel] = useState(0);
  const i = Math.min(sel, draft.templates.length - 1);
  const t = i >= 0 ? draft.templates[i] : null;
  const allow = allowOf(draft);
  const cat = view.catalog;
  const set = (patch: Partial<WatermarkTemplate>) => change(d => ({ ...d, templates: d.templates.map((x, k) => (k === i ? { ...x, ...patch } : x)) }));
  const add = () => { change(d => ({ ...d, templates: [...d.templates, newTemplate(d.templates)] })); setSel(draft.templates.length); };
  const remove = () => {
    if (!t) return;
    change(d => ({
      ...d, templates: d.templates.filter((_, k) => k !== i),
      rules: d.rules.map(r => (r.templateKey === t.templateKey ? { ...r, templateKey: null } : r)),
      settings: d.settings.uiTemplateKey === t.templateKey ? { ...d.settings, uiTemplateKey: null } : d.settings,
    }));
    setSel(0);
  };
  const fe = (f: string) => errors[`templates[${i}].${f}`];
  const insert = (v: string) => t && set({ contentText: `${t.contentText}${t.contentText.endsWith(' ') || !t.contentText ? '' : ' – '}{${v}}` });

  return (
    <div className="grid gap-4 xl:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
      <Card>
        <CardHeader title="Mẫu watermark" subtitle={`Tối đa 20 mẫu. Mẫu được chọn bằng quy tắc ở tab “Phạm vi áp dụng”.`}
          actions={<Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={add} disabled={draft.templates.length >= 20}>Thêm mẫu</Button>} />
        <CardBody className="space-y-4">
          {!t ? <p className="text-sm text-ink-muted">Chưa có mẫu riêng – hệ thống dùng mẫu dựng sẵn theo mức bảo mật. Bấm “Thêm mẫu” để thiết kế.</p> : (
            <>
              <div className="flex flex-col gap-2 sm:flex-row sm:items-end">
                <Field label="Đang sửa mẫu" className="sm:flex-1">
                  <Select value={String(i)} onChange={e => setSel(Number(e.target.value))}>
                    {draft.templates.map((x, k) => <option key={k} value={k}>{x.templateName} ({x.templateKey})</option>)}
                  </Select>
                </Field>
                <Button variant="ghost" className="text-danger" icon={<Trash2 className="h-4 w-4" aria-hidden />} onClick={remove}>Xóa mẫu</Button>
              </div>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Mã mẫu" required error={fe('templateKey')} hint="Chữ in hoa, số, gạch dưới.">
                  <Input value={t.templateKey} maxLength={40} onChange={e => set({ templateKey: e.target.value.toUpperCase() })} />
                </Field>
                <Field label="Tên mẫu" required error={fe('templateName')}>
                  <Input value={t.templateName} maxLength={150} onChange={e => set({ templateName: e.target.value })} />
                </Field>
              </div>
              <Field label="Nội dung watermark" required error={fe('contentText') ?? warnVars(t.contentText, allow, cat.variables)}
                hint="Dùng biến trong ngoặc nhọn. Giá trị thật chỉ được điền ở máy chủ, theo tài khoản đang đăng nhập.">
                <Textarea rows={2} maxLength={500} value={t.contentText} onChange={e => set({ contentText: e.target.value.replace(/[\r\n\t]/g, ' ') })} />
              </Field>
              <div className="flex flex-wrap gap-1.5" aria-label="Chèn biến">
                {cat.variables.map(v => {
                  const off = blockedVariables(`{${v}}`, allow, cat.variables).length > 0;
                  return <button key={v} type="button" disabled={off} onClick={() => insert(v)} title={off ? 'Cần cho phép ở tab “Giao diện & quyền riêng tư”' : undefined}
                    className="min-h-[32px] rounded-md border border-line px-2 text-xs text-ink hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50">{`{${v}}`}</button>;
                })}
              </div>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Đầu trang (header)" error={fe('headerText') ?? warnVars(t.headerText, allow, cat.variables)}>
                  <Input value={t.headerText ?? ''} maxLength={300} onChange={e => set({ headerText: e.target.value || null })} />
                </Field>
                <Field label="Chân trang (footer)" error={fe('footerText') ?? warnVars(t.footerText, allow, cat.variables)}>
                  <Input value={t.footerText ?? ''} maxLength={300} onChange={e => set({ footerText: e.target.value || null })} />
                </Field>
                <Field label="Phông chữ" error={fe('fontFamily')}>
                  <Select value={t.fontFamily} onChange={e => set({ fontFamily: e.target.value })}>{cat.fonts.map(f => <option key={f}>{f}</option>)}</Select>
                </Field>
                <Field label="Cỡ chữ (pt)" error={fe('fontSize')} hint="6 – 144">
                  <Input type="number" inputMode="numeric" min={6} max={144} value={t.fontSize} onChange={e => set({ fontSize: Number(e.target.value) })} />
                </Field>
                <Field label="Màu chữ" error={fe('colorHex')}>
                  <div className="flex gap-2">
                    <input type="color" aria-label="Chọn màu" className="h-10 w-12 shrink-0 cursor-pointer rounded-lg border border-line bg-surface p-1" value={/^#[0-9a-fA-F]{6}$/.test(t.colorHex) ? t.colorHex : '#64748b'}
                      onChange={e => set({ colorHex: e.target.value.toUpperCase() })} />
                    <Input aria-label="Mã màu" value={t.colorHex} maxLength={7} onChange={e => set({ colorHex: e.target.value.toUpperCase() })} />
                  </div>
                </Field>
                <Field label={`Độ đậm (opacity): ${Math.round(t.opacity * 100)}%`} error={fe('opacity')} hint="Nên 10 – 25% để nội dung vẫn dễ đọc.">
                  <input type="range" min={0.02} max={1} step={0.01} value={t.opacity} className="h-10 w-full accent-[var(--color-primary,#2563eb)]" onChange={e => set({ opacity: Number(e.target.value) })} />
                </Field>
                <Field label={`Góc xoay: ${t.rotationDegrees}°`} error={fe('rotationDegrees')} hint="Âm = chữ đi lên sang phải.">
                  <input type="range" min={-90} max={90} step={1} value={t.rotationDegrees} className="h-10 w-full" onChange={e => set({ rotationDegrees: Number(e.target.value) })} />
                </Field>
                <Field label="Vị trí" error={fe('position')}>
                  <Select value={t.position} onChange={e => set({ position: e.target.value })}>{cat.positions.map(p => <option key={p} value={p}>{positionLabels[p] ?? p}</option>)}</Select>
                </Field>
                <Field label="Khoảng cách lặp ngang" error={fe('spacingX')} hint="40 – 2000 (pt), cho kiểu lặp/lưới.">
                  <Input type="number" inputMode="numeric" min={40} max={2000} value={t.spacingX} onChange={e => set({ spacingX: Number(e.target.value) })} />
                </Field>
                <Field label="Khoảng cách lặp dọc" hint="40 – 2000 (pt)">
                  <Input type="number" inputMode="numeric" min={40} max={2000} value={t.spacingY} onChange={e => set({ spacingY: Number(e.target.value) })} />
                </Field>
                <Field label="Kiểu hiển thị" error={fe('layer')}>
                  <Select value={t.layer} onChange={e => set({ layer: e.target.value })}>{cat.layers.map(l => <option key={l} value={l}>{layerLabels[l] ?? l}</option>)}</Select>
                </Field>
                <Field label="Logo" error={fe('logoAssetId')} hint="Tải logo ở tab “Logo”.">
                  <Select value={t.logoAssetId ?? ''} onChange={e => set({ logoAssetId: e.target.value ? Number(e.target.value) : null })}>
                    <option value="">Không dùng logo</option>
                    {view.assets.filter(a => !a.isArchived || a.id === t.logoAssetId).map(a => <option key={a.id} value={a.id}>{a.assetName}{a.isArchived ? ' (đã lưu trữ)' : ''}</option>)}
                  </Select>
                </Field>
              </div>
            </>
          )}
        </CardBody>
      </Card>
      <div className="space-y-4">
        {t && <LivePreview t={t} draft={draft} />}
        <ServerPreview draft={draft} catalog={cat} templateKey={t?.templateKey ?? null} />
        <Card>
          <CardHeader title="Khả năng theo định dạng" subtitle="Mỗi định dạng có cách đánh dấu riêng – không định dạng nào được giả định hỗ trợ mọi kiểu." />
          <CardBody>
            <dl className="space-y-2 text-sm">
              {capabilities.map(c => <div key={c.format}><dt className="inline font-medium text-ink">{c.format}: </dt><dd className="inline text-ink-muted">{c.text}</dd></div>)}
            </dl>
          </CardBody>
        </Card>
      </div>
    </div>
  );
}

function warnVars(text: string | null, allow: Allow, known: string[]): string | undefined {
  const bad = blockedVariables(text, allow, known);
  return bad.length ? `Biến chưa được phép hoặc không hỗ trợ: ${bad.map(v => `{${v}}`).join(', ')}` : undefined;
}

/** Instant client preview on a sample page (sample values; the same SVG tile as the screen overlay). */
function LivePreview({ t, draft }: { t: WatermarkTemplate; draft: WatermarkPolicyInput }) {
  const allow = allowOf(draft);
  const text = sampleRender(t.contentText, draft.settings.copyrightText, allow);
  const tile = buildTile({ ...t, text, fontSize: t.fontSize * 0.6, opacity: Math.min(t.opacity, 0.5) });
  const header = t.headerText ? sampleRender(t.headerText, draft.settings.copyrightText, allow) : '';
  const footer = t.footerText ? sampleRender(t.footerText, draft.settings.copyrightText, allow) : '';
  return (
    <Card>
      <CardHeader title="Xem trước nhanh" subtitle="Giá trị mẫu, cập nhật ngay khi chỉnh. Dùng “Xem trước bằng máy chủ” để xem file thật." />
      <CardBody>
        <div data-testid="wm-live-preview" role="img" aria-label={`Trang mẫu có watermark: ${text}`}
          className="relative mx-auto flex aspect-[1/1.414] w-full max-w-sm flex-col overflow-hidden rounded-md border border-line bg-white text-[10px] text-slate-600 shadow-sm">
          <div className="border-b border-slate-200 px-3 py-1.5 text-center font-medium">{header || '\u00a0'}</div>
          <div className="flex-1 space-y-1.5 p-3" aria-hidden>
            <div className="h-2 w-2/3 rounded bg-slate-200" />
            {Array.from({ length: 12 }, (_, k) => <div key={k} className="h-1.5 rounded bg-slate-100" style={{ width: `${60 + ((k * 37) % 40)}%` }} />)}
          </div>
          <div className="border-t border-slate-200 px-3 py-1.5 text-center">{footer || '\u00a0'}</div>
          {tile && <div aria-hidden className="pointer-events-none absolute inset-0" style={{
            backgroundImage: tile.image, backgroundRepeat: tile.repeat ? 'repeat' : 'no-repeat', backgroundPosition: tile.repeat ? '0 0' : previewPosition(t.position),
            backgroundSize: `${tile.width}px ${tile.height}px`,
          }} />}
        </div>
      </CardBody>
    </Card>
  );
}

const previewPosition = (p: string) => ({ TOP_LEFT: 'left 8px top 32px', TOP_RIGHT: 'right 8px top 32px', BOTTOM_LEFT: 'left 8px bottom 32px', BOTTOM_RIGHT: 'right 8px bottom 32px' }[p] ?? 'center');

function b64Blob(b64: string, type: string): string {
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let k = 0; k < bin.length; k++) bytes[k] = bin.charCodeAt(k);
  return URL.createObjectURL(new Blob([bytes], { type }));
}

/** Server preview: the draft resolved for the signed-in admin and drawn by the real PDF / image appliers. */
function ServerPreview({ draft, catalog, templateKey }: { draft: WatermarkPolicyInput; catalog: WatermarkCatalog; templateKey: string | null }) {
  const [scope, setScope] = useState({ format: 'PDF', classification: 'INTERNAL', purpose: 'EXPORT', module: 'REPORT' });
  const [res, setRes] = useState<WatermarkPreviewResult | null>(null);
  const [urls, setUrls] = useState<{ png?: string; pdf?: string }>({});
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  useEffect(() => () => { if (urls.png) URL.revokeObjectURL(urls.png); if (urls.pdf) URL.revokeObjectURL(urls.pdf); }, [urls]);
  const run = async () => {
    setBusy(true); setErr(undefined);
    try {
      const r = await watermarkApi.preview({ draft: { ...draft, rowVersion: null }, module: scope.module, documentType: null, format: scope.format,
        classification: scope.classification, purpose: scope.purpose, documentCode: null, templateKey });
      setRes(r);
      setUrls({ png: r.pngBase64 ? b64Blob(r.pngBase64, 'image/png') : undefined, pdf: r.pdfBase64 ? b64Blob(r.pdfBase64, 'application/pdf') : undefined });
    } catch (x) {
      setErr(x instanceof HttpError ? Object.values(x.fieldErrors)[0] ?? x.message : 'Không tạo được bản xem trước.');
    } finally { setBusy(false); }
  };
  const d = res?.decision;
  return (
    <Card>
      <CardHeader title="Xem trước bằng máy chủ" subtitle="Mẫu đang mở, bản nháp chưa lưu, tài khoản của bạn và bộ xử lý thật – như khi xuất file. Các công tắc bật/tắt vẫn được áp dụng." />
      <CardBody className="space-y-3">
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
          <Field label="Định dạng">
            <Select value={scope.format} onChange={e => setScope({ ...scope, format: e.target.value })}>{catalog.formats.map(f => <option key={f} value={f}>{formatLabel(f)}</option>)}</Select>
          </Field>
          <Field label="Mức bảo mật">
            <Select value={scope.classification} onChange={e => setScope({ ...scope, classification: e.target.value })}>{catalog.classifications.map(c => <option key={c} value={c}>{classificationLabels[c] ?? c}</option>)}</Select>
          </Field>
          <Field label="Mục đích">
            <Select value={scope.purpose} onChange={e => setScope({ ...scope, purpose: e.target.value })}>{catalog.purposes.map(p => <option key={p} value={p}>{purposeLabels[p] ?? p}</option>)}</Select>
          </Field>
          <Field label="Mã phân hệ">
            <Input value={scope.module} maxLength={60} onChange={e => setScope({ ...scope, module: e.target.value.toUpperCase() })} />
          </Field>
        </div>
        <Button variant="secondary" icon={<Eye className="h-4 w-4" aria-hidden />} loading={busy} onClick={run}>Xem trước bằng máy chủ</Button>
        {err && <Alert tone="danger">{err}</Alert>}
        {d && (
          <div className="space-y-3" data-testid="wm-server-preview">
            <p className="text-sm">
              {d.apply ? <Badge tone="success">Có watermark</Badge> : <Badge tone="neutral">Không có watermark</Badge>}
              {d.apply && <span className="ml-2 break-words text-ink">“{d.text}”</span>}
            </p>
            {[...d.notes, ...(res?.notes ?? [])].length > 0 && <ul className="list-disc pl-5 text-sm text-ink-muted">{[...new Set([...d.notes, ...(res?.notes ?? [])])].map(n => <li key={n}>{n}</li>)}</ul>}
            {urls.png && <img src={urls.png} alt={d.apply ? `Ảnh mẫu có watermark: ${d.text}` : 'Ảnh mẫu không có watermark'} className="w-full rounded-md border border-line" />}
            {urls.pdf && <a href={urls.pdf} download="xem-truoc-watermark.pdf" className="inline-flex min-h-[40px] items-center gap-2 text-sm font-medium text-primary underline-offset-2 hover:underline">
              <FileDown className="h-4 w-4" aria-hidden />Tải PDF mẫu đã đóng watermark</a>}
          </div>
        )}
      </CardBody>
    </Card>
  );
}

// ------------------------------------------------------------------ Rules
function RulesPanel({ draft, catalog, change, errors }: {
  draft: WatermarkPolicyInput; catalog: WatermarkCatalog; change: (fn: (d: WatermarkPolicyInput) => WatermarkPolicyInput) => void; errors: Record<string, string>;
}) {
  const [userLabels, setUserLabels] = useState<Record<string, string>>({});
  const tenantIdx = tenantRuleIndex(draft.rules);
  const roleName = (v: string) => catalog.roles.find(r => r.code === v)?.label ?? `#${v}`;
  const setRule = (i: number, patch: Partial<WatermarkRule>) => change(d => ({ ...d, rules: d.rules.map((r, k) => (k === i ? { ...r, ...patch } : r)) }));
  const move = (i: number, by: number) => change(d => {
    const rules = [...d.rules];
    const j = i + by;
    if (j < 0 || j >= rules.length) return d;
    [rules[i], rules[j]] = [rules[j], rules[i]];
    return { ...d, rules };
  });
  const indices = draft.rules.map((_, i) => i).filter(i => i !== tenantIdx);
  return (
    <div className="space-y-4">
      <Alert tone="info">
        Thứ tự ưu tiên: <b>Hệ thống → Doanh nghiệp → Vai trò → Người dùng → Phân hệ → Loại tài liệu → Mức bảo mật</b>. Quy tắc cụ thể hơn thắng;
        trong cùng phạm vi, quy tắc giới hạn định dạng/mục đích thắng quy tắc chung, rồi đến thứ tự trong danh sách. “Kế thừa” = giữ giá trị của cấp trên.
      </Alert>
      {indices.length === 0 && <p className="text-sm text-ink-muted">Chưa có quy tắc riêng. Tất cả dùng chính sách chung ở tab “Bật / tắt”.</p>}
      {indices.map((i, n) => {
        const r = draft.rules[i];
        const fe = (f: string) => errors[`rules[${i}].${f}`];
        return (
          <Card key={i} data-testid="wm-rule">
            <CardHeader title={`Quy tắc ${n + 1}`} subtitle={ruleScope(r, roleName)} actions={
              <div className="flex gap-1">
                <IconButton label="Lên trên" onClick={() => move(i, -1)} disabled={i === 0}><ArrowUp className="h-4 w-4" /></IconButton>
                <IconButton label="Xuống dưới" onClick={() => move(i, 1)} disabled={i === draft.rules.length - 1}><ArrowDown className="h-4 w-4" /></IconButton>
                <IconButton label="Xóa quy tắc" onClick={() => change(d => ({ ...d, rules: d.rules.filter((_, k) => k !== i) }))}><Trash2 className="h-4 w-4" /></IconButton>
              </div>} />
            <CardBody className="space-y-3">
              <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                <Field label="Phạm vi" error={fe('scopeType')}>
                  <Select value={r.scopeType} onChange={e => setRule(i, { scopeType: e.target.value, scopeValue: null })}>
                    {catalog.scopeTypes.map(s => <option key={s} value={s}>{scopeLabels[s] ?? s}</option>)}
                  </Select>
                </Field>
                <ScopeValue r={r} catalog={catalog} error={fe('scopeValue')} userLabel={r.scopeValue ? userLabels[r.scopeValue] : undefined}
                  onChange={(v, label) => { setRule(i, { scopeValue: v }); if (v && label) setUserLabels(u => ({ ...u, [v]: label })); }} />
                <Field label="Định dạng" error={fe('format')}>
                  <Select value={r.format ?? ''} onChange={e => setRule(i, { format: e.target.value || null })}>
                    <option value="">Mọi định dạng</option>{catalog.formats.map(f => <option key={f} value={f}>{formatLabel(f)}</option>)}
                  </Select>
                </Field>
                <Field label="Mục đích" error={fe('purpose')}>
                  <Select value={r.purpose ?? ''} onChange={e => setRule(i, { purpose: e.target.value || null })}>
                    <option value="">Mọi mục đích</option>{catalog.purposes.map(p => <option key={p} value={p}>{purposeLabels[p] ?? p}</option>)}
                  </Select>
                </Field>
              </div>
              <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {toggles.map(t => (
                  <Field key={t.key} label={t.label}>
                    <Select value={triValue(r[t.key])} onChange={e => setRule(i, { [t.key]: triParse(e.target.value) })}>
                      <option value="">Kế thừa</option><option value="on">Bật</option><option value="off">Tắt</option>
                    </Select>
                  </Field>
                ))}
              </div>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Mẫu watermark" error={fe('templateKey')}>
                  <Select value={r.templateKey ?? ''} onChange={e => setRule(i, { templateKey: e.target.value || null })}>
                    <option value="">Kế thừa</option>{draft.templates.map(t => <option key={t.templateKey} value={t.templateKey}>{t.templateName}</option>)}
                  </Select>
                </Field>
                <Field label="Ghi chú" error={fe('note')}>
                  <Input value={r.note ?? ''} maxLength={200} onChange={e => setRule(i, { note: e.target.value || null })} />
                </Field>
              </div>
            </CardBody>
          </Card>
        );
      })}
      <Button variant="secondary" icon={<Plus className="h-4 w-4" aria-hidden />} disabled={draft.rules.length >= 200}
        onClick={() => change(d => ({ ...d, rules: [...d.rules, newRule('ROLE')] }))}>Thêm quy tắc</Button>
    </div>
  );
}

function ScopeValue({ r, catalog, error, userLabel, onChange }: {
  r: WatermarkRule; catalog: WatermarkCatalog; error?: string; userLabel?: string; onChange: (v: string | null, label?: string | null) => void;
}) {
  switch (r.scopeType) {
    case 'TENANT': return <Field label="Giá trị"><Input value="Toàn doanh nghiệp" disabled /></Field>;
    case 'ROLE': return (
      <Field label="Vai trò" error={error}>
        <Select value={r.scopeValue ?? ''} onChange={e => onChange(e.target.value || null)}>
          <option value="">— Chọn vai trò —</option>{catalog.roles.map(o => <option key={o.code} value={o.code}>{o.label}</option>)}
        </Select>
      </Field>);
    case 'USER': return (
      <Field label="Người dùng" error={error}>
        <UserPicker value={r.scopeValue ? Number(r.scopeValue) : null} valueLabel={userLabel ?? (r.scopeValue ? `Người dùng #${r.scopeValue}` : null)}
          onChange={(id, label) => onChange(id ? String(id) : null, label)} />
      </Field>);
    case 'CLASSIFICATION': return (
      <Field label="Mức bảo mật" error={error}>
        <Select value={r.scopeValue ?? ''} onChange={e => onChange(e.target.value || null)}>
          <option value="">— Chọn —</option>{catalog.classifications.map(c => <option key={c} value={c}>{classificationLabels[c] ?? c}</option>)}
        </Select>
      </Field>);
    default: return (
      <Field label={r.scopeType === 'MODULE' ? 'Mã phân hệ' : 'Mã loại tài liệu'} error={error} hint="VD: REPORT, CONTRACT, TENDER, BIM">
        <Input value={r.scopeValue ?? ''} maxLength={60} onChange={e => onChange(e.target.value.toUpperCase() || null)} />
      </Field>);
  }
}

// ------------------------------------------------------------------ Screens & privacy
function ScreensPanel({ draft, catalog, change }: { draft: WatermarkPolicyInput; catalog: WatermarkCatalog; change: (fn: (d: WatermarkPolicyInput) => WatermarkPolicyInput) => void }) {
  const s = draft.settings;
  const set = (patch: Partial<typeof s>) => change(d => ({ ...d, settings: { ...d.settings, ...patch } }));
  const all = s.uiScreens.includes('ALL');
  const toggleScreen = (code: string, on: boolean) => set({ uiScreens: on ? [...s.uiScreens.filter(x => x !== code), code] : s.uiScreens.filter(x => x !== code) });
  return (
    <div className="grid gap-4 lg:grid-cols-2">
      <Card>
        <CardHeader title="Watermark trên giao diện" subtitle="Lớp chữ mờ không chặn thao tác, không đọc bởi trình đọc màn hình. Chỉ giúp nhận diện người xem – không ngăn được chụp màn hình." />
        <CardBody className="space-y-3">
          <Checkbox label="Tất cả màn hình" checked={all} onChange={v => set({ uiScreens: v ? ['ALL'] : [] })} />
          <fieldset disabled={all} className="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
            <legend className="sr-only">Nhóm màn hình</legend>
            {catalog.screens.filter(o => o.code !== 'ALL').map(o => (
              <Checkbox key={o.code} label={o.label} disabled={all} checked={all || s.uiScreens.includes(o.code)} onChange={v => toggleScreen(o.code, v)} />
            ))}
          </fieldset>
          <Field label="Mẫu dùng cho giao diện" hint="Không chọn: dùng mẫu theo quy tắc của bạn (mức Nội bộ).">
            <Select value={s.uiTemplateKey ?? ''} onChange={e => set({ uiTemplateKey: e.target.value || null })}>
              <option value="">Theo quy tắc</option>{draft.templates.map(t => <option key={t.templateKey} value={t.templateKey}>{t.templateName}</option>)}
            </Select>
          </Field>
          <p className="text-sm text-ink-muted">Cần bật “Watermark trên giao diện” ở tab “Bật / tắt” (hoặc trong quy tắc) và chọn ít nhất một màn hình.</p>
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Quyền riêng tư & bản quyền" subtitle="Chỉ đưa vào watermark thông tin cần thiết. Không bao giờ hiển thị mật khẩu, token hay dữ liệu bí mật." />
        <CardBody className="space-y-2">
          <Checkbox label="Cho phép hiển thị e-mail người dùng ({USER_EMAIL})" checked={s.allowUserEmail} onChange={v => set({ allowUserEmail: v })} />
          <Checkbox label="Cho phép hiển thị địa chỉ IP ({IP_ADDRESS})" checked={s.allowIpAddress} onChange={v => set({ allowIpAddress: v })} />
          <Checkbox label="Cho phép hiển thị mã phiên ({SESSION_ID}, 8 ký tự đầu)" checked={s.allowSessionId} onChange={v => set({ allowSessionId: v })} />
          <p className="text-sm text-ink-muted">IP và mã phiên chỉ nên dùng khi doanh nghiệp có chính sách rõ ràng và đã thông báo cho người dùng.</p>
          <Field label="Văn bản bản quyền ({COPYRIGHT_TEXT})" className="pt-2">
            <Input value={s.copyrightText ?? ''} maxLength={200} placeholder="VD: © Công ty ABC – Tài liệu nội bộ" onChange={e => set({ copyrightText: e.target.value || null })} />
          </Field>
        </CardBody>
      </Card>
    </div>
  );
}

// ------------------------------------------------------------------ Logos
function LogoThumb({ a }: { a: WatermarkAsset }) {
  const q = useQuery({ queryKey: ['watermark', 'asset', a.id], queryFn: () => watermarkApi.assetContent(a.id), staleTime: Infinity });
  const url = useMemo(() => (q.data ? URL.createObjectURL(q.data) : null), [q.data]);
  useEffect(() => () => { if (url) URL.revokeObjectURL(url); }, [url]);
  return <div className="flex h-16 w-24 shrink-0 items-center justify-center rounded-md border border-line bg-[repeating-conic-gradient(#f1f5f9_0_25%,#fff_0_50%)] bg-[length:12px_12px]">
    {url ? <img src={url} alt={`Logo ${a.assetName}`} className="max-h-14 max-w-[88px] object-contain" /> : <Skeleton className="h-10 w-16" />}
  </div>;
}

function LogosPanel() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['watermark', 'assets'], queryFn: watermarkApi.assets });
  const [file, setFile] = useState<File | null>(null);
  const [name, setName] = useState('');
  const [kind, setKind] = useState('COMPANY_LOGO');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const input = useRef<HTMLInputElement>(null);
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['watermark', 'assets'] }); void qc.invalidateQueries({ queryKey: ['watermark', 'settings'] }); };
  const upload = async () => {
    if (!file) { setErr('Chưa chọn tệp.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await watermarkApi.uploadAsset(file, name || file.name.replace(/\.[^.]+$/, ''), kind);
      toast.success('Đã tải logo lên.');
      setFile(null); setName(''); if (input.current) input.current.value = '';
      refresh();
    } catch (x) { setErr(x instanceof HttpError ? Object.values(x.fieldErrors)[0] ?? x.message : 'Không tải lên được.'); } finally { setBusy(false); }
  };
  const archive = async (a: WatermarkAsset) => {
    try { await watermarkApi.archiveAsset(a.id, !a.isArchived); refresh(); } catch (x) { toast.error(x); }
  };
  return (
    <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.4fr)]">
      <Card>
        <CardHeader title="Tải logo" subtitle="PNG hoặc JPG, tối đa 1 MB, cạnh dài tối đa 4096 px. Nên dùng PNG nền trong suốt." />
        <CardBody className="space-y-3">
          <Field label="Tệp ảnh" required>
            <input ref={input} type="file" accept="image/png,image/jpeg" className="block w-full text-sm file:mr-3 file:min-h-[40px] file:rounded-lg file:border-0 file:bg-slate-100 file:px-3 file:text-sm file:font-medium"
              onChange={e => setFile(e.target.files?.[0] ?? null)} />
          </Field>
          <Field label="Tên logo"><Input value={name} maxLength={150} onChange={e => setName(e.target.value)} /></Field>
          <Field label="Loại">
            <Select value={kind} onChange={e => setKind(e.target.value)}>
              <option value="COMPANY_LOGO">Logo doanh nghiệp</option>
              <option value="CONBASE_LOGO">Logo ConBase</option>
            </Select>
          </Field>
          {err && <Alert tone="danger">{err}</Alert>}
          <Button icon={<ImagePlus className="h-4 w-4" aria-hidden />} loading={busy} onClick={upload}>Tải lên</Button>
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Logo đã tải" subtitle="Logo đang được mẫu sử dụng vẫn nằm trong các phiên bản cũ; lưu trữ chỉ ẩn khỏi danh sách chọn." />
        <CardBody>
          {q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="h-24" />
            : q.data.length === 0 ? <p className="text-sm text-ink-muted">Chưa có logo.</p> : (
              <ul className="divide-y divide-line">
                {q.data.map(a => (
                  <li key={a.id} className="flex items-center gap-3 py-3">
                    <LogoThumb a={a} />
                    <div className="min-w-0 flex-1">
                      <p className="truncate font-medium text-ink">{a.assetName} {a.isArchived && <Badge tone="neutral">Đã lưu trữ</Badge>}</p>
                      <p className="text-sm text-ink-muted">{a.assetKind === 'CONBASE_LOGO' ? 'Logo ConBase' : 'Logo doanh nghiệp'} · {a.width}×{a.height} px · {Math.ceil(a.fileSize / 1024)} KB</p>
                    </div>
                    <Button size="sm" variant="secondary" onClick={() => archive(a)}>{a.isArchived ? 'Dùng lại' : 'Lưu trữ'}</Button>
                  </li>
                ))}
              </ul>
            )}
        </CardBody>
      </Card>
    </div>
  );
}

// ------------------------------------------------------------------ History
function HistoryPanel({ view, dirty, onRestored }: { view: WatermarkSettingsView; dirty: boolean; onRestored: (v: WatermarkSettingsView) => void }) {
  const q = useQuery({ queryKey: ['watermark', 'versions'], queryFn: watermarkApi.versions });
  const [show, setShow] = useState<number | null>(null);
  const [restore, setRestore] = useState<number | null>(null);
  const detail = useQuery({ queryKey: ['watermark', 'version', show], queryFn: () => watermarkApi.version(show as number), enabled: show !== null });
  const roleName = (v: string) => view.catalog.roles.find(r => r.code === v)?.label ?? `#${v}`;
  return (
    <Card>
      <CardHeader title="Lịch sử phiên bản" subtitle="Mỗi lần lưu tạo một phiên bản không sửa được. Phiên bản được ghi vào nhật ký xuất file; khôi phục = tạo phiên bản mới từ bản cũ." />
      <CardBody>
        {dirty && <Alert tone="warning" className="mb-3">Bạn đang có thay đổi chưa lưu ở các tab khác. Khôi phục sẽ bỏ các thay đổi đó.</Alert>}
        {q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="h-32" />
          : q.data.length === 0 ? <p className="text-sm text-ink-muted">Chưa có phiên bản nào – doanh nghiệp đang dùng mặc định hệ thống (tắt).</p> : (
            <ul className="divide-y divide-line" data-testid="wm-versions">
              {q.data.map(v => (
                <li key={v.versionNo} className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center">
                  <div className="min-w-0 flex-1">
                    <p className="font-medium text-ink">v{v.versionNo} {v.isCurrent && <Badge tone="success">Đang áp dụng</Badge>}</p>
                    <p className="text-sm text-ink-muted">{fmtDateTime(v.createdAt)}{v.createdByName && ` · ${v.createdByName}`} · {v.templateCount} mẫu · {v.ruleCount} quy tắc</p>
                    {v.changeNote && <p className="break-words text-sm text-ink">{v.changeNote}</p>}
                  </div>
                  <div className="flex gap-2">
                    <Button size="sm" variant="secondary" onClick={() => setShow(v.versionNo)}>Xem</Button>
                    {!v.isCurrent && <Button size="sm" variant="secondary" icon={<RotateCcw className="h-4 w-4" aria-hidden />} onClick={() => setRestore(v.versionNo)}>Khôi phục</Button>}
                  </div>
                </li>
              ))}
            </ul>
          )}
      </CardBody>
      <Modal open={show !== null} onClose={() => setShow(null)} title={`Phiên bản v${show ?? ''}`} size="lg">
        {detail.isError ? <ErrorState error={detail.error} /> : !detail.data ? <Skeleton className="h-32" /> : (
          <div className="space-y-3 text-sm">
            <Section title="Mẫu">{detail.data.templates.length === 0 ? 'Không có (dùng mẫu dựng sẵn).'
              : <ul className="list-disc pl-5">{detail.data.templates.map(t => <li key={t.templateKey} className="break-words"><b>{t.templateName}</b> ({t.templateKey}): “{t.contentText}” · {positionLabels[t.position] ?? t.position}</li>)}</ul>}</Section>
            <Section title="Quy tắc">{detail.data.rules.length === 0 ? 'Không có.'
              : <ul className="list-disc pl-5">{detail.data.rules.map((r, k) => <li key={k}>{ruleScope(r, roleName)}: {toggles.filter(t => r[t.key] !== null).map(t => `${t.label} ${r[t.key] ? 'bật' : 'tắt'}`).join(', ') || 'kế thừa'}{r.templateKey && ` · mẫu ${r.templateKey}`}</li>)}</ul>}</Section>
            <Section title="Màn hình">{detail.data.settings.uiScreens.join(', ') || 'Không có'}</Section>
          </div>
        )}
      </Modal>
      <ConfirmDialog open={restore !== null} onClose={() => setRestore(null)} title={`Khôi phục phiên bản v${restore ?? ''}?`} confirmLabel="Khôi phục"
        message="Hệ thống tạo một phiên bản mới có nội dung giống phiên bản đã chọn. Các file đã xuất trước đó không thay đổi."
        onConfirm={async () => {
          try { onRestored(await watermarkApi.restore(restore as number, view.rowVersion)); setRestore(null); } catch (x) { toast.error(x); }
        }} />
    </Card>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return <div><p className="font-medium text-ink">{title}</p><div className="text-ink-muted">{children}</div></div>;
}
