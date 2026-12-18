import { describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import { AdjustmentLines } from '../modules/purchasing/AdjustmentLines';
import { documentType, sourceLink, stockCountStatus } from '../utils/labels';

describe('V098 – quotation adjustments and stock count approval', () => {
  it('lists the adjustment lines carried from the awarded quotation with their total excl. VAT', () => {
    render(<AdjustmentLines currencyCode="VND" items={[
      { id: 1, lineNo: 1, adjustmentType: 'DISCOUNT', description: 'Chiết khấu theo báo giá', vatRate: 8, grossAmount: -10_000_000, amount: -9_259_259 },
      { id: 2, lineNo: 2, adjustmentType: 'SHIPPING', description: 'Chi phí vận chuyển theo báo giá', vatRate: 8, grossAmount: 1_080_000, amount: 1_000_000 },
    ]} />);
    const table = screen.getByRole('table', { name: /Điều chỉnh theo báo giá trúng/ });
    expect(within(table).getByText('Chiết khấu')).toBeInTheDocument();
    expect(within(table).getByText('Vận chuyển')).toBeInTheDocument();
    expect(within(table).getByText(/-9\.259\.259/)).toBeInTheDocument();
    expect(within(table).getByText('Cộng điều chỉnh (chưa VAT)')).toBeInTheDocument();
    expect(within(table).getByText(/-8\.259\.259/)).toBeInTheDocument();
  });

  it('renders nothing when the document has no adjustment', () => {
    const { container } = render(<AdjustmentLines currencyCode="VND" items={[]} />);
    expect(container).toBeEmptyDOMElement();
  });

  it('labels the stock count approval and links its workflow task to the count', () => {
    expect(documentType.STOCK_COUNT).toBe('Kiểm kê kho có chênh lệch');
    expect(sourceLink('STOCK_COUNT', 7)).toBe('/stock-counts/7');
    expect(stockCountStatus.PENDING_APPROVAL?.label).toBe('Chờ duyệt chênh lệch');
  });
});
