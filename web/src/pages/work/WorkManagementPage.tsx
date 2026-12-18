import { useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { AlarmClock, CalendarClock, CalendarDays, Eye, ListTodo, Plus } from 'lucide-react';
import { Badge, Button, Card, Checkbox, EmptyState, ErrorState, Input, PageLoader, Select, Tabs } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ProjectPicker } from '../../components/EntityPicker';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { useCan } from '../../hooks/usePermission';
import { workApi } from '../../services/workApi';
import { P } from '../../types/permissions';
import type { TaskCategory, TaskPriority, WorkTaskItem } from '../../types/work';
import { fmtDate, fmtPercent } from '../../utils/format';
import { categories, dueTone, memberRole, priorities, taskCategory, taskPriority } from '../../modules/work/labels';
import { GanttChart } from '../../modules/work/GanttChart';
import { TaskBoardView } from '../../modules/work/TaskBoardView';
import { TaskDetailDialog } from '../../modules/work/TaskDetailDialog';
import { TaskFormDialog } from '../../modules/work/TaskFormDialog';
import { WorkflowSettings } from '../../modules/work/WorkflowSettings';
import { WorkCalendarSettings } from '../../modules/work/WorkCalendarSettings'; // V092: tenant working calendar
import { ProjectAiView } from '../../modules/work/WorkAiPanels';
// V086 Work Management phase 3: calendar, workload, timesheet
import { CalendarView } from '../../modules/work/CalendarView';
import { WorkloadView } from '../../modules/work/WorkloadView';
import { TimesheetView } from '../../modules/work/TimesheetView';
// Work Management phase 4 (V087): templates, recurring tasks
import { TemplatesView } from '../../modules/work/TemplatesView';
import { RecurrenceView } from '../../modules/work/RecurrenceView';

const columns = (onOpen: (id: number) => void): Column<WorkTaskItem>[] => [
  { key: 'no', header: 'Mã', sortKey: 'taskNo', cell: t => <span className="whitespace-nowrap text-ink-muted">{t.taskNo}</span> },
  { key: 'title', header: 'Công việc', sortKey: 'title', cell: t => (
    <button type="button" className="text-left font-medium text-primary hover:underline" onClick={e => { e.stopPropagation(); onOpen(t.id); }}>
      {t.parentTaskId && <span className="sr-only">Việc con: </span>}{t.title}</button>) },
  { key: 'project', header: 'Dự án', cell: t => <span className="whitespace-nowrap">{t.projectCode}</span>, hideBelow: 'xl' },
  { key: 'status', header: 'Trạng thái', sortKey: 'status', cell: t => <span className="flex items-center gap-1.5"><LabelBadge map={taskCategory} status={t.category} dot /><span>{t.statusName}</span></span> },
  { key: 'priority', header: 'Ưu tiên', sortKey: 'priority', cell: t => <LabelBadge map={taskPriority} status={t.priority} /> },
  { key: 'assignee', header: 'Người thực hiện', cell: t => t.assigneeName ?? '—', hideBelow: 'lg' },
  { key: 'due', header: 'Hạn', sortKey: 'dueDate', cell: t => t.dueDate ? <Badge tone={dueTone(t.dueDate, t.category)}>{fmtDate(t.dueDate)}</Badge> : '—' },
  { key: 'progress', header: 'Tiến độ', sortKey: 'progress', align: 'right', cell: t => fmtPercent(t.progressPercent) },
];

const card = (t: WorkTaskItem) => (
  <div className="space-y-1">
    <p className="text-xs text-ink-muted">{t.taskNo} · {t.projectCode}</p>
    <p className="font-medium">{t.title}</p>
    <div className="flex flex-wrap items-center gap-1.5 text-xs">
      <LabelBadge map={taskCategory} status={t.category} /><LabelBadge map={taskPriority} status={t.priority} />
      {t.dueDate && <Badge tone={dueTone(t.dueDate, t.category)}>{fmtDate(t.dueDate)}</Badge>}
      {t.myRole && <Badge>{memberRole[t.myRole as keyof typeof memberRole] ?? t.myRole}</Badge>}
    </div>
  </div>
);

