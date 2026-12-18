/**
 * Builds the screen watermark as ONE small SVG tile (data URI) that the browser repeats as a CSS background – no DOM per mark,
 * no layout work, nothing focusable. Pure, so the settings designer's live preview and the app-shell overlay draw the same thing.
 * Angles use the screen convention of the designer (y down; −35 = text rising to the right).
 */

export interface TileStyle {
  text: string; fontFamily: string; fontSize: number; colorHex: string; opacity: number; rotationDegrees: number;
  position: string; spacingX: number; spacingY: number;
}

export interface Tile {
  /** CSS url(...) value. */
  image: string; width: number; height: number; repeat: boolean;
  /** CSS background-position for a single mark. */
  backgroundPosition: string;
}

const REPEAT = new Set(['DIAGONAL_REPEAT', 'FULL_PAGE_PATTERN']);
const PLACE: Record<string, string> = {
  CENTER: 'center', TOP_LEFT: 'left 24px top 80px', TOP_RIGHT: 'right 24px top 80px', BOTTOM_LEFT: 'left 24px bottom 88px', BOTTOM_RIGHT: 'right 24px bottom 88px',
};

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, Number.isFinite(v) ? v : lo));

export function escapeXml(s: string): string {
  return s.replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&apos;' }[c] as string));
}

/** Only #RRGGBB reaches the SVG (anything else falls back to slate). */
export const safeColor = (hex: string) => (/^#[0-9a-fA-F]{6}$/.test(hex) ? hex : '#64748b');

/** Font family list for the SVG: the chosen font, then generic fallbacks (Vietnamese diacritics render on every platform). */
const fontStack = (f: string) => `${/^[\w -]{1,40}$/.test(f) ? `'${f}', ` : ''}system-ui, 'Segoe UI', Roboto, Arial, sans-serif`;

/** Approximate text width (no canvas needed): average glyph ≈ 0.56 em. */
export const textWidth = (text: string, size: number) => Math.max(1, [...text].length) * size * 0.56;

/**
 * Screen sizes: document sizes are in points and meant for paper, so on screen the font is kept between 11 and 36 px
 * and phones (compact) get ~75 % of it; opacity is capped at 0.35 so the content stays readable (WCAG contrast of the page is unchanged).
 */
export function buildTile(s: TileStyle, compact = false): Tile | null {
  const text = s.text.trim();
  if (!text) return null;
  const size = Math.round(clamp(s.fontSize, 11, 36) * (compact ? 0.75 : 1));
  const opacity = clamp(s.opacity, 0.03, 0.35);
  const rot = clamp(s.rotationDegrees, -90, 90);
  const repeat = REPEAT.has(s.position);
  const w = textWidth(text, size), h = size * 1.3;
  const rad = (Math.abs(rot) * Math.PI) / 180;
  const bw = w * Math.cos(rad) + h * Math.sin(rad), bh = w * Math.sin(rad) + h * Math.cos(rad);
  const gapX = repeat ? clamp(s.spacingX, 20, 400) * (compact ? 0.6 : 1) : 8;
  const gapY = repeat ? clamp(s.spacingY, 20, 400) * (compact ? 0.6 : 1) : 8;
  const width = Math.ceil(bw + gapX), height = Math.ceil(bh + gapY);
  const cx = width / 2, cy = height / 2;
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">`
    + `<text x="${cx}" y="${cy}" text-anchor="middle" dominant-baseline="middle" transform="rotate(${rot} ${cx} ${cy})"`
    + ` font-family="${escapeXml(fontStack(s.fontFamily))}" font-size="${size}" font-weight="600" fill="${safeColor(s.colorHex)}" fill-opacity="${opacity}">`
    + `${escapeXml(text)}</text></svg>`;
  return {
    image: `url("data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}")`, width, height, repeat,
    backgroundPosition: repeat ? '0 0' : PLACE[s.position] ?? 'center',
  };
}

/** Whether the overlay shows on a screen: the policy lists ALL or the menu group of the current path. */
export function showsOn(screens: readonly string[], group: string | undefined): boolean {
  return screens.includes('ALL') || (!!group && screens.includes(group));
}
