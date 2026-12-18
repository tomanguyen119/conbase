/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    screens: { sm: '640px', md: '768px', lg: '1024px', xl: '1280px', '2xl': '1440px' },
    extend: {
      fontFamily: {
        sans: ['"Inter Variable"', 'Inter', 'system-ui', 'sans-serif'],
        display: ['"Manrope Variable"', 'Manrope', '"Inter Variable"', 'system-ui', 'sans-serif'],
      },
      colors: {
        // ConBase brand sheet: #0B3D91 chủ đạo (tin cậy), #FF8A00 nổi bật (hiệu quả), #F2F4F8 nền (hiện đại – tối giản).
        primary: { DEFAULT: '#0B3D91', dark: '#082E6E', soft: '#EAF0FA' },
        navy: '#0A2E6B',
        // Orange #FF8A00 is for the logo and accents on navy (≥3:1 there); on white it is decorative only. Orange text on light surfaces uses brand.orange-ink (≥4.5:1).
        brand: { navy: '#0B3D91', orange: '#FF8A00', 'orange-ink': '#B45309', mist: '#F2F4F8' },
        canvas: '#F2F4F8',
        surface: '#FFFFFF',
        line: '#E2E8F0',
        ink: { DEFAULT: '#172033', muted: '#5B677A' }, // muted ≥ 5:1 on canvas #F2F4F8 and primary-soft
        success: { DEFAULT: '#16A34A', soft: '#F0FDF4' },
        warning: { DEFAULT: '#D97706', soft: '#FFFBEB' },
        danger: { DEFAULT: '#DC2626', soft: '#FEF2F2' },
        info: { DEFAULT: '#0284C7', soft: '#F0F9FF' },
      },
      width: { sidebar: '248px', 'sidebar-collapsed': '72px' },
      spacing: { sidebar: '248px', 'sidebar-collapsed': '72px' },
      borderRadius: { card: '12px' },
      keyframes: { 'drawer-in': { from: { transform: 'translateX(-100%)' }, to: { transform: 'translateX(0)' } } },
      animation: { 'drawer-in': 'drawer-in .2s ease-out' },
      boxShadow: { card: '0 1px 2px rgba(15,23,42,.04), 0 1px 3px rgba(15,23,42,.06)', pop: '0 10px 30px rgba(15,23,42,.12)' },
    },
  },
  plugins: [],
};
