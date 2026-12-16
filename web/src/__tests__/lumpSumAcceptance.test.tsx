import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { LumpSumStages, newStage, stageLines, type Stage } from '../pages/finance/LumpSumStages';
import type { ContractDetail } from '../types/procurement';

const contract = { id: 1, currentValue: 500_000_000, lumpSumAccepted: 200_000_000, lines: [] } as unknown as ContractDetail;

function Harness({ spy }: { spy: (s: Stage[]) => void }) {
  const [stages, setStages] = useState<Stage[]>([newStage()]);
  return <LumpSumStages contract={contract} stages={stages} onChange={s => { setStages(s); spy(s); }} />;
}

describe('Lump-sum acceptance by stage', () => {
  it('turns stages into value lines and reports the first problem', () => {
    expect(stageLines([newStage()])).toBe('Nhập ít nhất một giai đoạn nghiệm thu.');
    expect(stageLines([newStage('', '100')])).toBe('Giai đoạn 1: nhập nội dung nghiệm thu.');
    expect(stageLines([newStage('Móng', '0')])).toBe('Giai đoạn 1: giá trị phải > 0.');
    expect(stageLines([newStage(' Móng ', '120000000'), newStage()])).toEqual([{ boqItemId: null, quantity: 120_000_000, note: null, description: 'Móng' }]);
  });

  it('shows what is left of the contract and warns when a stage goes past it', () => {
    const spy = vi.fn();
    render(<Harness spy={spy} />);
    expect(screen.getByText(/Hợp đồng trọn gói không có bảng khối lượng/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Giai đoạn 1'), { target: { value: 'Hoàn thiện tầng 4–6' } });
    fireEvent.change(screen.getByLabelText('Giá trị giai đoạn 1 (chưa VAT)'), { target: { value: '350000000' } });
    expect(screen.getByText('Giá trị đợt này vượt giá trị hợp đồng còn lại.')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thêm giai đoạn' }));
    expect(screen.getByLabelText('Giai đoạn 2')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa giai đoạn 2' }));
    expect(screen.queryByLabelText('Giai đoạn 2')).toBeNull();
    fireEvent.change(screen.getByLabelText('Giá trị giai đoạn 1 (chưa VAT)'), { target: { value: '300000000' } });
    expect(screen.queryByText('Giá trị đợt này vượt giá trị hợp đồng còn lại.')).toBeNull();
    expect(spy).toHaveBeenLastCalledWith([expect.objectContaining({ description: 'Hoàn thiện tầng 4–6', value: '300000000' })]);
  });
});
