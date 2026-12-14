import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { addDays, dayRange, distance, fmtQty, fourDColors, fourDStatus, ifcTypeLabel, isGlobalId, parseCamera, parseViewState } from '../modules/bim/labels';
import { FiveDPanel, LinksPanel, QuantityPanel, VersionsPanel } from '../modules/bim/BimPanels';
import { bimApi } from '../services/bimApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { BimModelDetail, CostRowDto, ElementDto, MappingDto, ModelVersionDto } from '../types/bim';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const G1 = '2O2Fr$t4X7Zf8NOew3FLOH', G2 = '1hOSvn6df7F8_7GcBWlRGQ', G3 = '3xYz0123456789abcdefgh';
const version = (o: Partial<ModelVersionDto>): ModelVersionDto => ({
  id: 1, modelId: 5, versionNo: 1, documentId: 9, fileName: 'a.ifc', fileSize: 2048, ifcSchema: 'IFC4', lengthUnit: 'm', status: 'READY', entityCount: 100,
  elementCount: 14, storeyCount: 2, propertyCount: 80, warnings: [], error: null, changeNote: null, processedAt: null, createdAt: '2026-12-01T00:00:00Z',
  createdByName: 'PM', jobStatus: 'DONE', jobAttempts: 1, jobStage: null, isCurrent: true, ...o,
});
const detail = (versions: ModelVersionDto[]): BimModelDetail => ({
  model: { id: 5, projectId: 3, projectCode: 'P1', projectName: 'Dự án 1', modelCode: 'ARC', modelName: 'Kiến trúc', discipline: 'ARCHITECTURE', description: null, status: 'ACTIVE',
    currentVersionId: versions.find(v => v.isCurrent)?.id ?? null, currentVersionNo: versions.find(v => v.isCurrent)?.versionNo ?? null, elementCount: 14, versionCount: versions.length,
    latestVersionStatus: versions[0]?.status ?? null, createdAt: '2026-12-01T00:00:00Z', rowVersion: 'AA==' },
  versions, storeys: [], types: [], mappings: [], mappedElements: 0,
});
const element = (o: Partial<ElementDto>): ElementDto => ({ id: 1, expressId: 10, globalId: G2, ifcType: 'IFCCOLUMN', name: 'Cột C5', objectType: null, tag: 'C5', storeyId: 1,
  storeyName: 'Tầng 1', typeName: null, material: null, length: null, area: null, volume: 1.2, weight: null, quantity: null, mappingCount: 0, ...o });
const mapping = (o: Partial<MappingDto>): MappingDto => ({ id: 77, modelId: 5, globalId: G1, targetType: 'WBS', targetId: 4, targetCode: 'W-01', targetName: 'Cột tầng 1',
  targetStatus: null, hidden: false, status: 'ORPHANED', note: null, validFromVersionNo: 1, lastSeenVersionNo: 1, createdAt: '2026-12-01T00:00:00Z', createdByName: 'QS',
  elementName: 'Cột C4', ifcType: 'IFCCOLUMN', ...o });
const row = (key: string, label: string, o: Partial<CostRowDto> = {}): CostRowDto => ({ key, label, elementCount: 1, boqValue: null, budget: null, committed: null, actual: null, forecast: null, variance: null, ...o });

describe('BIM helpers', () => {
  it('colours 4D by the most urgent status first and never twice', () => {
    const m = fourDColors({ COMPLETED: [G1, G2], DELAYED: [G2], UNMAPPED: [G3] });
    expect(m.get(G2)).toBe(fourDStatus.DELAYED.color);
    expect(m.get(G1)).toBe(fourDStatus.COMPLETED.color);
    expect(m.get(G3)).toBe(fourDStatus.UNMAPPED.color);
    expect(m.size).toBe(3);
  });
  it('accepts only 22-character IFC GlobalIds', () => {
    expect(isGlobalId(G1)).toBe(true);
    expect(isGlobalId('abc')).toBe(false);
    expect(isGlobalId("4O2Fr$t4X7Zf8NOew3FLOH")).toBe(false); // first char 0-3 only
    expect(isGlobalId("1'; DROP TABLE x;--aaaa")).toBe(false);
  });
  it('measures distance and date ranges', () => {
    expect(distance([0, 0, 0], [3, 4, 0])).toBe(5);
    expect(dayRange('2026-01-01', '2026-01-31')).toBe(30);
    expect(dayRange('2026-02-01', '2026-01-01')).toBe(0);
    expect(addDays('2026-01-30', 3)).toBe('2026-02-02');
  });
  it('rejects malformed viewpoint data instead of restoring it', () => {
    expect(parseCamera('{"position":[1,2,3],"target":[0,0,0]}')).toEqual({ position: [1, 2, 3], target: [0, 0, 0] });
    expect(parseCamera('{"position":[1,2],"target":[0,0,0]}')).toBeNull();
    expect(parseCamera('{"position":[1,2,"x"],"target":[0,0,0]}')).toBeNull();
    expect(parseCamera('not json')).toBeNull();
    const v = parseViewState(JSON.stringify({ hidden: [G1, 'bad', 5], isolated: null, section: 'x', colorMode: '4d' }));
    expect(v).toEqual({ hidden: [G1], isolated: null, section: null, colorMode: '4d' });
    expect(parseViewState(null).hidden).toEqual([]);
    expect(parseViewState('{').colorMode).toBe('model');
  });
  it('keeps small model quantities instead of rounding them to zero', () => {
    expect(fmtQty(0.48)).toBe('0,48');
    expect(fmtQty(1234.5678)).toBe('1.234,568');
    expect(fmtQty(null)).toBe('—');
  });
  it('names IFC classes for people', () => {
    expect(ifcTypeLabel('IFCCOLUMN')).toBe('Cột');
    expect(ifcTypeLabel('IFCFLOWTERMINAL')).toBe('Flowterminal');
  });
});

