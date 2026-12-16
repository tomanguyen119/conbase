import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { UomConversionCard } from '../pages/materials/UomConversionCard';
import { materialApi } from '../services/commercialApi';
import type { MaterialCatalog, MaterialDetail, UomConversionDto } from '../types/commercial';

const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const cement = { id: 7, materialCode: 'XM01', materialName: 'Xi măng', baseUomId: 1, baseUomCode: 'KG' } as MaterialDetail;
const catalog = { uoms: [{ id: 1, uomCode: 'KG', uomName: 'Kilôgam', uomType: 'WEIGHT', isSystem: true }, { id: 9, uomCode: 'BAO', uomName: 'Bao', uomType: 'COUNT', isSystem: true }] } as MaterialCatalog;
const conv = (o: Partial<UomConversionDto>): UomConversionDto => ({ id: 1, materialId: 7, materialCode: 'XM01', materialName: 'Xi măng', fromUomId: 9, fromUomCode: 'BAO', toUomId: 1, toUomCode: 'KG', factor: 50, ...o });

afterEach(() => vi.restoreAllMocks());

describe('Unit conversions of a material', () => {
  it('lists own and shared conversions and hides the actions without manage rights', async () => {
    vi.spyOn(materialApi, 'conversions').mockResolvedValue([conv({}), conv({ id: 2, materialId: null, fromUomCode: 'TAM', factor: 12.5 })]);
    mount(<UomConversionCard m={cement} canManage={false} />);
    expect(await screen.findByText('1 BAO = 50 KG')).toBeInTheDocument();
    expect(screen.getByText('1 TAM = 12,5 KG')).toBeInTheDocument();
    expect(screen.getByText('Riêng vật tư này')).toBeInTheDocument();
    expect(screen.getByText('Dùng chung mọi vật tư')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thêm quy đổi' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Xóa quy đổi/ })).toBeNull();
  });

  it('adds a conversion into the base unit, validating the factor first', async () => {
    vi.spyOn(materialApi, 'conversions').mockResolvedValue([]);
    vi.spyOn(materialApi, 'catalog').mockResolvedValue(catalog);
    const create = vi.spyOn(materialApi, 'createConversion').mockResolvedValue(conv({}));
    mount(<UomConversionCard m={cement} canManage />);
    expect(await screen.findByText('Chưa khai báo quy đổi')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thêm quy đổi' }));
    const dlg = await screen.findByRole('dialog');
    await within(dlg).findByRole('option', { name: 'BAO – Bao' });
    // the base unit itself is not offered
    expect(within(dlg).queryByRole('option', { name: 'KG – Kilôgam' })).toBeNull();
    fireEvent.change(within(dlg).getByLabelText(/Đơn vị đặt hàng/), { target: { value: '9' } });
    fireEvent.change(within(dlg).getByLabelText(/Số KG trong 1 BAO/), { target: { value: '0' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Lưu' }));
    expect(await within(dlg).findByText('Nhập hệ số > 0.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(within(dlg).getByLabelText(/Số KG trong 1 BAO/), { target: { value: '50' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(create).toHaveBeenCalledWith({ materialId: 7, fromUomId: 9, toUomId: 1, factor: 50 }));
  });
});
