import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ActivityDetailDialog, ActivityDialog, ActivityTable, DashboardView } from '../modules/carbon/CarbonViews';
import { ProjectCarbonTab } from '../modules/carbon/ProjectCarbonTab';
import { fmtCo2 } from '../modules/carbon/labels';
import { carbonApi } from '../services/carbonApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ActivityDto, CarbonCatalog, DashboardDto } from '../types/carbon';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};

const dash = (o: Partial<DashboardDto> = {}): DashboardDto => ({
  from: null, to: null, projectId: 3, projectCode: 'P1', totalKg: 2680, byScope: [{ scope: 1, emissionKg: 2680, records: 1 }],
  byCategory: [{ id: null, code: 'FUEL', name: 'Nhiên liệu', emissionKg: 2680, records: 1 }], byProject: [], byMaterial: [], byEquipment: [], bySubcontractor: [],
  monthly: [{ month: '2026-11', scope1Kg: 2680, scope2Kg: 0, scope3Kg: 0 }], grossFloorArea: null, kgPerM2: null, intensity: [],
  completeness: { total: 3, calculated: 1, notCalculated: 2, calculatedPct: 33.3, verified: 0, verifiedPct: 0, estimatedSharePct: 0, byStatus: [] },
  missingFactors: [{ activityType: 'MATERIAL', key: 'M:5', keyName: 'Thép D16', unit: 'KG', records: 2, quantity: 1500, firstDate: '2026-11-02', lastDate: '2026-11-20' }],
  missingData: [], targets: [], assumptions: ['Phát thải = dữ liệu hoạt động × hệ số phát thải.'], disclaimer: 'Số liệu nội bộ, chưa được kiểm toán.', ...o,
});

const act = (o: Partial<ActivityDto> = {}): ActivityDto => ({
  id: 10, projectId: 3, projectCode: 'P1', recordNo: 'CA-0001', activityType: 'MATERIAL', scope: 3, scopeCategory: 'S3_PURCHASED_MATERIAL', sourceType: 'STOCK_ISSUE',
  sourceId: 4, sourceRef: 'PX-0001', activityDate: '2026-11-02', periodFrom: null, periodTo: null, quantity: 1500, unit: 'KG', hours: null, materialId: 5,
  materialCode: 'THEP16', materialName: 'Thép D16', equipmentId: null, equipmentCode: null, equipmentName: null, partnerId: null, partnerName: null, fuelType: null,
  subType: null, wbsItemId: null, wbsCode: null, location: null, description: null, documentId: null, documentNo: null, dataQuality: 'MEASURED',
  calcStatus: 'MISSING_FACTOR', calcNote: 'Chưa có hệ số phát thải – chưa tính, không tính bằng 0.', factorId: null, factorCode: null, emissionKg: null,
  calculatedAt: null, verificationStatus: 'UNVERIFIED', verifiedByName: null, verifiedAt: null, status: 'ACTIVE', voidReason: null, createdAt: '2026-11-02T08:00:00',
  createdBy: null, createdByName: null, rowVersion: 'AA==', ...o,
});

const catalog: CarbonCatalog = {
  activityTypes: [{ code: 'ELECTRICITY', name: 'Điện' }, { code: 'FUEL', name: 'Nhiên liệu' }], manualTypes: ['ELECTRICITY', 'FUEL'],
  fuelTypes: [{ code: 'DIESEL', name: 'Dầu diesel' }], equipmentFuelTypes: [], boundaries: [], dataQualities: [{ code: 'ESTIMATED', name: 'Ước tính' }, { code: 'METERED', name: 'Đo đếm' }],
  units: [{ code: 'KWH', name: 'kWh' }, { code: 'L', name: 'Lít' }], scopeCategories: [], subTypes: [{ activityType: 'ELECTRICITY', subType: 'GRID', unit: 'KWH', factorCode: 'EF-GRID' }],
  materialCategories: [], disclaimer: '',
};

beforeEach(() => vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} }));
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });

describe('Carbon helpers', () => {
  it('shows a missing value as not calculated, never as zero', () => {
    expect(fmtCo2(null)).toBe('Chưa tính');
    expect(fmtCo2(undefined)).toBe('Chưa tính');
    expect(fmtCo2(0)).toBe('0 kg CO2e');
    expect(fmtCo2(2680)).toBe('2,68 t CO2e');
    expect(fmtCo2(512.5)).toBe('512,5 kg CO2e');
  });
});

describe('Carbon dashboard', () => {
  it('lists records without a factor separately and states completeness', () => {
    mount(<DashboardView d={dash()} />);
    expect(screen.getByTestId('esg-total')).toHaveTextContent('2,68 t CO2e');
    expect(screen.getByText('2 bản ghi chưa tính – không nằm trong tổng')).toBeInTheDocument();
    expect(screen.getByTestId('esg-completeness')).toHaveTextContent('đã tính');
    const missing = screen.getByTestId('esg-missing-factors');
    expect(within(missing).getByText('Thép D16')).toBeInTheDocument();
    expect(within(missing).getByText(/1\.500 KG/)).toBeInTheDocument();
    expect(screen.getByText('Số liệu nội bộ, chưa được kiểm toán.')).toBeInTheDocument();
    expect(within(screen.getByTestId('esg-assumptions')).getByText(/dữ liệu hoạt động × hệ số/)).toBeInTheDocument();
  });

  it('offers the monthly figures as a table', () => {
    mount(<DashboardView d={dash()} />);
    fireEvent.click(screen.getByRole('button', { name: /Xem dạng bảng/ }));
    const t = screen.getByTestId('esg-monthly');
    expect(within(t).getByText('2026-11')).toBeInTheDocument();
    expect(within(t).getAllByText('2,68').length).toBe(2);
  });

  it('hides the missing-factor table when everything is calculated', () => {
    mount(<DashboardView d={dash({ missingFactors: [], completeness: { ...dash().completeness, notCalculated: 0, calculated: 3, calculatedPct: 100 } })} />);
    expect(screen.queryByTestId('esg-missing-factors')).toBeNull();
    expect(screen.getByText('Tất cả bản ghi đã tính')).toBeInTheDocument();
  });
});

