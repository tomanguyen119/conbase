import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { DiaryEquipmentEditor, DiaryEquipmentList, equipmentBody, linesFromDiary, type DiaryEquipmentLine } from '../modules/construction/DiaryEquipment';
import { constructionApi } from '../services/operationsApi';
import type { DiaryEquipmentDto } from '../types/operations';

const site = [
  { equipmentId: 1, equipmentCode: 'TB-01', equipmentName: 'Máy đào', assignmentId: 9, fromDate: '2026-01-01', toDate: null, assignmentStatus: 'ACTIVE', usageHours: null },
  { equipmentId: 2, equipmentCode: 'TB-02', equipmentName: 'Cẩu tháp', assignmentId: 10, fromDate: '2026-01-01', toDate: null, assignmentStatus: 'ACTIVE', usageHours: 7 },
];
const saved: DiaryEquipmentDto[] = [
  { id: 5, equipmentId: 3, equipmentCode: 'TB-03', equipmentName: 'Lu rung', assignmentId: null, assigned: false, usageHours: null, fuelLiters: null, note: 'ghi nhầm?' },
];

let last: DiaryEquipmentLine[] = [];
function Host({ initial }: { initial: DiaryEquipmentLine[] }) {
  const [lines, setLines] = useState(initial);
  last = lines;
  return <DiaryEquipmentEditor projectId={3} date="2026-01-07" lines={lines} onChange={setLines} errors={{}} />;
}
const mount = (initial: DiaryEquipmentLine[]) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><Host initial={initial} /></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); last = []; });

describe('site diary equipment (W2-08 / D8)', () => {
  it('picks from the equipment assigned that day, warns about unassigned equipment and asks machine hours only where none are logged', async () => {
    const get = vi.spyOn(constructionApi, 'siteEquipment').mockResolvedValue(site);
    mount(linesFromDiary(saved));
    await waitFor(() => expect(get).toHaveBeenCalledWith(3, '2026-01-07'));
    expect(await screen.findByText(/TB-03 – Lu rung: không có điều động vào dự án ngày này/)).toBeInTheDocument();
    // unassigned: no machine-hours option
    expect(screen.queryByLabelText('Ghi giờ máy ngày này')).toBeNull();

    fireEvent.change(screen.getByLabelText('Thiết bị đang điều động vào dự án ngày này'), { target: { value: '1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Thêm thiết bị' }));
    fireEvent.click(await screen.findByLabelText('Ghi giờ máy ngày này'));
    fireEvent.change(screen.getByLabelText(/Giờ máy/), { target: { value: '8' } });
    fireEvent.change(screen.getByLabelText('Người vận hành'), { target: { value: 'Nguyễn Văn A' } });

    // the crane already has machine hours for the day: shown, not asked again
    fireEvent.change(screen.getByLabelText('Thiết bị đang điều động vào dự án ngày này'), { target: { value: '2' } });
    fireEvent.click(screen.getByRole('button', { name: 'Thêm thiết bị' }));
    expect(await screen.findByText('Đã có giờ máy: 7 giờ')).toBeInTheDocument();
    expect(screen.getAllByLabelText('Ghi giờ máy ngày này')).toHaveLength(1);

    expect(equipmentBody(last)).toEqual([
      { equipmentId: 3, note: 'ghi nhầm?', createUsageLog: false, hours: null, fuelLiters: null, operatorName: null },
      { equipmentId: 1, note: null, createUsageLog: true, hours: 8, fuelLiters: null, operatorName: 'Nguyễn Văn A' },
      { equipmentId: 2, note: null, createUsageLog: false, hours: null, fuelLiters: null, operatorName: null },
    ]);
  });

  it('lists a saved diary equipment with the server warnings', () => {
    render(<DiaryEquipmentList equipment={saved} warnings={['Thiết bị TB-03 – Lu rung không có điều động vào dự án ngày 07/01/2026.']} />);
    expect(screen.getByText(/không có điều động vào dự án ngày 07\/01\/2026/)).toBeInTheDocument();
    expect(screen.getByText('Không có điều động')).toBeInTheDocument();
  });
});
