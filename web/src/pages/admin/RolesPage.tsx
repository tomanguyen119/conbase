import { useLayoutEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, Search } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Textarea, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useCan } from '../../hooks/usePermission';
import { adminApi } from '../../services/api';
import { HttpError } from '../../services/http';
import type { PermissionDto } from '../../types/api';
import { P } from '../../types/permissions';

const moduleNames: Record<string, string> = {
  core: 'Quản trị & danh mục', wf: 'Quy trình phê duyệt', doc: 'Tài liệu', prj: 'Dự án', crm: 'CRM', tnd: 'Đấu thầu', est: 'Dự toán', mat: 'Vật tư', sup: 'Nhà cung cấp',
  sub: 'Thầu phụ', pur: 'Mua hàng', ctr: 'Hợp đồng', inv: 'Kho', ops: 'Thi công', acp: 'Nghiệm thu', eqp: 'Thiết bị', fin: 'Tài chính', pay: 'Kế hoạch thanh toán', rpt: 'Báo cáo', ai: 'AI',
};
const actionNames: Record<string, string> = { view: 'Xem', create: 'Tạo', update: 'Sửa', manage: 'Quản lý', approve: 'Duyệt', upload: 'Tải lên', delete: 'Xóa', export: 'Xuất' };

function RoleEditor({ id, open, onClose, perms }: { id: number | null; open: boolean; onClose: () => void; perms: PermissionDto[] }) {
  const qc = useQueryClient();
  const canManage = useCan(P.core.roleManage);
  const detail = useQuery({ queryKey: ['role', id], queryFn: () => adminApi.role(id!), enabled: open && !!id });
  const [f, setF] = useState({ roleCode: '', roleName: '', description: '', permissions: new Set<string>() });
  const [filter, setFilter] = useState('');
  const [err, setErr] = useState<string>(); const [errors, setErrors] = useState<Record<string, string>>({}); const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    if (!id) setF({ roleCode: '', roleName: '', description: '', permissions: new Set() });
    else if (detail.data) setF({ roleCode: detail.data.roleCode, roleName: detail.data.roleName, description: detail.data.description ?? '', permissions: new Set(detail.data.permissions) });
    setErr(undefined); setErrors({});
  }, [open, id, detail.data]);
  const grouped = useMemo(() => {
    const m = new Map<string, PermissionDto[]>();
    perms.filter(p => !filter || p.permissionCode.includes(filter.toLowerCase()) || (p.description ?? '').toLowerCase().includes(filter.toLowerCase()))
      .forEach(p => m.set(p.moduleCode, [...(m.get(p.moduleCode) ?? []), p]));
    return [...m.entries()];
  }, [perms, filter]);
  const toggle = (code: string, on: boolean) => setF(s => { const n = new Set(s.permissions); if (on) n.add(code); else n.delete(code); return { ...s, permissions: n }; });
  const save = async () => {
    const er: Record<string, string> = {};
    if (!/^[A-Z0-9_.-]{1,50}$/.test(f.roleCode)) er.roleCode = 'Mã chỉ gồm chữ in hoa, số, _ - . (tối đa 50 ký tự).';
    if (!f.roleName.trim()) er.roleName = 'Nhập tên vai trò.';
    setErrors(er); if (Object.keys(er).length) return;
    setBusy(true); setErr(undefined);
    try {
      await adminApi.saveRole(id, { roleCode: f.roleCode, roleName: f.roleName.trim(), description: f.description || null, permissions: [...f.permissions] });
      qc.invalidateQueries({ queryKey: ['roles'] }); qc.invalidateQueries({ queryKey: ['role', id] }); toast.success('Đã lưu vai trò.'); onClose();
    } catch (x) { if (x instanceof HttpError) { setErrors(x.fieldErrors); setErr(x.message); } else setErr(String(x)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={id ? `Vai trò ${detail.data?.roleName ?? ''}` : 'Tạo vai trò'} description={`${f.permissions.size} quyền được chọn`}
      footer={canManage && <><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {id && detail.isLoading ? <PageLoader /> : <>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        {detail.data?.isSystem && <Alert tone="info" className="mb-3">Vai trò mẫu hệ thống: có thể điều chỉnh quyền nhưng không đổi mã.</Alert>}
        <div className="grid gap-4 sm:grid-cols-3">
          <Field label="Mã vai trò" required error={errors.roleCode}><Input value={f.roleCode} disabled={!canManage || !!detail.data?.isSystem} onChange={e => setF({ ...f, roleCode: e.target.value.toUpperCase() })} /></Field>
          <Field label="Tên vai trò" required error={errors.roleName}><Input value={f.roleName} disabled={!canManage} onChange={e => setF({ ...f, roleName: e.target.value })} /></Field>
          <Field label="Mô tả"><Textarea rows={1} value={f.description} disabled={!canManage} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
        </div>
        <div className="mt-5">
          <Input leading={<Search className="h-4 w-4" />} placeholder="Lọc quyền…" aria-label="Lọc quyền" value={filter} onChange={e => setFilter(e.target.value)} className="sm:w-72" />
          <div className="mt-3 space-y-3">
            {grouped.map(([mod, list]) => {
              const all = list.every(p => f.permissions.has(p.permissionCode));
              return (
                <fieldset key={mod} className="rounded-lg border border-line">
                  <legend className="sr-only">{moduleNames[mod] ?? mod}</legend>
                  <div className="flex items-center justify-between border-b border-line bg-slate-50 px-3 py-2">
                    <span className="text-sm font-semibold">{moduleNames[mod] ?? mod} <span className="font-normal text-ink-muted">({mod})</span></span>
                    {canManage && <button type="button" className="text-xs font-medium text-primary hover:underline" onClick={() => list.forEach(p => toggle(p.permissionCode, !all))}>{all ? 'Bỏ chọn tất cả' : 'Chọn tất cả'}</button>}
                  </div>
                  <div className="grid gap-x-4 p-3 sm:grid-cols-2 lg:grid-cols-3">
                    {list.map(p => (
                      <label key={p.id} className="flex min-h-[40px] cursor-pointer items-start gap-2 py-1 text-sm">
                        <input type="checkbox" className="mt-0.5 h-4 w-4 rounded border-line text-primary" disabled={!canManage} checked={f.permissions.has(p.permissionCode)} onChange={e => toggle(p.permissionCode, e.target.checked)} />
                        <span><span className="font-medium">{actionNames[p.actionCode] ?? p.actionCode}</span> · {p.featureCode}<span className="block font-mono text-[11px] text-ink-muted">{p.permissionCode}</span></span>
                      </label>
                    ))}
                  </div>
                </fieldset>
              );
            })}
          </div>
        </div>
      </>}
    </Modal>
  );
}

export default function RolesPage() {
  const roles = useQuery({ queryKey: ['roles'], queryFn: adminApi.roles });
  const perms = useQuery({ queryKey: ['permissions'], queryFn: adminApi.permissions, staleTime: 10 * 60_000 });
  const canManage = useCan(P.core.roleManage);
  const [edit, setEdit] = useState<{ id: number | null } | null>(null);
  if (roles.isLoading) return <PageLoader />;
  if (roles.error) return <ErrorState error={roles.error} onRetry={() => roles.refetch()} />;
  return (
    <>
      <PageHeader title="Vai trò & quyền" subtitle="Quyền chi tiết theo chức năng; phạm vi dữ liệu được gán khi phân vai trò cho người dùng. Mọi API đều kiểm tra lại quyền."
        actions={canManage && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setEdit({ id: null })}>Tạo vai trò</Button>} />
      <Card>
        <CardHeader title={`${roles.data!.length} vai trò`} />
        {roles.data!.length === 0 ? <EmptyState title="Chưa có vai trò" /> : (
          <ul className="divide-y divide-line">
            {roles.data!.map(r => (
              <li key={r.id}>
                <button type="button" onClick={() => setEdit({ id: r.id })} className={cx('flex w-full flex-col gap-1 px-4 py-3 text-left hover:bg-slate-50 sm:flex-row sm:items-center sm:gap-4 sm:px-5')}>
                  <div className="min-w-0 flex-1"><p className="font-medium">{r.roleName} {r.isSystem && <Badge tone="info" className="ml-1">Mẫu hệ thống</Badge>}</p><p className="text-xs text-ink-muted">{r.roleCode}{r.description ? ` · ${r.description}` : ''}</p></div>
                  <div className="flex gap-2 text-xs text-ink-muted"><Badge>{r.permissionCount} quyền</Badge><Badge>{r.assignmentCount} phân công</Badge></div>
                </button>
              </li>
            ))}
          </ul>
        )}
      </Card>
      <RoleEditor id={edit?.id ?? null} open={!!edit} onClose={() => setEdit(null)} perms={perms.data ?? []} />
    </>
  );
}