describe('Activity records', () => {
  it('renders a missing factor as "Chưa tính" with its status', () => {
    mount(<ActivityTable items={[act()]} onOpen={() => {}} />);
    const row = screen.getByTestId('esg-activity-CA-0001');
    expect(within(row).getByText('Chưa tính')).toBeInTheDocument();
    expect(within(row).getByText('Thiếu hệ số')).toBeInTheDocument();
    expect(within(row).queryByText(/0 kg/)).toBeNull();
  });

  it('requires evidence for metered data before calling the API', async () => {
    const create = vi.spyOn(carbonApi, 'createActivity');
    mount(<ActivityDialog open onClose={() => {}} projectId={3} catalog={catalog} onSaved={() => {}} />);
    fireEvent.change(screen.getByLabelText(/Loại chi tiết/), { target: { value: 'GRID' } });
    fireEvent.change(screen.getByLabelText(/Khối lượng/), { target: { value: '1200' } });
    fireEvent.change(screen.getByLabelText(/Mức tin cậy/), { target: { value: 'METERED' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText('Dữ liệu đo đếm / theo hóa đơn cần chứng từ.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
  });

  it('sends an estimated manual record with the normalised sub type', async () => {
    const create = vi.spyOn(carbonApi, 'createActivity').mockResolvedValue({ activity: act({ activityType: 'ELECTRICITY', sourceType: 'MANUAL', recordNo: 'CA-0002' }), history: [] });
    const saved = vi.fn();
    mount(<ActivityDialog open onClose={() => {}} projectId={3} catalog={catalog} onSaved={saved} />);
    fireEvent.change(screen.getByLabelText(/Loại chi tiết/), { target: { value: 'grid' } });
    fireEvent.change(screen.getByLabelText(/Khối lượng/), { target: { value: '1200,5' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(saved).toHaveBeenCalled());
    expect(create).toHaveBeenCalledWith(3, expect.objectContaining({ activityType: 'ELECTRICITY', subType: 'GRID', quantity: 1200.5, unit: 'KWH', dataQuality: 'ESTIMATED', documentId: null }));
  });

  it('offers verification only to verifiers and editing only for unverified manual records', () => {
    const { rerender } = render(<ActivityDetailDialog detail={{ activity: act(), history: [] }} onClose={() => {}} canManage canVerify={false} onEdit={() => {}} onChanged={() => {}} />);
    expect(screen.queryByRole('button', { name: 'Xác minh' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sửa' })).toBeNull(); // from a stock issue
    expect(screen.getByText(/không tính bằng 0/)).toBeInTheDocument();
    rerender(<ActivityDetailDialog detail={{ activity: act({ sourceType: 'MANUAL' }), history: [] }} onClose={() => {}} canManage canVerify onEdit={() => {}} onChanged={() => {}} />);
    expect(screen.getByRole('button', { name: 'Xác minh' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sửa' })).toBeInTheDocument();
    rerender(<ActivityDetailDialog detail={{ activity: act({ sourceType: 'MANUAL', verificationStatus: 'VERIFIED' }), history: [] }} onClose={() => {}} canManage canVerify onEdit={() => {}} onChanged={() => {}} />);
    expect(screen.queryByRole('button', { name: 'Xác minh' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sửa' })).toBeNull();
  });
});

describe('Project carbon tab', () => {
  beforeEach(() => {
    vi.spyOn(carbonApi, 'projectDashboard').mockResolvedValue(dash());
    vi.spyOn(carbonApi, 'activities').mockResolvedValue({ items: [act()], page: 1, pageSize: 50, total: 1 });
    vi.spyOn(carbonApi, 'catalog').mockResolvedValue(catalog);
  });

  it('hides sync and data entry from viewers', async () => {
    useAuth.setState({ me: me([P.esg.view]) });
    mount(<ProjectCarbonTab projectId={3} />);
    expect(await screen.findByTestId('esg-activity-CA-0001')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Đồng bộ chứng từ/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Nhập dữ liệu/ })).toBeNull();
  });

  it('lets activity managers sync documents', async () => {
    useAuth.setState({ me: me([P.esg.view, P.esg.activityManage]) });
    const sync = vi.spyOn(carbonApi, 'sync').mockResolvedValue({ added: 1, updated: 0, voided: 0, calculated: 0, notCalculated: 1, changed: 1 });
    mount(<ProjectCarbonTab projectId={3} />);
    fireEvent.click(await screen.findByRole('button', { name: /Đồng bộ chứng từ/ }));
    await waitFor(() => expect(sync).toHaveBeenCalledWith(3));
    expect(await screen.findByRole('button', { name: /Nhập dữ liệu/ })).toBeInTheDocument();
  });
});
