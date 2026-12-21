import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import LegalDocsPage from '../pages/estimation/library/LegalDocsPage';
import NormLookupPage from '../pages/estimation/library/NormLookupPage';
import { NormSetDetailPage } from '../pages/estimation/library/NormSetPages';
import { ImportDialog, numOrNull, PublishDialog } from '../modules/estimation/library/LibraryShared';
import { NormDialog } from '../modules/estimation/library/NormDialogs';
import { groupOfPath, navGroups, routeTitles } from '../layouts/navigation';
import { estLibraryApi } from '../services/estLibraryApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { LegalDocDto, NormDto, NormSetDto } from '../types/estLibrary';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const wrap = (ui: ReactNode, path = '/', route = '/') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={ui} /></Routes></MemoryRouter></QueryClientProvider>);
};
const legal = (p: Partial<LegalDocDto> = {}): LegalDocDto => ({
  id: 1, docNo: '12/2021/TT-BXD', title: 'Định mức xây dựng', docKind: 'CIRCULAR', issuer: 'Bộ Xây dựng', province: null, issuedDate: '2021-08-31', effectiveFrom: '2021-10-15',
  effectiveTo: null, replacedById: null, replacedByNo: null, amendsId: null, amendsNo: null, amendedBy: [], documentId: null, documentName: null, note: null, isVerified: false,
  verifiedByName: null, verifiedAt: null, verificationNote: null, validity: 'EFFECTIVE', validityDate: '2026-12-18', usable: true, rowVersion: 'AA==', usedBy: 0, ...p,
});
const normSet = (p: Partial<NormSetDto> = {}): NormSetDto => ({
  id: 5, setCode: 'DM-GOV', setName: 'Định mức Nhà nước', sourceType: 'GOVERNMENT', legalDocumentId: 1, legalDocNo: '12/2021/TT-BXD', legalValidity: 'EFFECTIVE',
  versionLabel: null, province: null, effectiveFrom: '2021-10-15', effectiveTo: null, parentSetId: null, parentSetCode: null, projectId: null, projectCode: null, description: null,
  status: 'PUBLISHED', legalOverrideReason: null, publishedAt: '2026-01-01', publishedByName: 'A', norms: 1, components: 2, editable: false, rowVersion: 'AA==', createdAt: '2026-01-01', ...p,
});
const norm = (p: Partial<NormDto> = {}): NormDto => ({
  id: 9, normSetId: 5, setCode: 'DM-GOV', sourceType: 'GOVERNMENT', setStatus: 'PUBLISHED', normCode: 'AF.11111', workName: 'Bê tông lót móng', uomText: 'm3', uomId: null,
  chapter: 'AF', workContent: null, techNote: null, sourceNormId: null, sourceSetCode: null, editable: false,
  components: [{ id: 1, resourceId: 3, resourceCode: 'VL001', resourceName: 'Xi măng', resourceType: 'MATERIAL', uomText: 'kg', componentType: 'MATERIAL', consumption: 230,
    sortOrder: 1, note: null, sourceConsumption: null }], ...p,
});

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('estimating library – navigation', () => {
  it('has its own menu group of at most 10 items with titles for every path', () => {
    const g = navGroups.find(x => x.key === 'estimation')!;
    expect(g.label).toBe('Thư viện dự toán');
    expect(g.items.length).toBeLessThanOrEqual(10);
    // library pages need est.library.view; the cost summary templates (V077) are read by whoever reads estimates
    expect(g.items.every(i => i.perms?.includes(i.to === '/est-calc-templates' ? P.est.boqView : P.est.libraryView))).toBe(true);
    expect(groupOfPath('/est-library/norm-sets/5')).toBe('estimation');
    for (const k of ['est-library', 'norm-lookup', 'norm-sets', 'price-sets', 'legal-docs']) expect(routeTitles[k]).toBeTruthy();
    expect(navGroups.find(x => x.key === 'projects')!.items.length).toBeLessThanOrEqual(10);
  });

  it('numOrNull reads comma decimals and flags garbage', () => {
    expect(numOrNull('')).toBeNull();
    expect(numOrNull('12,5')).toBe(12.5);
    expect(Number.isNaN(numOrNull('abc'))).toBe(true);
  });
});

