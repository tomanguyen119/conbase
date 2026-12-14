import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, ErrorState, Field, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { aiosApi } from '../../services/aiosApi';
import { autonomyApi } from '../../services/unifiedApi';
import { P } from '../../types/permissions';
import type { AgentListItem } from '../../types/aios';
import type { AutonomyPolicyDto, ExecutionLevel } from '../../types/unified';
import { ruleProblem, specLevel } from './labels';
import { fmtDateTime } from '../../utils/format';
import { domains as domainNames, levelInfo } from '../aios/labels';

const levels: ExecutionLevel[] = ['OBSERVE', 'RECOMMEND', 'PROPOSE', 'EXECUTE'];
function RuleDialog({ agents, domainList, onClose, onSaved }: { agents: AgentListItem[]; domainList: string[]; onClose: () => void; onSaved: () => void }) {
  const [agentId, setAgentId] = useState('');
  const [domain, setDomain] = useState('');
  const [tool, setTool] = useState('');
  const [level, setLevel] = useState<ExecutionLevel>('OBSERVE');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [tried, setTried] = useState(false);
  const tools = useQuery({ queryKey: ['aios-tools'], queryFn: aiosApi.tools, staleTime: 5 * 60_000 });
  const problem = ruleProblem(agentId, domain, tool);
  const save = async () => {
    setTried(true);
    if (problem) return;
    setBusy(true);
    try {
      await autonomyApi.create({ agentId: agentId ? Number(agentId) : null, domain: domain || null, toolCode: tool.trim() || null, maxLevel: level, note: note.trim() || null });
      toast.success('Đã thêm giới hạn mức tự chủ.');
      onSaved();
    } catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Thêm giới hạn mức tự chủ" description="Giới hạn chỉ hạ mức thực thi, không bao giờ nâng. Ô để trống nghĩa là áp dụng cho tất cả."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="space-y-3">
        <Field label="Agent"><Select value={agentId} onChange={e => setAgentId(e.target.value)}><option value="">Tất cả agent</option>{agents.map(a => <option key={a.id} value={a.id}>{a.agentCode} · {a.agentName}</option>)}</Select></Field>
        <Field label="Lĩnh vực nghiệp vụ"><Select value={domain} onChange={e => setDomain(e.target.value)}><option value="">Tất cả lĩnh vực</option>{domainList.map(d => <option key={d} value={d}>{domainNames[d] ?? d}</option>)}</Select></Field>
        <Field label="Công cụ"><Select value={tool} onChange={e => setTool(e.target.value)}><option value="">Tất cả công cụ</option>{tools.data?.map(t => <option key={t.toolCode} value={t.toolCode}>{t.toolCode} · {t.toolName}</option>)}</Select></Field>
        <Field label="Mức tối đa" required><Select value={level} onChange={e => setLevel(e.target.value as ExecutionLevel)}>{levels.map(l => <option key={l} value={l}>{levelInfo[l].label} ({specLevel[l]})</option>)}</Select></Field>
        <Field label="Ghi chú"><Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={500} rows={2} /></Field>
        {tried && problem && <Alert tone="danger">{problem}</Alert>}
      </div>
    </Modal>
  );
}

/** AI Command Center tab: the tenant's autonomy matrix. The effective level of a tool call is the lowest of the agent's level and every matching rule. */
export function AutonomyTab({ agents }: { agents: AgentListItem[] }) {
  const qc = useQueryClient();
  const canManage = useCan(P.ai.agentManage);
  const [inactive, setInactive] = useState(false);
  const [adding, setAdding] = useState(false);
  const list = useQuery({ queryKey: ['autonomy', inactive], queryFn: () => autonomyApi.list(inactive) });
  const dom = useQuery({ queryKey: ['autonomy-domains'], queryFn: autonomyApi.domains, staleTime: Infinity });
  const refresh = () => qc.invalidateQueries({ queryKey: ['autonomy'] });
  const off = async (r: AutonomyPolicyDto) => { try { await autonomyApi.deactivate(r.id, r.rowVersion); toast.success('Đã ngừng áp dụng giới hạn.'); refresh(); } catch (e) { toast.error(e); } };
  return (
    <Card>
      <CardHeader title="Ma trận mức tự chủ" subtitle="Giới hạn mức thực thi theo agent, lĩnh vực và công cụ. Phê duyệt giao dịch tài chính, ký hợp đồng, chuyển tiền và quyết định an toàn luôn cần người – ở mọi mức."
        actions={canManage ? <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setAdding(true)}>Thêm giới hạn</Button> : undefined} />
      <div className="px-4 pb-3 sm:px-5"><Checkbox label="Hiện cả giới hạn đã ngừng" checked={inactive} onChange={setInactive} /></div>
      {list.isLoading ? <PageLoader /> : list.error || !list.data ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : list.data.length === 0
        ? <p className="px-4 pb-4 text-sm text-ink-muted sm:px-5">Chưa có giới hạn nào – mỗi agent chạy theo mức thực thi của chính nó.</p> : (
          <ul className="divide-y divide-line" data-testid="autonomy-list">
            {list.data.map(r => (
              <li key={r.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2 sm:px-5">
                <div className="text-sm">
                  <span className="font-medium">{r.agentCode ?? 'Tất cả agent'}</span> · {r.domain ? domainNames[r.domain] ?? r.domain : 'mọi lĩnh vực'} · {r.toolCode ?? 'mọi công cụ'}
                  {' → '}<Badge tone={levelInfo[r.maxLevel].tone}>{levelInfo[r.maxLevel].label}</Badge>
                  {!r.isActive && <Badge tone="neutral" className="ml-1">Đã ngừng</Badge>}
                  <span className="block text-xs text-ink-muted">{r.note ? `${r.note} · ` : ''}{r.createdByName ?? ''} {fmtDateTime(r.createdAt)}</span>
                </div>
                {canManage && r.isActive && <Button size="sm" variant="secondary" onClick={() => off(r)}>Ngừng áp dụng</Button>}
              </li>))}
          </ul>)}
      {adding && <RuleDialog agents={agents} domainList={dom.data ?? []} onClose={() => setAdding(false)} onSaved={() => { setAdding(false); refresh(); }} />}
    </Card>
  );
}
