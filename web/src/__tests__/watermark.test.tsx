import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { buildTile, escapeXml, showsOn } from '../components/watermarkTile';
import { UiWatermark } from '../components/UiWatermark';
import { watermarkApi } from '../services/watermarkApi';
import { HttpError } from '../services/http';
import { blockedVariables, draftOf, effectiveToggle, errorLocation, sampleRender, tenantRuleIndex } from '../pages/security/watermarkModel';
import WatermarkSettingsPage from '../pages/security/WatermarkSettingsPage';
import type { WatermarkPolicySnapshot, WatermarkSettingsView, WatermarkUi } from '../types/watermark';

const wrap = (ui: ReactNode, path = '/') =>
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);

const ui = (o: Partial<WatermarkUi> = {}): WatermarkUi => ({
  enabled: true, text: 'INTERNAL – Nguyễn Văn A', fontFamily: 'DejaVu Sans', fontSize: 28, colorHex: '#64748B', opacity: 0.15, rotationDegrees: -35,
  position: 'DIAGONAL_REPEAT', spacingX: 300, spacingY: 200, screens: ['ALL'], ...o,
});

const systemRule = {
  sortOrder: 0, scopeType: 'SYSTEM', scopeValue: null, format: null, purpose: null, enableWatermark: false, enableUi: false, enableDocument: false,
  enableExport: false, enablePrint: false, enableDynamic: true, enableInvisible: false, enableConfidential: true, enableAudit: true, templateKey: null, note: null,
};
const system: WatermarkPolicySnapshot = {
  policyId: 1, versionId: 1, versionNo: 1, templates: [], rules: [systemRule],
  settings: { copyrightText: null, allowUserEmail: false, allowIpAddress: false, allowSessionId: false, uiScreens: [], uiTemplateKey: null },
};
const view = (o: Partial<WatermarkSettingsView> = {}): WatermarkSettingsView => ({
  policy: system, isSystemDefault: true, rowVersion: null, updatedAt: null, updatedByName: null, systemDefaults: system, assets: [], operatorEnabled: true,
  catalog: {
    scopeTypes: ['TENANT', 'ROLE', 'USER', 'MODULE', 'DOCUMENT_TYPE', 'CLASSIFICATION'], positions: ['CENTER', 'DIAGONAL_REPEAT'], layers: ['OVERLAY', 'BACKGROUND'],
    fonts: ['DejaVu Sans', 'Arial'], variables: ['COMPANY_NAME', 'USER_NAME', 'USER_EMAIL', 'EXPORT_DATETIME', 'COPYRIGHT_TEXT'], formats: ['PDF', 'XLSX', 'CSV'],
    purposes: ['UI', 'PREVIEW', 'EXPORT'], classifications: ['PUBLIC', 'INTERNAL', 'CONFIDENTIAL'], screens: [{ code: 'projects', label: 'Thi công' }],
    roles: [{ code: 'TENANT_ADMIN', label: 'Quản trị doanh nghiệp' }, { code: '7', label: 'Kế toán' }],
  },
  ...o,
});

afterEach(() => vi.restoreAllMocks());

describe('watermark tile (screen overlay + live preview)', () => {
  it('builds one repeating SVG tile with the text escaped and the rotation kept', () => {
    const t = buildTile(ui({ text: 'A <b> & "C"' }))!;
    const svg = decodeURIComponent(t.image.slice('url("data:image/svg+xml;charset=utf-8,'.length, -2));
    expect(t.repeat).toBe(true);
    expect(svg).toContain('A &lt;b&gt; &amp; &quot;C&quot;');
    expect(svg).not.toContain('<b>');
    expect(svg).toContain('rotate(-35');
    expect(t.width).toBeGreaterThan(300);
  });
  it('caps size and opacity on screen and shrinks on phones', () => {
    const big = buildTile(ui({ fontSize: 144, opacity: 1 }))!;
    const svg = decodeURIComponent(big.image);
    expect(svg).toContain('font-size="36"');
    expect(svg).toContain('fill-opacity="0.35"');
    expect(buildTile(ui({ fontSize: 144 }), true)!.width).toBeLessThan(big.width);
  });
  it('places a single mark and rejects empty text / unsafe colours', () => {
    const t = buildTile(ui({ position: 'TOP_RIGHT', colorHex: 'red;x' }))!;
    expect(t.repeat).toBe(false);
    expect(t.backgroundPosition).toContain('right');
    expect(decodeURIComponent(t.image)).toContain('fill="#64748b"');
    expect(buildTile(ui({ text: '   ' }))).toBeNull();
    expect(escapeXml(`'`)).toBe('&apos;');
  });
  it('shows on ALL or on the listed menu groups only', () => {
    expect(showsOn(['ALL'], undefined)).toBe(true);
    expect(showsOn(['projects'], 'projects')).toBe(true);
    expect(showsOn(['projects'], 'finance')).toBe(false);
    expect(showsOn([], 'projects')).toBe(false);
  });
});