describe('legal documents', () => {
  it('shows computed validity and offers verification only with est.legal.verify', async () => {
    vi.spyOn(estLibraryApi, 'legalDocs').mockResolvedValue([legal(), legal({ id: 2, docNo: '09/2019/TT-BXD', validity: 'REPLACED', isVerified: true, usedBy: 1 })]);
    useAuth.setState({ me: me([P.est.libraryView, P.est.libraryManage]) });
    wrap(<LegalDocsPage />);
    expect((await screen.findAllByText('Đã bị thay thế')).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: /Xác nhận hiệu lực 12\/2021/ })).toBeNull();
    expect(screen.getByRole('button', { name: 'Xóa 12/2021/TT-BXD' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Xóa 09/2019/TT-BXD' })).toBeNull(); // in use
  });

  it('a verifier confirms with the row version', async () => {
    vi.spyOn(estLibraryApi, 'legalDocs').mockResolvedValue([legal()]);
    const verify = vi.spyOn(estLibraryApi, 'verifyLegal').mockResolvedValue(legal({ isVerified: true }));
    useAuth.setState({ me: me([P.est.libraryView, P.est.legalVerify]) });
    wrap(<LegalDocsPage />);
    fireEvent.click(await screen.findByRole('button', { name: /Xác nhận hiệu lực 12\/2021/ }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Xác nhận' }));
    await waitFor(() => expect(verify).toHaveBeenCalledWith(1, null, 'AA=='));
  });
});

describe('norm books', () => {
  it('a published official book is read-only: no import, no add, no edit', async () => {
    vi.spyOn(estLibraryApi, 'normSet').mockResolvedValue(normSet());
    vi.spyOn(estLibraryApi, 'chapters').mockResolvedValue(['AF']);
    vi.spyOn(estLibraryApi, 'norms').mockResolvedValue({ items: [{ id: 9, normCode: 'AF.11111', workName: 'Bê tông lót móng', uomText: 'm3', chapter: 'AF', components: 1, sourceNormId: null, changed: false }], page: 1, pageSize: 50, total: 1 });
    useAuth.setState({ me: me([P.est.libraryView, P.est.libraryManage]) });
    wrap(<NormSetDetailPage />, '/est-library/norm-sets/5', '/est-library/norm-sets/:id');
    expect(await screen.findByText(/chỉ xem/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Nhập tệp' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Thêm định mức' })).toBeNull();
    expect(screen.getByRole('button', { name: 'Ngừng áp dụng' })).toBeTruthy();
  });

  it('the norm dialog of a read-only book shows components without inputs', async () => {
    vi.spyOn(estLibraryApi, 'norm').mockResolvedValue(norm());
    const qc = new QueryClient();
    render(<QueryClientProvider client={qc}><NormDialog open setId={5} normId={9} editable onClose={() => undefined} onSaved={() => undefined} /></QueryClientProvider>);
    expect(await screen.findByText(/VL001 – Xi măng/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Lưu' })).toBeNull();
    expect(screen.queryByLabelText('Hao phí dòng 1')).toBeNull();
  });

  it('an editable norm posts its components and rejects a negative consumption', async () => {
    vi.spyOn(estLibraryApi, 'norm').mockResolvedValue(norm({ editable: true, setStatus: 'DRAFT', sourceType: 'ENTERPRISE' }));
    const upd = vi.spyOn(estLibraryApi, 'updateNorm').mockResolvedValue(norm());
    const qc = new QueryClient();
    render(<QueryClientProvider client={qc}><NormDialog open setId={5} normId={9} editable onClose={() => undefined} onSaved={() => undefined} /></QueryClientProvider>);
    const qty = await screen.findByLabelText('Hao phí dòng 1');
    fireEvent.change(qty, { target: { value: '-1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText(/không âm/)).toBeTruthy();
    fireEvent.change(qty, { target: { value: '235,5' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(upd).toHaveBeenCalledWith(9, expect.objectContaining({ normCode: 'AF.11111', components: [{ resourceId: 3, componentType: 'MATERIAL', consumption: 235.5, note: null }] })));
  });

  it('D4-01: the enterprise declares a wastage rate for a material component (empty by default, 0–100 %)', async () => {
    vi.spyOn(estLibraryApi, 'norm').mockResolvedValue(norm({ editable: true, setStatus: 'DRAFT', sourceType: 'ENTERPRISE' }));
    const upd = vi.spyOn(estLibraryApi, 'updateNorm').mockResolvedValue(norm());
    const qc = new QueryClient();
    render(<QueryClientProvider client={qc}><NormDialog open setId={5} normId={9} editable onClose={() => undefined} onSaved={() => undefined} /></QueryClientProvider>);
    const w = await screen.findByLabelText('Hao hụt dòng 1');
    expect((w as HTMLInputElement).value).toBe('');
    fireEvent.change(w, { target: { value: '150' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText(/tỷ lệ hao hụt từ 0 đến 100%/)).toBeTruthy();
    fireEvent.change(w, { target: { value: '2,5' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(upd).toHaveBeenCalledWith(9, expect.objectContaining({ components: [expect.objectContaining({ resourceId: 3, wastagePct: 2.5 })] })));
  });
});

describe('publish and import', () => {
  it('asks for a reason when the legal document is not in force, then retries with it', async () => {
    const publish = vi.fn()
      .mockRejectedValueOnce(new HttpError(422, { code: 'LEGAL_NOT_EFFECTIVE', message: 'Văn bản X Hết hiệu lực' }))
      .mockResolvedValueOnce(undefined);
    render(<PublishDialog open title="Phát hành" onClose={() => undefined} publish={publish} />);
    fireEvent.click(screen.getByRole('button', { name: 'Phát hành' }));
    expect(await screen.findByText('Văn bản X Hết hiệu lực')).toBeTruthy();
    fireEvent.change(screen.getByLabelText(/Lý do vẫn phát hành/), { target: { value: 'ngắn' } });
    fireEvent.click(screen.getByRole('button', { name: 'Vẫn phát hành' }));
    expect(await screen.findByText(/ít nhất 10 ký tự/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText(/Lý do vẫn phát hành/), { target: { value: 'Hợp đồng ký trước ngày hết hiệu lực' } });
    fireEvent.click(screen.getByRole('button', { name: 'Vẫn phát hành' }));
    await waitFor(() => expect(publish).toHaveBeenLastCalledWith('Hợp đồng ký trước ngày hết hiệu lực'));
  });

  it('import: preview errors block the import; a clean preview imports', async () => {
    const preview = vi.fn()
      .mockResolvedValueOnce({ fileName: 'a.xlsx', rows: 3, norms: 1, components: 2, prices: 0, newNorms: 1, replacedNorms: 0, existingResources: 2, newResources: [], errors: [{ row: 4, message: 'Hao phí không hợp lệ' }], notes: [] })
      .mockResolvedValueOnce({ fileName: 'a.xlsx', rows: 3, norms: 1, components: 2, prices: 0, newNorms: 1, replacedNorms: 0, existingResources: 2, newResources: [], errors: [], notes: [] });
    const commit = vi.fn().mockResolvedValue({ norms: 1, components: 2, prices: 0, createdResources: 0, newNorms: 1, replacedNorms: 0 });
    const done = vi.fn();
    const { container } = render(<ImportDialog open kind="norms" onClose={() => undefined} preview={preview} commit={commit} onDone={done} />);
    const file = new File(['x'], 'a.xlsx');
    fireEvent.change(container.ownerDocument.querySelector('input[type=file]')!, { target: { files: [file] } });
    fireEvent.click(screen.getByRole('button', { name: 'Xem trước' }));
    expect(await screen.findByText(/Dòng 4: Hao phí không hợp lệ/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Nhập' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Xem trước' }));
    expect(await screen.findByText(/Tệp hợp lệ/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Nhập' }));
    await waitFor(() => expect(commit).toHaveBeenCalledWith(file, true, undefined));
    expect(done).toHaveBeenCalled();
  });
});

describe('lookup', () => {
  it('searches after 2 characters and shows approximate score', async () => {
    vi.spyOn(estLibraryApi, 'normSets').mockResolvedValue({ items: [normSet()], page: 1, pageSize: 200, total: 1 });
    const search = vi.spyOn(estLibraryApi, 'search').mockResolvedValue([{ normId: 9, normSetId: 5, setCode: 'DM-GOV', setName: 'Định mức Nhà nước', sourceType: 'GOVERNMENT',
      setStatus: 'PUBLISHED', normCode: 'AF.11111', workName: 'Bê tông lót móng', uomText: 'm3', chapter: 'AF', score: 0.62, match: 'APPROXIMATE' }]);
    wrap(<NormLookupPage />);
    fireEvent.change(screen.getByLabelText('Từ khóa tra cứu định mức'), { target: { value: 'be tong lot' } });
    expect(await screen.findByText('Gần đúng 62%')).toBeTruthy();
    expect(search).toHaveBeenCalledWith('be tong lot', [], false, 50);
  });
});
