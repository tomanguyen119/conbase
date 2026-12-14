import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { ClauseCard } from '../modules/contractintel/ContractIntelTabs';
import { claimActions, clauseValue, highlight, noticeBadge, normalizeText } from '../modules/contractintel/labels';
import type { ClauseDto } from '../types/contractintel';

const clause = (over: Partial<ClauseDto> = {}): ClauseDto => ({
  id: 7, contractId: 1, analysisId: 3, pageNo: 2, clauseRef: 'Điều 12.1', clauseType: 'NOTICE_PERIOD', title: 'Thời hạn thông báo',
  quote: 'trong vòng 14 ngày kể từ ngày xảy ra sự kiện', summary: null, valueNumber: 14, valueUnit: 'DAYS', confidence: 0.82, source: 'AI',
  status: 'AI_EXTRACTED', checkNote: null, reviewNote: null, reviewedByName: null, reviewedAt: null, createdAt: '2026-12-01T00:00:00Z', rowVersion: 'AAA=', ...over,
});

describe('contract intelligence helpers', () => {
  it('formats clause values by unit and shows a dash for clauses without a value', () => {
    expect(clauseValue(14, 'DAYS')).toBe('14 ngày');
    expect(clauseValue(24, 'MONTHS')).toBe('24 tháng');
    expect(clauseValue(5, 'PERCENT')).toBe('5%');
    expect(clauseValue(null, 'DAYS')).toBe('—');
    expect(clauseValue(10, null)).toBe('—');
  });

  it('shows the notice deadline only for events not yet notified', () => {
    expect(noticeBadge('NOTIFIED', '2026-12-20', '2026-12-14')).toBeNull();
    expect(noticeBadge('RECORDED', null, '2026-12-14')?.tone).toBe('warning');
    expect(noticeBadge('RECORDED', '2026-12-28', '2026-12-14')).toEqual({ label: 'Còn 14 ngày để thông báo', tone: 'info' });
    expect(noticeBadge('RECORDED', '2026-12-16', '2026-12-14')?.tone).toBe('warning');
    expect(noticeBadge('RECORDED', '2026-12-14', '2026-12-14')?.label).toBe('Hạn thông báo hôm nay');
    expect(noticeBadge('RECORDED', '2026-12-10', '2026-12-14')).toEqual({ label: 'Quá hạn thông báo 4 ngày', tone: 'danger' });
  });

  it('offers claim actions by state and permission, never an automatic send', () => {
    expect(claimActions('DRAFT', { manage: true, submit: false })).toEqual(['edit', 'evidence', 'submit', 'cancel']);
    expect(claimActions('DRAFT', { manage: false, submit: true })).toEqual([]);
    expect(claimActions('PENDING_APPROVAL', { manage: true, submit: true })).toEqual([]);
    expect(claimActions('APPROVED', { manage: false, submit: true })).toEqual(['sent']);
    expect(claimActions('SUBMITTED', { manage: true, submit: true })).toEqual(['decision', 'withdraw']);
    expect(claimActions('ACCEPTED', { manage: true, submit: true })).toEqual([]);
  });

  it('finds a quote on its page despite different whitespace, quotes and case', () => {
    expect(normalizeText('  “Bảo  hành”\n24 THÁNG ')).toBe('"bảo hành" 24 tháng');
    const page = 'Điều 9. Bảo hành\nThời gian bảo hành là  24\ntháng kể từ ngày nghiệm thu.';
    const parts = highlight(page, 'thời gian bảo hành là 24 tháng');
    expect(parts).not.toBeNull();
    expect(parts![0]).toBe('Điều 9. Bảo hành\n');
    expect(parts![1]).toBe('Thời gian bảo hành là  24\ntháng');
    expect(parts!.join('')).toBe(page);
    expect(highlight(page, '36 tháng')).toBeNull();
    expect(highlight(page, null)).toBeNull();
  });
});

describe('ClauseCard', () => {
  const handlers = () => ({ onConfirm: vi.fn(), onReject: vi.fn(), onView: vi.fn() });

  it('shows quote, page and confidence, and offers confirm/reject to a reviewer', () => {
    const h = handlers();
    render(<ul><ClauseCard c={clause()} canConfirm {...h} /></ul>);
    expect(screen.getByText(/trong vòng 14 ngày/)).toBeInTheDocument();
    expect(screen.getByText('Trang 2')).toBeInTheDocument();
    expect(screen.getByText('Độ tin cậy AI 82%')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(h.onConfirm).toHaveBeenCalledWith(expect.objectContaining({ id: 7 }));
    fireEvent.click(screen.getByRole('button', { name: 'Xem trang gốc' }));
    expect(h.onView).toHaveBeenCalled();
  });

  it('is read-only without the confirm permission and shows why the machine rejected a quote', () => {
    render(<ul><ClauseCard c={clause({ status: 'REJECTED', reviewNote: 'Máy kiểm tra loại: trích dẫn không có nguyên văn trong văn bản' })} canConfirm={false} {...handlers()} /></ul>);
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Loại' })).toBeNull();
    expect(screen.getByText(/không có nguyên văn/)).toBeInTheDocument();
  });
});
