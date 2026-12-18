import { describe, expect, it } from 'vitest';
import { assignInput } from '../modules/intelligence/labels';
import type { FieldIssueDetail } from '../types/intelligence';

const d = {
  id: 7, projectId: 1, projectCode: 'P', projectName: 'P', issueNo: 'FI-1', issueType: 'QUALITY', title: 'Rỗ bê tông', description: 'Cột C3',
  location: 'Tầng 2', wbsItemId: 5, wbsCode: null, wbsName: null, severity: 'HIGH', status: 'OPEN', observedAt: '2026-12-18T08:00:00Z',
  assigneeUserId: 3, assigneeName: 'A', responsiblePartnerId: 9, responsiblePartnerName: null, dueDate: '2026-12-20', rootCause: null, resolution: null,
  resolvedAt: null, resolvedBy: null, resolvedByName: null, verifiedAt: null, verifiedBy: null, verifiedByName: null, statusNote: null, ncrId: null, ncrNo: null,
  incidentId: 4, incidentNo: null, siteDiaryId: 2, latitude: 10.5, longitude: 106.7, createdBy: 1, createdByName: null, createdAt: '2026-12-18T08:00:00Z',
  overdue: false, rowVersion: 'AAAA', photos: [],
} as FieldIssueDetail;

describe('assignInput', () => {
  it('keeps every editable field and only changes the assignee', () => {
    const i = assignInput(d, 11);
    expect(i).toEqual({
      issueType: 'QUALITY', title: 'Rỗ bê tông', description: 'Cột C3', severity: 'HIGH', location: 'Tầng 2', wbsItemId: 5, observedAt: '2026-12-18T08:00:00Z',
      assigneeUserId: 11, responsiblePartnerId: 9, dueDate: '2026-12-20', latitude: 10.5, longitude: 106.7, siteDiaryId: 2, ncrId: null, incidentId: 4,
      clientRequestId: null, rowVersion: 'AAAA',
    });
  });
});