describe('BIM panels', () => {
  beforeEach(() => useAuth.setState({ me: me([P.bim.view, P.bim.manage, P.bim.mappingManage]) }));
  afterEach(() => vi.restoreAllMocks());

  it('shows a failed version with its error and lets a manager retry it', async () => {
    const retry = vi.spyOn(bimApi, 'retry').mockResolvedValue(undefined as never);
    mount(<VersionsPanel detail={detail([version({ id: 2, versionNo: 2, status: 'FAILED', isCurrent: false, error: 'Tệp IFC bị cắt ngang' }), version({})])} />);
    expect(screen.getByText('Tệp IFC bị cắt ngang')).toBeInTheDocument();
    expect(screen.getByText(/Cần ít nhất hai phiên bản/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Xử lý lại/ }));
    await waitFor(() => expect(retry).toHaveBeenCalledWith(5, 2));
  });
  it('hides retry from people without the manage permission', () => {
    useAuth.setState({ me: me([P.bim.view]) });
    mount(<VersionsPanel detail={detail([version({ status: 'FAILED', error: 'x' })])} />);
    expect(screen.queryByRole('button', { name: /Xử lý lại/ })).toBeNull();
  });
  it('lists a lost link with suggestions and remaps only on the user choice', async () => {
    vi.spyOn(bimApi, 'mappings').mockResolvedValue({ items: [mapping({})], total: 1, page: 1, pageSize: 50 } as never);
    vi.spyOn(bimApi, 'orphans').mockResolvedValue([{ mapping: mapping({}), lastSeen: element({ globalId: G1, name: 'Cột C4', tag: 'C4' }), suggestions: [element({})] }]);
    const remap = vi.spyOn(bimApi, 'remap').mockResolvedValue(undefined as never);
    mount(<LinksPanel detail={detail([version({})])} />);
    expect((await screen.findAllByText(/W-01 – Cột tầng 1/)).length).toBeGreaterThan(0);
    expect(remap).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Gán lại' })).toBeDisabled(); // nothing preselected
    fireEvent.change(screen.getByLabelText('Gán lại cho cấu kiện'), { target: { value: G2 } });
    fireEvent.click(screen.getByRole('button', { name: 'Gán lại' }));
    await waitFor(() => expect(remap).toHaveBeenCalledWith(77, G2, null));
  });
  it('masks a linked record the user may not see', async () => {
    useAuth.setState({ me: me([P.bim.view]) });
    vi.spyOn(bimApi, 'mappings').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 50 } as never);
    vi.spyOn(bimApi, 'orphans').mockResolvedValue([{ mapping: mapping({ hidden: true, targetCode: null, targetName: null }), lastSeen: null, suggestions: [] }]);
    mount(<LinksPanel detail={detail([version({})])} />);
    expect(await screen.findByText('(không có quyền xem)')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Gán lại' })).toBeNull();
  });
  it('shows 5D with allocated, unallocated and the ERP total', async () => {
    vi.spyOn(bimApi, 'cost').mockResolvedValue({ projectId: 3, modelId: 5, versionId: 1, groupBy: 'STOREY', mappedElements: 4, rowsTruncated: false,
      rows: [row('1', 'Tầng 1', { committed: 60_000_000 })], allocated: row('a', 'a', { committed: 60_000_000 }), unallocated: row('u', 'u', { committed: 6_000_000 }),
      projectTotal: row('t', 't', { committed: 66_000_000 }), notes: ['Mỗi khoản chỉ tính một lần.'] });
    mount(<FiveDPanel detail={detail([version({})])} />);
    expect(await screen.findByText('Tầng 1')).toBeInTheDocument();
    expect(screen.getByText('Chưa phân bổ')).toBeInTheDocument();
    expect(screen.getByText('Tổng dự án (ERP)')).toBeInTheDocument();
    expect(screen.getByText('Mỗi khoản chỉ tính một lần.')).toBeInTheDocument();
  });
  it('flags BOQ lines where the model differs', async () => {
    vi.spyOn(bimApi, 'quantityCheck').mockResolvedValue({ modelId: 5, versionId: 1, notes: [], lines: [{ boqItemId: 1, boqNo: 'BOQ-1', itemNo: 'A.1', description: 'Bê tông cột',
      uom: 'm3', boqQuantity: 100, modelQuantity: 40, basis: 'VOLUME', differencePct: -0.6, flag: 'MODEL_LESS', elementCount: 3 }] });
    mount(<QuantityPanel detail={detail([version({})])} />);
    expect(await screen.findByText(/A.1 – Bê tông cột/)).toBeInTheDocument();
  });
});
