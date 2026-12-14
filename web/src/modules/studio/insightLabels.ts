import type { Tone } from '../../design-system/Badge';

export const severityTone: Record<string, Tone> = { CRITICAL: 'danger', HIGH: 'danger', WARNING: 'warning', MEDIUM: 'warning', INFO: 'info', LOW: 'neutral' };
export const severityLabel: Record<string, string> = { CRITICAL: 'Nghiêm trọng', HIGH: 'Cao', WARNING: 'Cảnh báo', MEDIUM: 'Trung bình', INFO: 'Thông tin', LOW: 'Thấp' };
export const insightKindLabel: Record<string, string> = { FORECAST: 'Dự báo', ANOMALY: 'Bất thường', VARIANCE: 'Biến động', CROSS_MODULE: 'Liên phân hệ & khuyến nghị' };