function MyWorkView({ onOpen }: { onOpen: (id: number) => void }) {
  const q = useQuery({ queryKey: ['work', 'my'], queryFn: workApi.my });
  const [filter, setFilter] = useState<'all' | 'overdue' | 'today' | 'week' | 'watching'>('all');
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const s = q.data.summary;
  const today = new Date(); const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  const end = new Date(today); end.setDate(today.getDate() + ((7 - today.getDay()) % 7));
  const items = q.data.items.filter(t => filter === 'all' ? t.myRole !== 'WATCHER' : filter === 'watching' ? t.myRole === 'WATCHER'
    : filter === 'overdue' ? t.overdue : filter === 'today' ? t.dueDate === iso(today) : !!t.dueDate && t.dueDate > iso(today) && t.dueDate <= iso(end));
  const pick = (f: typeof filter) => () => setFilter(f);
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <button type="button" onClick={pick('all')} className="text-left" aria-pressed={filter === 'all'}><StatCard label="Đang mở" value={s.open} icon={<ListTodo className="h-5 w-5" />} /></button>
        <button type="button" onClick={pick('overdue')} className="text-left" aria-pressed={filter === 'overdue'}><StatCard label="Quá hạn" value={s.overdue} tone="danger" icon={<AlarmClock className="h-5 w-5" />} /></button>
        <button type="button" onClick={pick('today')} className="text-left" aria-pressed={filter === 'today'}><StatCard label="Đến hạn hôm nay" value={s.dueToday} tone="warning" icon={<CalendarClock className="h-5 w-5" />} /></button>
        <button type="button" onClick={pick('week')} className="text-left" aria-pressed={filter === 'week'}><StatCard label="Đến hạn tuần này" value={s.dueThisWeek} tone="info" icon={<CalendarDays className="h-5 w-5" />} /></button>
        <button type="button" onClick={pick('watching')} className="text-left" aria-pressed={filter === 'watching'}><StatCard label="Đang theo dõi" value={s.watching} tone="success" icon={<Eye className="h-5 w-5" />} /></button>
      </div>
      {items.length === 0 ? <EmptyState title="Không có công việc" description="Không có công việc nào khớp với mục đã chọn." /> : (
        <ul className="divide-y divide-line rounded-card border border-line bg-surface">
          {items.map(t => (
            <li key={t.id}>
              <button type="button" onClick={() => onOpen(t.id)} className="flex w-full flex-col gap-1 px-4 py-3 text-left hover:bg-slate-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary sm:flex-row sm:items-center sm:justify-between">
                <span className="min-w-0"><span className="block text-xs text-ink-muted">{t.taskNo} · {t.projectCode} – {t.projectName}</span><span className="block font-medium">{t.title}</span></span>
                <span className="flex shrink-0 flex-wrap items-center gap-1.5 text-xs">
                  <Badge>{memberRole[t.myRole as keyof typeof memberRole] ?? '—'}</Badge><LabelBadge map={taskPriority} status={t.priority} />
                  <span>{t.statusName}</span>
                  {t.dueDate && <Badge tone={dueTone(t.dueDate, t.category)}>{fmtDate(t.dueDate)}</Badge>}
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

function ListView({ onOpen }: { onOpen: (id: number) => void }) {
  const [search, setSearch] = useState(''); const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [category, setCategory] = useState<TaskCategory | ''>(''); const [priority, setPriority] = useState<TaskPriority | ''>('');
  const [overdue, setOverdue] = useState(false); const [mine, setMine] = useState(false); const [openOnly, setOpenOnly] = useState(true);
  const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20); const [sort, setSort] = useState<string>(); const [desc, setDesc] = useState(false);
  const params = { search: search || undefined, projectId: project.id ?? undefined, category: category || undefined, priority: priority || undefined,
    overdue: overdue || undefined, mine: mine || undefined, openOnly: openOnly || undefined, page, pageSize, sort, desc };
  const q = useQuery({ queryKey: ['work', 'list', params], queryFn: () => workApi.list(params), placeholderData: keepPreviousData });
  const reset = <T,>(set: (v: T) => void) => (v: T) => { set(v); setPage(1); };
  return (
    <div className="space-y-3">
      <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
        <Input aria-label="Tìm công việc" placeholder="Tìm theo mã, tên, dự án…" value={search} onChange={e => reset(setSearch)(e.target.value)} />
        <ProjectPicker value={project.id} valueLabel={project.label} placeholder="Mọi dự án" onChange={(id, label) => reset(setProject)({ id, label })} />
        <Select aria-label="Nhóm trạng thái" value={category} onChange={e => reset(setCategory)(e.target.value as TaskCategory | '')}>
          <option value="">Mọi trạng thái</option>{categories.map(c => <option key={c} value={c}>{taskCategory[c].label}</option>)}
        </Select>
        <Select aria-label="Mức ưu tiên" value={priority} onChange={e => reset(setPriority)(e.target.value as TaskPriority | '')}>
          <option value="">Mọi mức ưu tiên</option>{priorities.map(p => <option key={p} value={p}>{taskPriority[p].label}</option>)}
        </Select>
      </div>
      <div className="flex flex-wrap gap-4">
        <Checkbox label="Chỉ việc đang mở" checked={openOnly} onChange={reset(setOpenOnly)} />
        <Checkbox label="Quá hạn" checked={overdue} onChange={reset(setOverdue)} />
        <Checkbox label="Việc tôi tham gia" checked={mine} onChange={reset(setMine)} />
      </div>
      <DataTable caption="Danh sách công việc" columns={columns(onOpen)} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()}
        rowKey={t => t.id} onRowClick={t => onOpen(t.id)} mobileCard={card} sort={sort} desc={desc}
        onSort={k => { if (sort === k) setDesc(d => !d); else { setSort(k); setDesc(false); } setPage(1); }}
        onPage={setPage} onPageSize={s => { setPageSize(s); setPage(1); }}
        empty={<EmptyState title="Chưa có công việc" description="Không có công việc nào khớp bộ lọc." />} />
    </div>
  );
}

/** A project chosen in the URL (?project=ID), shared by the Kanban and Gantt tabs. */
function ProjectTab({ hint, children }: { hint: string; children: (projectId: number) => ReactNode }) {
  const [sp, setSp] = useSearchParams();
  const pid = Number(sp.get('project')) || null;
  const [label, setLabel] = useState<string | null>(null);
  // same query (and cache entry) as the board itself: a link to ?project=ID shows the project's name, not its id
  const board = useQuery({ queryKey: ['work', 'board', pid], queryFn: () => workApi.board(pid!), enabled: !!pid });
  return (
    <div className="space-y-3">
      <div className="max-w-md"><ProjectPicker value={pid} valueLabel={label ?? board.data?.projectLabel ?? null} placeholder="Chọn dự án"
        onChange={(id, l) => { setLabel(l); setSp(s => { if (id) s.set('project', String(id)); else s.delete('project'); return s; }, { replace: true }); }} /></div>
      {pid ? children(pid) : <Card className="p-6"><EmptyState title="Chọn một dự án" description={hint} /></Card>}
    </div>
  );
}

/** CONBASE Work Management – my work, the task list, the Kanban board of a project and (for administrators) the status workflow. */
export function WorkManagementPage() {
  const [sp, setSp] = useSearchParams();
  const canManage = useCan(P.work.manage);
  const canConfig = useCan(P.work.config);
  const canAi = useCan(P.ai.use); // phase 5: AI drafts
  const [creating, setCreating] = useState(false);
  // V086: + calendar, workload, timesheet (the timesheet tab needs one of prj.time.log/view/manage)
  const canTime = useCan(P.workTime.log, P.workTime.view, P.workTime.manage);
  const canReports = useCan(P.rpt.view, P.rpt.manage, P.rpt.dashboardManage); // V087: reports live in Report Studio
  const tabs = [{ key: 'my', label: 'Việc của tôi' }, { key: 'list', label: 'Danh sách' }, { key: 'board', label: 'Kanban' }, { key: 'gantt', label: 'Gantt' },
    { key: 'calendar', label: 'Lịch' }, { key: 'workload', label: 'Tải công việc' }, ...(canTime ? [{ key: 'timesheet', label: 'Bảng giờ công' }] : []),
    ...(canManage || canConfig ? [{ key: 'templates', label: 'Mẫu công việc' }] : []), { key: 'recurring', label: 'Lặp lại' },
    ...(canAi ? [{ key: 'ai', label: 'Trợ lý AI' }] : []), ...(canConfig ? [{ key: 'settings', label: 'Quy trình' }] : [])];
  const requested = sp.get('view') ?? 'my';
  const view = tabs.some(t => t.key === requested) ? requested : 'my';
  const taskId = Number(sp.get('task')) || null;
  const open = (id: number) => setSp(s => { s.set('task', String(id)); return s; });
  const close = () => setSp(s => { s.delete('task'); return s; });
  return (
    <>
      <PageHeader title="Quản lý công việc" subtitle="Công việc của các dự án: giao việc, theo dõi trạng thái, phối hợp và duyệt hoàn thành."
        actions={canManage || canReports ? <>
          {canReports && <Link to="/studio/dashboards" className="inline-flex h-10 items-center rounded-lg px-4 text-sm font-medium text-primary underline-offset-2 hover:underline">Báo cáo công việc (Report Studio)</Link>}
          {canManage && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Thêm công việc</Button>}
        </> : undefined} />
      <div className="mb-4"><Tabs idPrefix="wm" label="Các mục quản lý công việc" items={tabs} value={view} onChange={k => setSp(s => { s.set('view', k); return s; }, { replace: true })} /></div>
      <div role="tabpanel" id={`wm-panel-${view}`} aria-labelledby={`wm-${view}`}>
        {view === 'my' && <MyWorkView onOpen={open} />}
        {view === 'list' && <ListView onOpen={open} />}
        {view === 'board' && <ProjectTab hint="Bảng Kanban hiển thị công việc của một dự án theo quy trình trạng thái của doanh nghiệp.">
          {pid => <TaskBoardView projectId={pid} manager={canManage} onOpen={open} />}</ProjectTab>}
        {view === 'gantt' && <ProjectTab hint="Gantt hiển thị kế hoạch, phụ thuộc, đường găng, dự báo và phiên bản kế hoạch của một dự án.">
          {pid => <GanttChart projectId={pid} onOpen={open} />}</ProjectTab>}
        {view === 'ai' && canAi && <ProjectTab hint="Trợ lý AI soạn bản nháp báo cáo tuần và rà soát kế hoạch của một dự án; bạn xem, sửa và xác nhận mới áp dụng.">
          {pid => <ProjectAiView projectId={pid} canManage={canManage} />}</ProjectTab>}
        {/* V086 */}
        {view === 'calendar' && <CalendarView onOpen={open} />}
        {view === 'workload' && <WorkloadView />}
        {view === 'timesheet' && canTime && <TimesheetView />}
        {view === 'templates' && <TemplatesView canConfig={canConfig} onOpen={open} />}
        {view === 'recurring' && <RecurrenceView canManage={canManage} onOpen={open} />}
        {view === 'settings' && canConfig && <><WorkflowSettings /><WorkCalendarSettings /></>}
      </div>
      <TaskDetailDialog taskId={taskId} onClose={close} />
      <TaskFormDialog open={creating} onClose={() => setCreating(false)} projectId={Number(sp.get('project')) || null} onSaved={t => open(t.task.id)} />
    </>
  );
}
