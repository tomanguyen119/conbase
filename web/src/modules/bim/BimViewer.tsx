import { useEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Camera, Crosshair, Eye, EyeOff, Focus, Layers, Link2, Maximize, Minus, Plus, RotateCcw, RotateCw, Ruler, Save, Scissors, Search, Trash2,
} from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, Field, IconButton, Input, Select, Spinner, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { useAuth } from '../../stores/authStore';
import { bimApi } from '../../services/bimApi';
import { HttpError, http } from '../../services/http';
import type { BimModelDetail, ElementDetailDto, TargetType } from '../../types/bim';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';
import type { BimScene, LoadResult } from './BimScene';
import {
  changeAction, distance, fmtMeters, fmtQty, fourDColors, fourDOrder, fourDStatus, ifcTypeLabel, isGlobalId, mappedColor, mappingStatus, orphanColor, parseCamera,
  parseViewState, targetLabel, type ViewState,
} from './labels';

type ColorMode = 'model' | 'fourd' | 'links';
const errText = (e: unknown) => (e instanceof HttpError ? e.message : e instanceof Error ? e.message : 'Đã có lỗi.');

/** Property inspector of one element: identity, quantities, 4D status, cost share, ERP links (masked without permission), history, IFC properties. */
function Inspector({ modelId, versionId, guid, onMap }: { modelId: number; versionId: number; guid: string; onMap: boolean }) {
  const q = useQuery({ queryKey: ['bim-element', modelId, versionId, guid], queryFn: () => bimApi.element(modelId, guid, versionId) });
  if (q.isLoading) return <div className="p-4"><Spinner /></div>;
  if (q.error || !q.data) return <Alert tone="warning" className="m-3">{errText(q.error)}</Alert>;
  const d: ElementDetailDto = q.data, e = d.element;
  const sets = new Map<string, typeof d.properties>();
  for (const p of d.properties) sets.set(`${p.setName}`, [...(sets.get(p.setName) ?? []), p]);
  const st = fourDStatus[d.fourDStatus];
  return (
    <div className="space-y-4 p-3 text-sm" data-testid="bim-inspector">
      <div>
        <p className="font-semibold">{e.name ?? '(không tên)'} {e.tag && <span className="text-ink-muted">· {e.tag}</span>}</p>
        <p className="text-ink-muted">{ifcTypeLabel(e.ifcType)} ({e.ifcType}) · {e.storeyName ?? 'không thuộc tầng'}</p>
        <p className="mt-1 break-all font-mono text-xs text-ink-muted">GlobalId: {e.globalId}</p>
      </div>
      <dl className="grid grid-cols-2 gap-x-3 gap-y-1">
        {e.material && <><dt className="text-ink-muted">Vật liệu</dt><dd>{e.material}</dd></>}
        {e.typeName && <><dt className="text-ink-muted">Kiểu</dt><dd>{e.typeName}</dd></>}
        {e.volume != null && <><dt className="text-ink-muted">Thể tích</dt><dd className="tabular-nums">{fmtQty(e.volume)} m³</dd></>}
        {e.area != null && <><dt className="text-ink-muted">Diện tích</dt><dd className="tabular-nums">{fmtQty(e.area)} m²</dd></>}
        {e.length != null && <><dt className="text-ink-muted">Chiều dài</dt><dd className="tabular-nums">{fmtQty(e.length)} m</dd></>}
        {e.weight != null && <><dt className="text-ink-muted">Khối lượng</dt><dd className="tabular-nums">{fmtQty(e.weight)} kg</dd></>}
      </dl>
      <section aria-label="Tiến độ">
        <h3 className="mb-1 font-semibold">Tiến độ (4D)</h3>
        <Badge tone={st.tone} dot>{st.label}</Badge>
        {d.schedule.length === 0 && <p className="mt-1 text-xs text-ink-muted">Chưa gán hạng mục WBS – tiến độ không suy ra từ hình dạng mô hình.</p>}
        <ul className="mt-1 space-y-1">
          {d.schedule.map(s => (
            <li key={s.wbsItemId} className="flex flex-wrap justify-between gap-2">
              <span>{s.wbsCode} – {s.wbsName}</span>
              <span className="tabular-nums text-ink-muted">{fmtPercent(s.actualPct)} đã xác nhận · {fmtDate(s.plannedStart)}–{fmtDate(s.plannedEnd)}</span>
            </li>
          ))}
        </ul>
      </section>
      {d.cost && (
        <section aria-label="Chi phí">
          <h3 className="mb-1 font-semibold">Chi phí phân bổ (5D)</h3>
          <dl className="grid grid-cols-2 gap-x-3 gap-y-1 tabular-nums">
            {d.cost.boqValue != null && <><dt className="text-ink-muted">Giá trị BOQ</dt><dd>{fmtMoney(d.cost.boqValue)}</dd></>}
            {d.cost.budget != null && <><dt className="text-ink-muted">Ngân sách</dt><dd>{fmtMoney(d.cost.budget)}</dd></>}
            {d.cost.committed != null && <><dt className="text-ink-muted">Cam kết</dt><dd>{fmtMoney(d.cost.committed)}</dd></>}
            {d.cost.actual != null && <><dt className="text-ink-muted">Thực chi</dt><dd>{fmtMoney(d.cost.actual)}</dd></>}
          </dl>
          <p className="mt-1 text-xs text-ink-muted">Phân bổ theo {d.cost.basis === 'NONE' ? 'liên kết' : d.cost.basis.toLowerCase()} của các cấu kiện cùng liên kết – số tham khảo, không phải chứng từ.</p>
        </section>
      )}
      <section aria-label="Liên kết ERP">
        <h3 className="mb-1 font-semibold">Liên kết ERP ({d.mappings.length})</h3>
        {d.mappings.length === 0 && <p className="text-xs text-ink-muted">Chưa có liên kết.{onMap ? ' Dùng khung “Gán liên kết” bên dưới.' : ''}</p>}
        <ul className="space-y-1">
          {d.mappings.map(m => (
            <li key={m.id} className="rounded border border-line px-2 py-1">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span className="font-medium">{targetLabel[m.targetType]}</span>
                <LabelBadge map={mappingStatus} status={m.status} />
              </div>
              {m.hidden ? <p className="text-xs text-ink-muted">Bạn không có quyền xem đối tượng này.</p>
                : <p>{m.targetCode} – {m.targetName} {m.targetStatus && <span className="text-xs text-ink-muted">({m.targetStatus})</span>}</p>}
              <p className="text-xs text-ink-muted">Từ phiên bản {m.validFromVersionNo} · thấy lần cuối ở phiên bản {m.lastSeenVersionNo}</p>
            </li>
          ))}
        </ul>
      </section>
      {d.history.length > 0 && (
        <details>
          <summary className="cursor-pointer font-semibold">Lịch sử liên kết ({d.history.length})</summary>
          <ol className="mt-1 space-y-1 text-xs">
            {d.history.map(h => <li key={h.id}>{fmtDateTime(h.createdAt)} · {changeAction[h.action] ?? h.action}{h.versionNo ? ` (v${h.versionNo})` : ''}{h.createdByName ? ` · ${h.createdByName}` : ''}{h.note ? ` – ${h.note}` : ''}</li>)}
          </ol>
        </details>
      )}
      <details>
        <summary className="cursor-pointer font-semibold">Thuộc tính IFC ({d.properties.length}{d.propertiesTruncated ? '+' : ''})</summary>
        {[...sets].map(([set, props]) => (
          <div key={set} className="mt-2">
            <p className="text-xs font-semibold uppercase text-ink-muted">{set}</p>
            <dl className="grid grid-cols-2 gap-x-3 text-xs">
              {props.map((p, i) => <div key={i} className="contents"><dt className="truncate text-ink-muted" title={p.name}>{p.name}</dt><dd className="break-words">{p.value ?? (p.numericValue != null ? fmtNumber(p.numericValue) : '—')}</dd></div>)}
            </dl>
          </div>
        ))}
      </details>
    </div>
  );
}