describe('watermark model', () => {
  it('renders sample values and drops separators of variables that are not allowed', () => {
    const allow = { email: false, ip: false, session: false };
    expect(sampleRender('CONFIDENTIAL – {USER_EMAIL} – {USER_NAME}', null, allow)).toBe('CONFIDENTIAL – Nguyễn Văn A');
    expect(sampleRender('{COPYRIGHT_TEXT} –', '© ABC', allow)).toBe('© ABC');
    expect(sampleRender('{USER_EMAIL}', null, { ...allow, email: true })).toBe('user@example.com');
  });
  it('flags variables the policy does not allow or does not know', () => {
    const known = ['USER_NAME', 'USER_EMAIL', 'IP_ADDRESS'];
    expect(blockedVariables('{USER_NAME} {USER_EMAIL} {TOKEN}', { email: false, ip: false, session: false }, known)).toEqual(['USER_EMAIL', 'TOKEN']);
    expect(blockedVariables('{USER_EMAIL}', { email: true, ip: false, session: false }, known)).toEqual([]);
  });
  it('starts a tenant draft without the system rule and reads the inherited toggles', () => {
    const d = draftOf(view());
    expect(d.rules).toEqual([]);
    expect(tenantRuleIndex(d.rules)).toBe(-1);
    expect(effectiveToggle(null, system.rules, 'enableWatermark')).toBe(false);
    expect(effectiveToggle(null, system.rules, 'enableAudit')).toBe(true);
    expect(effectiveToggle(true, system.rules, 'enableWatermark')).toBe(true);
    expect(errorLocation('templates[1].contentText')).toBe('Mẫu 2');
    expect(errorLocation('rules[0].scopeValue')).toBe('Quy tắc 1');
  });
});

describe('UiWatermark overlay', () => {
  it('is decorative: aria-hidden and click-through', async () => {
    vi.spyOn(watermarkApi, 'ui').mockResolvedValue(ui());
    wrap(<UiWatermark />, '/projects');
    const el = await screen.findByTestId('ui-watermark');
    expect(el.getAttribute('aria-hidden')).toBe('true');
    expect(el.className).toContain('pointer-events-none');
    expect(el.style.backgroundSize).toMatch(/^\d+px \d+px$/); // jsdom drops data-URI backgrounds; E2E checks the image
  });
  it('renders nothing when the server says off or the screen is not listed', async () => {
    const spy = vi.spyOn(watermarkApi, 'ui').mockResolvedValue(null);
    const a = wrap(<UiWatermark />, '/projects');
    await waitFor(() => expect(spy).toHaveBeenCalled());
    expect(screen.queryByTestId('ui-watermark')).toBeNull();
    a.unmount();
    spy.mockResolvedValue(ui({ screens: ['finance'] }));
    wrap(<UiWatermark />, '/projects');
    await waitFor(() => expect(spy).toHaveBeenCalledTimes(2));
    expect(screen.queryByTestId('ui-watermark')).toBeNull();
  });
});

describe('WatermarkSettingsPage', () => {
  it('turns the watermark on for the tenant and saves a new version', async () => {
    vi.spyOn(watermarkApi, 'get').mockResolvedValue(view());
    const save = vi.spyOn(watermarkApi, 'save').mockResolvedValue(view({ isSystemDefault: false, policy: { ...system, versionNo: 1 } }));
    wrap(<WatermarkSettingsPage />);
    expect(await screen.findByText(/đang dùng mặc định của hệ thống/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Bật Watermark'), { target: { value: 'on' } });
    fireEvent.click(screen.getByRole('button', { name: /Lưu phiên bản mới/ }));
    await waitFor(() => expect(save).toHaveBeenCalled());
    const body = save.mock.calls[0][0];
    expect(body.rules).toHaveLength(1);
    expect(body.rules[0]).toMatchObject({ scopeType: 'TENANT', enableWatermark: true, enableUi: null });
    expect(body.rules.some(r => r.scopeType === 'SYSTEM')).toBe(false);
  });
  it('lists server validation errors with their location', async () => {
    vi.spyOn(watermarkApi, 'get').mockResolvedValue(view());
    vi.spyOn(watermarkApi, 'save').mockRejectedValue(new HttpError(400, { code: 'VALIDATION', message: 'Dữ liệu không hợp lệ', details: { 'Templates[0].ContentText': ['Không được để trống.'] } }));
    wrap(<WatermarkSettingsPage />);
    fireEvent.change(await screen.findByLabelText('Watermark trên giao diện'), { target: { value: 'on' } });
    fireEvent.click(screen.getByRole('button', { name: /Lưu phiên bản mới/ }));
    expect(await screen.findByText('Không được để trống.')).toBeTruthy();
    expect(screen.getByText(/Mẫu 1/)).toBeTruthy();
  });
  it('designs a template with an instant preview and offers the format capabilities', async () => {
    vi.spyOn(watermarkApi, 'get').mockResolvedValue(view());
    wrap(<WatermarkSettingsPage />);
    fireEvent.click(await screen.findByRole('tab', { name: /Mẫu & thiết kế/ }));
    fireEvent.click(screen.getByRole('button', { name: /Thêm mẫu/ }));
    const preview = await screen.findByTestId('wm-live-preview');
    expect(preview.getAttribute('aria-label')).toContain('Nguyễn Văn A');
    expect(screen.getByText(/Không sửa nội dung/)).toBeTruthy();
  });
});
