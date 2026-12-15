import { useEffect, useMemo, useState } from 'react';
import { ArrowDown, ArrowUp, FolderPlus, RotateCcw, Save, Trash2, Undo2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, IconButton, Modal, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { navGroups, type NavItem } from '../../layouts/navigation';
import { MAX_GROUPS, MAX_LABEL, MENU_SETTINGS, newGroupKey, resolveLayout, toLayout, type ResolvedGroup } from '../../layouts/navLayout';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { useNav } from '../../stores/navStore';

interface Draft { groups: ResolvedGroup[]; hidden: string[] }

const fromLayout = (layout: Parameters<typeof resolveLayout>[1]): Draft => {
  const r = resolveLayout(navGroups, layout);
  return { groups: r.groups, hidden: [...r.hidden] };
};
const homeOf = new Map(navGroups.flatMap(g => g.items.map(i => [i.to, g.key] as const)));
const swap = <T,>(a: T[], i: number, j: number) => { const b = [...a]; [b[i], b[j]] = [b[j], b[i]]; return b; };

/**
 * "Tùy chỉnh menu": each user arranges their own menu – group order and names, extra groups, which function sits in which
 * group, and which are hidden. It is saved on the server for the account (same menu on computer and phone). It only
 * changes how the menu looks: permissions are untouched and every page and API still checks them.
 */
export default function MenuSettingsPage() {
  const me = useAuth(s => s.me);
  const layout = useNav(s => s.layout);
  const saveLayout = useNav(s => s.saveLayout);
  const resetLayout = useNav(s => s.resetLayout);
  const [draft, setDraftState] = useState<Draft>(() => fromLayout(layout));
  const [touched, setTouched] = useState(false);
  const setDraft = (f: (d: Draft) => Draft) => { setTouched(true); setDraftState(f); };
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [confirmReset, setConfirmReset] = useState(false);

  // the saved layout can arrive from the server after the page opened: follow it while nothing has been changed here
  useEffect(() => { if (!touched) setDraftState(fromLayout(layout)); }, [layout, touched]);
  const saved = useMemo(() => { const d = fromLayout(layout); return JSON.stringify(toLayout(d.groups, d.hidden)); }, [layout]);
  const dirty = JSON.stringify(toLayout(draft.groups, draft.hidden)) !== saved;

  const can = (i: NavItem) => !i.perms || (!!me && i.perms.some(p => me.permissions.includes(p)));
  const hidden = new Set(draft.hidden);
  // a default group is offered when it holds, or by default would hold, something this user can open; own groups always
  const shown = draft.groups.filter(g => g.custom || g.items.some(can) || navGroups.find(d => d.key === g.key)?.items.some(can));

  const setGroups = (groups: ResolvedGroup[]) => setDraft(d => ({ ...d, groups }));
  const moveGroup = (key: string, dir: -1 | 1) => {
    const visible = shown.map(g => g.key);
    const at = visible.indexOf(key); const to = visible[at + dir];
    if (to === undefined) return;
    setGroups(swap(draft.groups, draft.groups.findIndex(g => g.key === key), draft.groups.findIndex(g => g.key === to)));
  };
  const rename = (key: string, label: string) => setGroups(draft.groups.map(g => (g.key === key ? { ...g, label } : g)));
  const addGroup = () => setGroups([...draft.groups, { key: newGroupKey(draft.groups.map(g => g.key)), label: 'Nhóm mới', icon: navGroups[0].icon, custom: true, items: [] }]);
  const removeGroup = (key: string) => {
    const gone = draft.groups.find(g => g.key === key);
    if (!gone) return;
    // its functions go back to where the default menu puts them
    const rest = draft.groups.filter(g => g.key !== key).map(g => ({ ...g, items: [...g.items, ...gone.items.filter(i => homeOf.get(i.to) === g.key)] }));
    setGroups(rest);
  };
  const moveItem = (key: string, to: string, dir: -1 | 1) => {
    setGroups(draft.groups.map(g => {
      if (g.key !== key) return g;
      const visible = g.items.filter(can);
      const at = visible.findIndex(i => i.to === to); const other = visible[at + dir];
      if (!other) return g;
      return { ...g, items: swap(g.items, g.items.indexOf(visible[at]), g.items.indexOf(other)) };
    }));
  };
  const changeGroup = (item: NavItem, from: string, target: string) => {
    if (from === target) return;
    setGroups(draft.groups.map(g => g.key === from ? { ...g, items: g.items.filter(i => i.to !== item.to) } : g.key === target ? { ...g, items: [...g.items, item] } : g));
  };
  const toggleHidden = (to: string, visible: boolean) => setDraft(d => ({ ...d, hidden: visible ? d.hidden.filter(h => h !== to) : [...d.hidden, to] }));

  const save = async () => {
    setErr(undefined);
    if (draft.groups.some(g => g.custom && !g.label.trim())) { setErr('Đặt tên cho các nhóm bạn đã thêm.'); return; }
    setBusy(true);
    try { await saveLayout(toLayout(draft.groups, draft.hidden)); setTouched(false); toast.success('Đã lưu menu của bạn.'); }
    catch (x) { setErr(x instanceof HttpError ? x.message : 'Không lưu được menu. Thử lại sau.'); }
    finally { setBusy(false); }
  };
  const reset = async () => {
    setConfirmReset(false); setErr(undefined); setBusy(true);
    try { await resetLayout(); setTouched(false); setDraftState(fromLayout(null)); toast.success('Đã khôi phục menu mặc định.'); }
    catch (x) { setErr(x instanceof HttpError ? x.message : 'Không khôi phục được. Thử lại sau.'); }
    finally { setBusy(false); }
  };

  return (
    <>
      <PageHeader title="Tùy chỉnh menu"
        subtitle="Sắp xếp nhóm và chức năng theo cách bạn làm việc. Menu lưu theo tài khoản, dùng chung trên máy tính và điện thoại; quyền truy cập không thay đổi."
        actions={<>
          <Button variant="secondary" icon={<FolderPlus className="h-4 w-4" />} onClick={addGroup} disabled={draft.groups.length >= MAX_GROUPS}>Thêm nhóm</Button>
          <Button variant="secondary" icon={<RotateCcw className="h-4 w-4" />} onClick={() => setConfirmReset(true)} disabled={busy || !layout}>Khôi phục mặc định</Button>
          <Button variant="ghost" icon={<Undo2 className="h-4 w-4" />} onClick={() => { setDraftState(fromLayout(layout)); setTouched(false); setErr(undefined); }} disabled={!dirty || busy}>Hủy thay đổi</Button>
          <Button icon={<Save className="h-4 w-4" />} onClick={save} loading={busy} disabled={!dirty}>Lưu menu</Button>
        </>} />
      {err && <Alert tone="danger" className="mb-4">{err}</Alert>}
      {dirty && <p className="mb-4 text-sm text-ink-muted" role="status">Có thay đổi chưa lưu.</p>}

      <div className="grid gap-4 xl:grid-cols-2 [&>*]:min-w-0">
        {shown.map((g, gi) => {
          const items = g.items.filter(can);
          const headId = `menu-group-${g.key}`;
          return (
            <Card key={g.key} className="min-w-0">
              <section aria-labelledby={headId}>
                <div className="flex flex-wrap items-center gap-2 border-b border-line px-4 py-3">
                  <h2 id={headId} className="sr-only">Nhóm {g.label || g.defaultLabel}</h2>
                  <g.icon className="h-5 w-5 shrink-0 text-ink-muted" aria-hidden />
                  <input value={g.label} maxLength={MAX_LABEL} placeholder={g.defaultLabel ?? 'Tên nhóm'} onChange={e => rename(g.key, e.target.value)}
                    aria-label={`Tên nhóm ${gi + 1}`}
                    className="h-9 min-w-[10rem] flex-1 rounded-md border border-line bg-surface px-2 text-sm font-semibold outline-none focus:border-primary focus:ring-2 focus:ring-primary/30" />
                  {g.custom && <Badge tone="primary">Nhóm riêng</Badge>}
                  <div className="flex items-center gap-1">
                    <IconButton label={`Đưa nhóm ${g.label || g.defaultLabel} lên`} disabled={gi === 0} onClick={() => moveGroup(g.key, -1)}><ArrowUp className="h-4 w-4" aria-hidden /></IconButton>
                    <IconButton label={`Đưa nhóm ${g.label || g.defaultLabel} xuống`} disabled={gi === shown.length - 1} onClick={() => moveGroup(g.key, 1)}><ArrowDown className="h-4 w-4" aria-hidden /></IconButton>
                    {g.custom && <IconButton label={`Xóa nhóm ${g.label || 'mới'}`} className="text-danger" onClick={() => removeGroup(g.key)}><Trash2 className="h-4 w-4" aria-hidden /></IconButton>}
                  </div>
                </div>
                <CardBody className="p-0">
                  {items.length === 0 ? (
                    <p className="px-4 py-3 text-sm text-ink-muted">Chưa có chức năng. Dùng ô “Nhóm” ở một chức năng để chuyển vào đây.</p>
                  ) : (
                    <ul className="divide-y divide-line" aria-label={`Chức năng trong nhóm ${g.label || g.defaultLabel}`}>
                      {items.map((i, ii) => {
                        const isHidden = hidden.has(i.to);
                        return (
                          <li key={i.to} className={cx('flex flex-wrap items-center gap-2 px-4 py-2', isHidden && 'bg-slate-50')}>
                            <label className="flex min-w-0 basis-full cursor-pointer items-center gap-2 py-1 text-sm sm:basis-0 sm:flex-1">
                              <input type="checkbox" className="h-4 w-4 accent-primary" checked={!isHidden} disabled={i.to === MENU_SETTINGS} onChange={e => toggleHidden(i.to, e.target.checked)} />
                              <i.icon className={cx('h-4 w-4 shrink-0', isHidden ? 'text-ink-muted' : 'text-ink')} aria-hidden />
                              <span className={cx('min-w-0 truncate', isHidden && 'text-ink-muted line-through')}>{i.label}</span>
                              <span className="sr-only">{isHidden ? '(đang ẩn)' : '(đang hiện)'}</span>
                            </label>
                            <select value={g.key} onChange={e => changeGroup(i, g.key, e.target.value)} aria-label={`Nhóm của ${i.label}`}
                              className="h-8 min-w-0 flex-1 rounded-md border border-line bg-surface px-2 text-sm sm:max-w-[11rem] sm:flex-none">
                              {shown.map(o => <option key={o.key} value={o.key}>{o.label || o.defaultLabel}</option>)}
                            </select>
                            <IconButton label={`Đưa ${i.label} lên`} disabled={ii === 0} onClick={() => moveItem(g.key, i.to, -1)}><ArrowUp className="h-4 w-4" aria-hidden /></IconButton>
                            <IconButton label={`Đưa ${i.label} xuống`} disabled={ii === items.length - 1} onClick={() => moveItem(g.key, i.to, 1)}><ArrowDown className="h-4 w-4" aria-hidden /></IconButton>
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </CardBody>
              </section>
            </Card>
          );
        })}
      </div>

      <Modal open={confirmReset} onClose={() => setConfirmReset(false)} title="Khôi phục menu mặc định?" size="sm"
        description="Thứ tự, tên nhóm, nhóm riêng và chức năng đã ẩn sẽ trở về như ban đầu trên mọi thiết bị của bạn. Các mục đã ghim không bị ảnh hưởng."
        footer={<><Button variant="secondary" onClick={() => setConfirmReset(false)}>Không</Button><Button onClick={reset}>Khôi phục</Button></>}>
        <p className="text-sm text-ink-muted">Bạn có thể tùy chỉnh lại bất cứ lúc nào.</p>
      </Modal>
    </>
  );
}