const targetTypes = Object.keys(targetLabel) as TargetType[];

/** Links the selected elements to one ERP record. Only record types the user may view are listed by the server; the API checks everything again. */
function MapForm({ modelId, guids, onDone }: { modelId: number; guids: string[]; onDone: () => void }) {
  const [type, setType] = useState<TargetType>('WBS');
  const [search, setSearch] = useState('');
  const [target, setTarget] = useState<number | ''>('');
  const [busy, setBusy] = useState(false);
  const opts = useQuery({ queryKey: ['bim-targets', modelId, type, search], queryFn: () => bimApi.targets(modelId, type, search || undefined), retry: false });
  useEffect(() => setTarget(''), [type]);
  const submit = async () => {
    if (!target) return;
    setBusy(true);
    try {
      const r = await bimApi.map(modelId, guids, type, Number(target), null);
      toast.success(`Đã tạo ${r.created} liên kết${r.alreadyMapped ? `, ${r.alreadyMapped} đã có sẵn` : ''}.`);
      onDone();
    } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-2 border-t border-line p-3" aria-label="Gán liên kết">
      <h3 className="font-semibold">Gán liên kết cho {guids.length} cấu kiện</h3>
      <Field label="Loại đối tượng ERP">
        <Select value={type} onChange={e => setType(e.target.value as TargetType)}>
          {targetTypes.map(t => <option key={t} value={t}>{targetLabel[t]}</option>)}
        </Select>
      </Field>
      <Field label="Tìm đối tượng">
        <Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Mã hoặc tên" />
      </Field>
      {opts.error ? <Alert tone="warning">{errText(opts.error)}</Alert> : (
        <Field label="Đối tượng">
          <Select value={target} onChange={e => setTarget(e.target.value ? Number(e.target.value) : '')}>
            <option value="">— Chọn —</option>
            {opts.data?.items.map(o => <option key={o.id} value={o.id}>{o.code} – {o.name}{o.extra ? ` (${o.extra})` : ''}</option>)}
          </Select>
        </Field>
      )}
      <Button icon={<Link2 className="h-4 w-4" />} disabled={!target || busy} loading={busy} onClick={submit}>Liên kết</Button>
    </div>
  );
}

