import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Building2, Eye, PackageCheck, Power, PowerOff, ShieldPlus } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { businessConfigApi } from '../../services/businessConfigApi';
import { useNav } from '../../stores/navStore';
import { disableWarning, groupChanges } from '../../modules/businessConfig/model';
import type { ModuleState, PackAction, PackPlan } from '../../types/businessConfig';
import { SitePolicyCard } from '../../modules/construction/SiteResourceCards';

const actionBadge: Record<PackAction, { tone: 'success' | 'neutral' | 'warning' | 'info'; label: string }> = {
  ADD: { tone: 'success', label: 'Thêm' }, KEEP: { tone: 'neutral', label: 'Giữ nguyên' }, BLOCKED: { tone: 'warning', label: 'Bỏ qua' }, INFO: { tone: 'info', label: 'Thông tin' },
};

function PlanTable({ plan }: { plan: PackPlan }) {
  return (
    <div className="space-y-4 px-4 pb-4 sm:px-5">
      {groupChanges(plan).map(g => (
        <section key={g.kind}>
          <h3 className="mb-1 text-sm font-semibold text-ink">{g.label}</h3>
          <ul className="divide-y divide-line rounded-lg border border-line">
            {g.items.map(c => (
              <li key={`${c.kind}:${c.key}`} className="flex flex-wrap items-center gap-2 px-3 py-2 text-sm">
                <Badge tone={actionBadge[c.action].tone}>{actionBadge[c.action].label}</Badge>
                <span className="font-medium text-ink">{c.name}</span>
                <span className="text-ink-muted">{c.key}</span>
                {c.detail && <span className="w-full text-ink-muted sm:w-auto sm:flex-1 sm:text-right">{c.detail}</span>}
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}

function PackCard() {
  const qc = useQueryClient();
  const catalog = useQuery({ queryKey: ['business-config', 'catalog'], queryFn: businessConfigApi.catalog });
  const overview = useQuery({ queryKey: ['business-config', 'overview'], queryFn: businessConfigApi.overview });
  const [selected, setSelected] = useState<string[]>([]);
  const [plan, setPlan] = useState<PackPlan>();
  const [applied, setApplied] = useState(false);
  const [busy, setBusy] = useState<'preview' | 'apply'>();
  const toggle = (code: string, on: boolean) => { setSelected(s => (on ? [...s, code] : s.filter(c => c !== code))); setPlan(undefined); setApplied(false); };
  const preview = async () => {
    setBusy('preview');
    try { setPlan(await businessConfigApi.preview(selected)); setApplied(false); } catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  const apply = async () => {
    setBusy('apply');
    try {
      const r = await businessConfigApi.apply(selected);
      setPlan(r); setApplied(true);
      toast.success(r.addCount > 0 ? `Đã thêm ${r.addCount} mục cấu hình.` : 'Không có gì cần thêm – cấu hình đã đủ.');
      void qc.invalidateQueries({ queryKey: ['business-config'] });
    } catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  if (catalog.isLoading || overview.isLoading) return <Card><PageLoader /></Card>;
  if (catalog.error || overview.error) return <Card><ErrorState error={catalog.error ?? overview.error} onRetry={() => { void catalog.refetch(); void overview.refetch(); }} /></Card>;
  const recorded = overview.data!.models;
  return (
    <Card>
      <CardHeader title="Loại hình doanh nghiệp & gói cấu hình mặc định"
        subtitle="Chọn một hoặc nhiều loại hình. Gói chỉ THÊM phần còn thiếu (vai trò mẫu, danh mục, bộ đếm số chứng từ, ghi nhận phân hệ dùng); không xóa, không sửa, không tắt gì đã có. Luôn xem trước rồi mới áp dụng."
        actions={<>
          <Button variant="secondary" icon={<Eye className="h-4 w-4" />} disabled={selected.length === 0} loading={busy === 'preview'} onClick={preview}>Xem trước</Button>
          <Button icon={<PackageCheck className="h-4 w-4" />} disabled={!plan || applied || plan.addCount === 0} loading={busy === 'apply'} onClick={apply}>Áp dụng</Button>
        </>} />
      <div className="px-4 pb-4 sm:px-5">
        <p className="mb-3 text-sm text-ink-muted">
          Đã ghi nhận cho công ty hiện tại: {recorded.length ? recorded.map(c => catalog.data!.models.find(m => m.code === c)?.name ?? c).join(', ') : 'chưa có'}.
        </p>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          {catalog.data!.models.map(m => (
            <div key={m.code} className="rounded-lg border border-line p-3">
              <Checkbox label={m.name} checked={selected.includes(m.code)} onChange={v => toggle(m.code, v)} />
              <p className="mt-1 text-xs text-ink-muted">{m.description}</p>
              {recorded.includes(m.code) && <Badge tone="info" className="mt-2">Đã ghi nhận</Badge>}
            </div>
          ))}
        </div>
        <Alert tone="info" className="mt-3">Gói cấu hình không chứa tỷ lệ, đơn giá, định mức hay mức thuế. Các căn cứ pháp lý (nếu cần) do doanh nghiệp tự nhập và xác minh.</Alert>
      </div>
      {plan && (
        <>
          <div className="px-4 pb-2 sm:px-5">
            <Alert tone={applied ? 'success' : 'info'}>
              {applied ? `Đã áp dụng: ${plan.addCount} mục được thêm.` : `Xem trước: ${plan.addCount} mục sẽ được thêm. Mục "Giữ nguyên" không bị thay đổi.`}
            </Alert>
          </div>
          <PlanTable plan={plan} />
        </>
      )}
    </Card>
  );
}

function ModulesCard() {
  const qc = useQueryClient();
  const reloadMenu = useNav(s => s.loadModuleState);
  const q = useQuery({ queryKey: ['business-config', 'modules'], queryFn: businessConfigApi.modules });
  const [scope, setScope] = useState<'TENANT' | 'COMPANY'>('TENANT');
  const [disabling, setDisabling] = useState<ModuleState>();
  const [busyKey, setBusyKey] = useState<string>();
  const refresh = () => { void qc.invalidateQueries({ queryKey: ['business-config'] }); void reloadMenu(); };
  const enable = async (m: ModuleState) => {
    setBusyKey(m.key);
    try { await businessConfigApi.setModule(m.key, true, scope); toast.success(`Đã bật "${m.name}".`); refresh(); } catch (e) { toast.error(e); } finally { setBusyKey(undefined); }
  };
  const clearOverride = async (m: ModuleState) => {
    setBusyKey(m.key);
    try { await businessConfigApi.clearCompanyOverride(m.key); toast.success('Công ty theo lại cấu hình chung.'); refresh(); } catch (e) { toast.error(e); } finally { setBusyKey(undefined); }
  };
  return (
    <Card>
      <CardHeader title="Bật / tắt phân hệ"
        subtitle="Tắt phân hệ: menu ẩn, API của phân hệ trả MODULE_DISABLED; dữ liệu giữ nguyên, bật lại là dùng tiếp. Phân hệ lõi (Quản trị, Dự án, Đối tác, Phê duyệt) luôn bật."
        actions={<Field label="Phạm vi thay đổi" className="w-56">
          <Select value={scope} onChange={e => setScope(e.target.value as 'TENANT' | 'COMPANY')}>
            <option value="TENANT">Toàn doanh nghiệp</option>
            <option value="COMPANY">Chỉ công ty hiện tại (ghi đè)</option>
          </Select>
        </Field>} />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.length
        ? <EmptyState title="Không có phân hệ" /> : (
          <ul className="divide-y divide-line">
            {q.data.map(m => (
              <li key={m.key} className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
                <div className="min-w-0 flex-1">
                  <p className="font-medium text-ink">{m.name} <span className="text-xs font-normal text-ink-muted">· {m.group}</span></p>
                  <p className="text-sm text-ink-muted">{m.description}</p>
                  {m.openDocuments > 0 && <p className="text-xs text-warning">{m.openDocuments} chứng từ đang chờ duyệt</p>}
                  {m.companyValue !== null && <p className="text-xs text-ink-muted">Công ty hiện tại đang ghi đè: {m.companyValue ? 'bật' : 'tắt'}</p>}
                </div>
                {m.isCore ? <Badge tone="primary">Lõi</Badge> : m.enabled ? <Badge tone="success">Đang bật</Badge> : <Badge tone="neutral">Đang tắt</Badge>}
                {!m.isCore && m.companyValue !== null && (
                  <Button size="sm" variant="ghost" icon={<Building2 className="h-4 w-4" />} loading={busyKey === m.key} onClick={() => clearOverride(m)}>Bỏ ghi đè</Button>
                )}
                {!m.isCore && (m.enabled
                  ? <Button size="sm" variant="secondary" icon={<PowerOff className="h-4 w-4" />} onClick={() => setDisabling(m)}>Tắt</Button>
                  : <Button size="sm" icon={<Power className="h-4 w-4" />} loading={busyKey === m.key} onClick={() => enable(m)}>Bật</Button>)}
              </li>
            ))}
          </ul>
        )}
      <ConfirmDialog open={!!disabling} onClose={() => setDisabling(undefined)} tone="danger" confirmLabel="Tắt phân hệ"
        title={`Tắt "${disabling?.name ?? ''}"${scope === 'COMPANY' ? ' cho công ty hiện tại' : ''}`}
        message={disabling ? disableWarning(disabling) : ''}
        onConfirm={async () => { await businessConfigApi.setModule(disabling!.key, false, scope); toast.success('Đã tắt phân hệ.'); refresh(); }} />
    </Card>
  );
}

function RoleTemplatesCard() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['business-config', 'role-templates'], queryFn: businessConfigApi.roleTemplates });
  const [busy, setBusy] = useState<string>();
  const create = async (code: string) => {
    setBusy(code);
    try { await businessConfigApi.createRole(code); toast.success('Đã tạo vai trò. Gán cho người dùng trong "Vai trò & quyền" / "Người dùng".'); void qc.invalidateQueries({ queryKey: ['business-config'] }); }
    catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  return (
    <Card>
      <CardHeader title="Vai trò mẫu" subtitle="Tạo vai trò từ mẫu khi cần; không gán tự động cho ai. Vai trò đã có không bị sửa. Người ngoài (CĐT, TVGS, TVTK) nên gán phạm vi “dự án được giao”." />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <ul className="divide-y divide-line">
          {(q.data ?? []).map(r => (
            <li key={r.code} className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
              <div className="min-w-0 flex-1">
                <p className="font-medium text-ink">{r.name} <span className="text-xs font-normal text-ink-muted">· {r.code}</span></p>
                <p className="text-sm text-ink-muted">{r.description}</p>
                <p className="text-xs text-ink-muted">{r.permissions.length} quyền · phạm vi gợi ý: {r.suggestedScope === 'ASSIGNED_PROJECTS' ? 'dự án được giao' : r.suggestedScope === 'COMPANY' ? 'công ty' : r.suggestedScope}</p>
              </div>
              {r.existingRoleId ? <Badge tone="success">Đã có</Badge>
                : <Button size="sm" variant="secondary" icon={<ShieldPlus className="h-4 w-4" />} loading={busy === r.code} onClick={() => create(r.code)}>Tạo vai trò</Button>}
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

/** Đợt 5 – Cấu hình doanh nghiệp (core.config.manage): loại hình + gói cấu hình, bật / tắt phân hệ, vai trò mẫu. */
export default function BusinessConfigPage() {
  return (
    <>
      <PageHeader title="Cấu hình doanh nghiệp" subtitle="Loại hình doanh nghiệp, gói cấu hình mặc định, bật / tắt phân hệ và vai trò mẫu. Mọi thay đổi được ghi nhật ký hệ thống." />
      <div className="space-y-4 sm:space-y-6">
        <PackCard />
        <ModulesCard />
        <RoleTemplatesCard />
        <SitePolicyCard />
      </div>
    </>
  );
}
