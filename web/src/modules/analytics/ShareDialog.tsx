import { useLayoutEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Trash2, UserRound, Users } from 'lucide-react';
import { Alert, Button, Checkbox, Field, IconButton, Input, Modal } from '../../design-system';
import { useDebounce } from '../../hooks/useDebounce';
import { HttpError } from '../../services/http';
import { analyticsApi } from '../../services/analyticsApi';
import type { ShareDto, ShareInput } from '../../types/analytics';

interface Row extends ShareInput { name: string; kind: 'user' | 'role' }

/** Share with named users or roles (view, or view + edit). Recipients still see only data inside their own permissions and scope. */
export function ShareDialog({ open, onClose, shares, onSave, what }: {
  open: boolean; onClose: () => void; shares: ShareDto[]; onSave: (s: ShareInput[]) => Promise<unknown>; what: string;
}) {
  const [rows, setRows] = useState<Row[]>([]);
  const [search, setSearch] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const term = useDebounce(search);
  const targets = useQuery({ queryKey: ['share-targets', term], queryFn: () => analyticsApi.shareTargets(term || undefined), enabled: open });
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined); setSearch('');
    setRows(shares.map(s => ({ userId: s.userId, roleId: s.roleId, canEdit: s.canEdit, name: s.userName ?? s.roleName ?? '', kind: s.userId ? 'user' : 'role' })));
  }, [open, shares]);
  const has = (kind: 'user' | 'role', id: number) => rows.some(r => (kind === 'user' ? r.userId : r.roleId) === id);
  const add = (kind: 'user' | 'role', id: number, name: string) => {
    if (!has(kind, id)) setRows([...rows, { userId: kind === 'user' ? id : null, roleId: kind === 'role' ? id : null, canEdit: false, name, kind }]);
  };
  const save = async () => {
    setBusy(true); setErr(undefined);
    try { await onSave(rows.map(({ userId, roleId, canEdit }) => ({ userId, roleId, canEdit }))); onClose(); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); }
    finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={`Chia sẻ ${what}`}
      description="Người nhận chỉ thấy dữ liệu trong phạm vi quyền của chính họ; người không có quyền xem nguồn dữ liệu sẽ không xem được nội dung."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu chia sẻ</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-5 md:grid-cols-2">
        <div>
          <Field label="Tìm người dùng hoặc vai trò"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Tên, tài khoản, vai trò…" /></Field>
          <ul className="mt-2 max-h-64 divide-y divide-line overflow-y-auto rounded-lg ring-1 ring-line" aria-label="Kết quả tìm kiếm">
            {[...(targets.data?.users ?? []).map(t => ({ ...t, kind: 'user' as const })), ...(targets.data?.roles ?? []).map(t => ({ ...t, kind: 'role' as const }))].map(t => (
              <li key={`${t.kind}${t.id}`}>
                <button type="button" disabled={has(t.kind, t.id)} onClick={() => add(t.kind, t.id, t.name)}
                  className="flex w-full items-center gap-2 px-3 py-2 text-left text-sm hover:bg-slate-50 disabled:opacity-50">
                  {t.kind === 'user' ? <UserRound className="h-4 w-4 text-ink-muted" aria-hidden /> : <Users className="h-4 w-4 text-ink-muted" aria-hidden />}
                  <span className="min-w-0 flex-1 truncate">{t.name}{t.sub && <span className="ml-1 text-ink-muted">· {t.sub}</span>}</span>
                  <span className="text-xs text-primary">{has(t.kind, t.id) ? 'Đã thêm' : 'Thêm'}</span>
                </button>
              </li>
            ))}
          </ul>
        </div>
        <div>
          <p className="mb-2 text-sm font-medium text-ink">Đang chia sẻ với ({rows.length})</p>
          {rows.length === 0 ? <p className="text-sm text-ink-muted">Chưa chia sẻ riêng cho ai.</p> : (
            <ul className="divide-y divide-line rounded-lg ring-1 ring-line">
              {rows.map((r, i) => (
                <li key={`${r.kind}${r.userId ?? r.roleId}`} className="flex items-center gap-2 px-3 py-1">
                  {r.kind === 'user' ? <UserRound className="h-4 w-4 text-ink-muted" aria-hidden /> : <Users className="h-4 w-4 text-ink-muted" aria-hidden />}
                  <span className="min-w-0 flex-1 truncate text-sm">{r.name}</span>
                  <Checkbox label="Được sửa" checked={r.canEdit} onChange={v => setRows(rows.map((x, k) => (k === i ? { ...x, canEdit: v } : x)))} />
                  <IconButton label={`Bỏ chia sẻ ${r.name}`} onClick={() => setRows(rows.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </Modal>
  );
}