export interface BimViewerProps { detail: BimModelDetail; projectId: number }

/**
 * The model viewer: loads the IFC file of a READY version in the browser, tree by storey/type, search, select (Ctrl/Shift for several), hide / show /
 * isolate, section plane, measure, viewpoints, screenshot, colour by 4D status or link status, property inspector and linking to ERP records.
 */
export function BimViewer({ detail, projectId }: BimViewerProps) {
  const qc = useQueryClient();
  const host = useRef<HTMLDivElement>(null);
  const scene = useRef<BimScene | null>(null);
  const modelId = detail.model.id;
  const ready = detail.versions.filter(v => v.status === 'READY');
  const [versionId, setVersionId] = useState<number | null>(detail.model.currentVersionId);
  const [loading, setLoading] = useState(false);
  const [loadErr, setLoadErr] = useState<string>();
  const [loaded, setLoaded] = useState<LoadResult | null>(null);
  const [selected, setSelected] = useState<string[]>([]);
  const [isolated, setIsolated] = useState<string | null>(null);
  const [colorMode, setColorMode] = useState<ColorMode>('model');
  const [date, setDate] = useState<string>('');
  const [section, setSection] = useState<number | null>(null);
  const [measure, setMeasure] = useState<{ on: boolean; a: [number, number, number] | null; b: [number, number, number] | null }>({ on: false, a: null, b: null });
  const [search, setSearch] = useState('');
  const [vpName, setVpName] = useState('');
  const canMap = useCan(P.bim.mappingManage);
  const canManage = useCan(P.bim.manage);
  const myId = useAuth(s => s.me?.userId);

  useEffect(() => { if (versionId == null) setVersionId(detail.model.currentVersionId); }, [detail.model.currentVersionId, versionId]);

  // load the IFC file of the chosen version
  useEffect(() => {
    if (!host.current || versionId == null) return;
    let live = true;
    let s: BimScene | null = null;
    const el = host.current;
    setLoading(true); setLoadErr(undefined); setLoaded(null); setSelected([]); setIsolated(null); setSection(null);
    // three + web-ifc (≈4 MB) are loaded only when the 3D view is actually used
    Promise.all([import('./BimScene'), http.blob(bimApi.fileUrl(modelId, versionId)).then(b => b.arrayBuffer())])
      .then(([mod, buf]) => {
        if (!live) return null;
        s = new mod.BimScene(el);
        scene.current = s;
        return s.load(new Uint8Array(buf));
      })
      .then(r => { if (live && r) setLoaded(r); })
      .catch(e => { if (live) setLoadErr(errText(e)); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; s?.dispose(); scene.current = null; };
  }, [modelId, versionId]);

  const fourD = useQuery({
    queryKey: ['bim-4d', projectId, modelId, date], queryFn: () => bimApi.progress(projectId, modelId, date || undefined),
    enabled: colorMode === 'fourd', retry: false,
  });
  const links = useQuery({
    queryKey: ['bim-links', projectId, modelId], queryFn: () => bimApi.mappings(projectId, { modelId, pageSize: 200 }), enabled: colorMode === 'links',
  });

  // colour by business status
  useEffect(() => {
    const s = scene.current;
    if (!s || !loaded) return;
    if (colorMode === 'fourd' && fourD.data) s.setColors(fourDColors(fourD.data.elements));
    else if (colorMode === 'links' && links.data) {
      const m = new Map<string, string>();
      for (const l of links.data.items) if (!m.has(l.globalId) || l.status === 'ORPHANED') m.set(l.globalId, l.status === 'ORPHANED' ? orphanColor : mappedColor);
      s.setColors(m);
    } else s.setColors(null);
  }, [colorMode, fourD.data, links.data, loaded]);

  useEffect(() => { scene.current?.select(selected); if (!selected.length) scene.current?.setXray(false); }, [selected, loaded]);
  useEffect(() => { scene.current?.setSection(section); }, [section, loaded]);
  useEffect(() => { scene.current?.drawMeasure(measure.a, measure.b); }, [measure.a, measure.b, loaded]);

  const searchQ = useQuery({
    queryKey: ['bim-search', modelId, versionId, search], enabled: search.trim().length >= 2 && versionId != null,
    queryFn: () => bimApi.elements(modelId, { versionId: versionId!, search: search.trim(), pageSize: 50 }),
  });
  const viewpoints = useQuery({ queryKey: ['bim-viewpoints', modelId], queryFn: () => bimApi.viewpoints(modelId) });

  const onCanvasClick = (ev: React.MouseEvent) => {
    const s = scene.current;
    if (!s || !loaded) return;
    const hit = s.pick(ev.clientX, ev.clientY);
    if (measure.on) {
      if (!hit) return;
      setMeasure(m => (m.a && !m.b ? { ...m, b: hit.point } : { on: true, a: hit.point, b: null }));
      return;
    }
    if (!hit) { if (!ev.ctrlKey && !ev.shiftKey && !ev.metaKey) setSelected([]); return; }
    setSelected(cur => (ev.ctrlKey || ev.shiftKey || ev.metaKey
      ? cur.includes(hit.globalId) ? cur.filter(g => g !== hit.globalId) : [...cur, hit.globalId]
      : [hit.globalId]));
  };

  const isolateStorey = (expressId: number, key: string) => {
    const s = scene.current;
    if (!s) return;
    if (isolated === key) { s.isolate(null); setIsolated(null); s.fit(); return; }
    const ids = s.storeyElements(expressId);
    s.isolate(ids); setIsolated(key); s.fit(ids);
  };
  const isolateType = (ifcType: string) => {
    const key = `type:${ifcType}`;
    if (isolated === key) { scene.current?.isolate(null); setIsolated(null); return; }
    bimApi.elements(modelId, { versionId: versionId!, ifcType, pageSize: 200 }).then(r => {
      const ids = r.items.map(i => i.globalId);
      scene.current?.isolate(ids); setIsolated(key); scene.current?.fit(ids);
      if (r.total > r.items.length) toast.info(`Hiển thị ${r.items.length}/${r.total} cấu kiện đầu tiên của loại này.`);
    }).catch(e => toast.error(errText(e)));
  };

  const screenshot = () => {
    const url = scene.current?.screenshot();
    if (!url) return;
    const a = Object.assign(document.createElement('a'), { href: url, download: `${detail.model.modelCode}-${new Date().toISOString().slice(0, 16).replace(/[:T]/g, '')}.png` });
    document.body.appendChild(a); a.click(); a.remove();
  };

  const saveViewpoint = async () => {
    const s = scene.current;
    if (!s || versionId == null || !vpName.trim()) return;
    const state: ViewState = { hidden: s.hiddenIds().slice(0, 5000), isolated: null, section, colorMode };
    try {
      await bimApi.saveViewpoint(modelId, { versionId, name: vpName.trim(), camera: JSON.stringify(s.cameraState()), state: JSON.stringify(state) });
      setVpName('');
      qc.invalidateQueries({ queryKey: ['bim-viewpoints', modelId] });
      toast.success('Đã lưu góc nhìn.');
    } catch (e) { toast.error(errText(e)); }
  };
  const restore = (camera: string, stateJson: string | null) => {
    const s = scene.current;
    const c = parseCamera(camera);
    if (!s || !c) { toast.error('Góc nhìn không hợp lệ.'); return; }
    const st = parseViewState(stateJson);
    s.isolate(null); s.setHidden(st.hidden, true); setIsolated(null);
    setSection(st.section); setColorMode((['model', 'fourd', 'links'] as const).includes(st.colorMode as ColorMode) ? st.colorMode as ColorMode : 'model');
    s.setCamera(c);
  };

  const sectionRange = useMemo(() => {
    const b = scene.current?.bounds;
    return loaded && b && !b.isEmpty() ? { min: b.min.y, max: b.max.y } : null;
  }, [loaded]);
  const timeline = fourD.data?.scheduleStart && fourD.data.scheduleEnd ? { start: fourD.data.scheduleStart, end: fourD.data.scheduleEnd } : null;

  if (ready.length === 0) {
    return <EmptyState title="Chưa có phiên bản mô hình sẵn sàng" description="Tải tệp IFC lên; hệ thống xử lý ở nền và báo khi xong." />;
  }

  const primary = selected[selected.length - 1];
  return (
    <div className="grid gap-3 xl:grid-cols-[16rem_minmax(0,1fr)_22rem]">
      {/* tree, search, viewpoints */}
      <Card className="order-2 xl:order-1">
        <CardBody className="space-y-4 p-3">
          <Field label="Phiên bản đang xem">
            <Select value={versionId ?? ''} onChange={e => setVersionId(Number(e.target.value))}>
              {ready.map(v => <option key={v.id} value={v.id}>v{v.versionNo}{v.isCurrent ? ' (hiện hành)' : ''} – {v.fileName}</option>)}
            </Select>
          </Field>
          <div>
            <label htmlFor="bim-search" className="mb-1 block text-sm font-medium">Tìm cấu kiện</label>
            <Input id="bim-search" leading={<Search className="h-4 w-4" />} value={search} onChange={e => setSearch(e.target.value)} placeholder="Tên, mã, vật liệu, GlobalId" />
            {searchQ.data && (
              <ul className="mt-1 max-h-48 overflow-auto rounded border border-line text-sm" aria-label="Kết quả tìm kiếm">
                {searchQ.data.items.length === 0 && <li className="px-2 py-1 text-ink-muted">Không tìm thấy.</li>}
                {searchQ.data.items.map(i => (
                  <li key={i.globalId}>
                    <button type="button" className="w-full px-2 py-1 text-left hover:bg-slate-50 focus-visible:bg-slate-100"
                      onClick={() => { setSelected([i.globalId]); scene.current?.fit([i.globalId]); }}>
                      {i.name ?? i.globalId} <span className="text-xs text-ink-muted">{i.tag ?? ''} · {ifcTypeLabel(i.ifcType)}</span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
            {search.trim() && isGlobalId(search) && <p className="mt-1 text-xs text-ink-muted">Tìm chính xác theo GlobalId.</p>}
          </div>
          <nav aria-label="Tầng">
            <h3 className="mb-1 flex items-center gap-1 text-sm font-semibold"><Layers className="h-4 w-4" aria-hidden />Tầng</h3>
            <ul className="space-y-0.5 text-sm">
              {detail.storeys.map(s => (
                <li key={s.id}>
                  <button type="button" aria-pressed={isolated === `storey:${s.id}`} onClick={() => isolateStorey(s.expressId, `storey:${s.id}`)}
                    className={`flex w-full justify-between rounded px-2 py-1 text-left hover:bg-slate-50 ${isolated === `storey:${s.id}` ? 'bg-primary-50 font-medium' : ''}`}>
                    <span>{s.name ?? '(không tên)'}{s.elevation != null && <span className="text-xs text-ink-muted"> · {fmtNumber(s.elevation)} m</span>}</span>
                    <span className="tabular-nums text-ink-muted">{s.elementCount}</span>
                  </button>
                </li>
              ))}
            </ul>
          </nav>
          <nav aria-label="Loại cấu kiện">
            <h3 className="mb-1 text-sm font-semibold">Loại cấu kiện</h3>
            <ul className="max-h-56 space-y-0.5 overflow-auto text-sm">
              {detail.types.map(t => (
                <li key={t.ifcType}>
                  <button type="button" aria-pressed={isolated === `type:${t.ifcType}`} onClick={() => isolateType(t.ifcType)}
                    className={`flex w-full justify-between rounded px-2 py-1 text-left hover:bg-slate-50 ${isolated === `type:${t.ifcType}` ? 'bg-primary-50 font-medium' : ''}`}>
                    <span>{ifcTypeLabel(t.ifcType)}</span><span className="tabular-nums text-ink-muted">{t.count}</span>
                  </button>
                </li>
              ))}
            </ul>
          </nav>
          <section aria-label="Góc nhìn đã lưu">
            <h3 className="mb-1 text-sm font-semibold">Góc nhìn</h3>
            <div className="flex gap-1">
              <Input aria-label="Tên góc nhìn" value={vpName} onChange={e => setVpName(e.target.value)} placeholder="Tên góc nhìn" />
              <IconButton label="Lưu góc nhìn" onClick={saveViewpoint} disabled={!vpName.trim() || !loaded}><Save className="h-4 w-4" /></IconButton>
            </div>
            <ul className="mt-1 space-y-0.5 text-sm">
              {viewpoints.data?.map(v => (
                <li key={v.id} className="flex items-center justify-between gap-1">
                  <button type="button" className="min-w-0 truncate rounded px-2 py-1 text-left hover:bg-slate-50" onClick={() => restore(v.camera, v.state)}>
                    {v.name} <span className="text-xs text-ink-muted">v{v.versionNo}</span>
                  </button>
                  {canManage || v.createdBy === myId ? (
                    <IconButton label={`Xóa góc nhìn ${v.name}`} onClick={() => bimApi.deleteViewpoint(modelId, v.id)
                      .then(() => qc.invalidateQueries({ queryKey: ['bim-viewpoints', modelId] })).catch(e => toast.error(errText(e)))}>
                      <Trash2 className="h-4 w-4" />
                    </IconButton>
                  ) : null}
                </li>
              ))}
            </ul>
          </section>
        </CardBody>
      </Card>

      {/* canvas + toolbar */}
      <Card className="order-1 xl:order-2">
        <div className="flex flex-wrap items-center gap-1 border-b border-line p-2" role="toolbar" aria-label="Công cụ mô hình">
          <IconButton label="Xem toàn bộ" onClick={() => scene.current?.fit()}><Maximize className="h-4 w-4" /></IconButton>
          <IconButton label="Phóng to" onClick={() => scene.current?.zoom(0.8)}><Plus className="h-4 w-4" /></IconButton>
          <IconButton label="Thu nhỏ" onClick={() => scene.current?.zoom(1.25)}><Minus className="h-4 w-4" /></IconButton>
          <IconButton label="Xoay trái" onClick={() => scene.current?.orbit(-15)}><RotateCcw className="h-4 w-4" /></IconButton>
          <IconButton label="Xoay phải" onClick={() => scene.current?.orbit(15)}><RotateCw className="h-4 w-4" /></IconButton>
          <span className="mx-1 h-6 w-px bg-line" aria-hidden />
          <IconButton label="Phóng tới cấu kiện chọn" disabled={!selected.length} onClick={() => scene.current?.fit(selected)}><Focus className="h-4 w-4" /></IconButton>
          <IconButton label="Ẩn cấu kiện chọn" disabled={!selected.length} onClick={() => { scene.current?.setHidden(selected, true); setSelected([]); }}><EyeOff className="h-4 w-4" /></IconButton>
          <IconButton label="Chỉ hiện cấu kiện chọn" disabled={!selected.length} onClick={() => { scene.current?.isolate(selected); setIsolated('selection'); }}><Crosshair className="h-4 w-4" /></IconButton>
          <IconButton label="Hiện tất cả" onClick={() => { scene.current?.isolate(null); setIsolated(null); }}><Eye className="h-4 w-4" /></IconButton>
          <span className="mx-1 h-6 w-px bg-line" aria-hidden />
          <Button size="sm" variant={measure.on ? 'primary' : 'secondary'} aria-pressed={measure.on} icon={<Ruler className="h-4 w-4" />}
            onClick={() => setMeasure(m => ({ on: !m.on, a: null, b: null }))}>Đo</Button>
          <Button size="sm" variant={section !== null ? 'primary' : 'secondary'} aria-pressed={section !== null} icon={<Scissors className="h-4 w-4" />}
            disabled={!sectionRange} onClick={() => setSection(s => (s === null && sectionRange ? sectionRange.max : null))}>Mặt cắt</Button>
          <IconButton label="Chụp ảnh màn hình" disabled={!loaded} onClick={screenshot}><Camera className="h-4 w-4" /></IconButton>
          <span className="mx-1 h-6 w-px bg-line" aria-hidden />
          <Select aria-label="Tô màu theo" className="w-auto" value={colorMode} onChange={e => setColorMode(e.target.value as ColorMode)}>
            <option value="model">Màu mô hình</option>
            <option value="fourd">Tiến độ 4D</option>
            <option value="links">Trạng thái liên kết ERP</option>
          </Select>
        </div>
        {section !== null && sectionRange && (
          <div className="flex items-center gap-2 border-b border-line px-3 py-2 text-sm">
            <label htmlFor="bim-section">Cao độ mặt cắt</label>
            <input id="bim-section" type="range" className="flex-1" min={sectionRange.min} max={sectionRange.max} step={(sectionRange.max - sectionRange.min) / 200 || 0.1}
              value={section} onChange={e => setSection(Number(e.target.value))} />
            <span className="w-20 text-right tabular-nums">{fmtNumber(Math.round(section * 100) / 100)} m</span>
          </div>
        )}
        {colorMode === 'fourd' && (
          <div className="space-y-2 border-b border-line px-3 py-2 text-sm">
            {timeline && (
              <div className="flex flex-wrap items-center gap-2">
                <label htmlFor="bim-date">Ngày xem tiến độ</label>
                <Input id="bim-date" type="date" className="w-auto" min={timeline.start} max={timeline.end} value={date || fourD.data?.date || ''} onChange={e => setDate(e.target.value)} />
                <Button size="sm" variant="ghost" onClick={() => setDate('')}>Hôm nay</Button>
              </div>
            )}
            {fourD.error && <Alert tone="warning">{errText(fourD.error)}</Alert>}
            {fourD.data && (
              <ul className="flex flex-wrap gap-x-3 gap-y-1" aria-label="Chú giải tiến độ">
                {fourDOrder.map(s => (
                  <li key={s} className="inline-flex items-center gap-1">
                    <span className="inline-block h-3 w-3 rounded-sm border border-slate-400" style={{ background: fourDStatus[s].color }} aria-hidden />
                    {fourDStatus[s].label}: <span className="tabular-nums">{s === 'UNMAPPED' ? fourD.data.unmappedElements : fourD.data.summary[s] ?? 0}</span>
                  </li>
                ))}
              </ul>
            )}
            <p className="text-xs text-ink-muted">Chỉ dùng báo cáo tiến độ đã được xác nhận tại hiện trường; cấu kiện chưa gán WBS không được suy tiến độ.</p>
          </div>
        )}
        {colorMode === 'links' && (
          <ul className="flex flex-wrap gap-3 border-b border-line px-3 py-2 text-sm" aria-label="Chú giải liên kết">
            <li className="inline-flex items-center gap-1"><span className="inline-block h-3 w-3 rounded-sm" style={{ background: mappedColor }} aria-hidden />Đã liên kết ERP</li>
            <li className="inline-flex items-center gap-1"><span className="inline-block h-3 w-3 rounded-sm" style={{ background: orphanColor }} aria-hidden />Liên kết mất cấu kiện</li>
            <li>Màu gốc: chưa liên kết</li>
          </ul>
        )}
        <div className="relative h-[60vh] min-h-[320px] touch-none" ref={host} onClick={onCanvasClick} data-testid="bim-canvas"
          role="application" aria-label={`Mô hình 3D ${detail.model.modelName}. Kéo để xoay, cuộn để phóng, chuột phải để di chuyển; dùng thanh công cụ nếu không dùng chuột.`}>
          {loading && <div className="absolute inset-0 flex items-center justify-center gap-2 bg-white/70 text-sm"><Spinner />Đang tải mô hình…</div>}
          {loadErr && <div className="absolute inset-x-3 top-3"><Alert tone="danger">{loadErr}</Alert></div>}
        </div>
        <div className="flex flex-wrap justify-between gap-2 border-t border-line px-3 py-1.5 text-xs text-ink-muted" aria-live="polite">
          <span>{loaded ? `${fmtNumber(loaded.elements)} cấu kiện hiển thị · ${loaded.storeys} tầng · tải trong ${fmtNumber(loaded.ms)} ms` : ' '}</span>
          {measure.on && <span data-testid="bim-measure">{measure.a && measure.b ? `Khoảng cách: ${fmtMeters(distance(measure.a, measure.b))}` : measure.a ? 'Chọn điểm thứ hai' : 'Chọn điểm thứ nhất trên mô hình'}</span>}
          {selected.length > 0 && <span>Đã chọn {selected.length} cấu kiện</span>}
        </div>
      </Card>

      {/* inspector */}
      <Card className="order-3">
        <CardHeader title="Thông tin cấu kiện" subtitle={selected.length > 1 ? `${selected.length} cấu kiện – hiển thị cấu kiện chọn sau cùng` : undefined} />
        {primary && versionId != null ? (
          <>
            <Inspector modelId={modelId} versionId={versionId} guid={primary} onMap={canMap} />
            {canMap && versionId === detail.model.currentVersionId && (
              <MapForm modelId={modelId} guids={selected} onDone={() => {
                qc.invalidateQueries({ queryKey: ['bim-element', modelId] });
                qc.invalidateQueries({ queryKey: ['bim-links', projectId, modelId] });
                qc.invalidateQueries({ queryKey: ['bim-model', modelId] });
              }} />
            )}
            {canMap && versionId !== detail.model.currentVersionId && <p className="p-3 text-xs text-ink-muted">Chỉ gán liên kết trên phiên bản hiện hành.</p>}
          </>
        ) : <p className="p-3 text-sm text-ink-muted">Chọn một cấu kiện trên mô hình hoặc trong kết quả tìm kiếm. Giữ Ctrl/Shift để chọn nhiều.</p>}
      </Card>
    </div>
  );
}
