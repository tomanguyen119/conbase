/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    screens: { sm: '640px', md: '768px', lg: '1024px', xl: '1280px', '2xl': '1440px' },
    extend: {
      fontFamily: { sans: ['"Inter Variable"', 'Inter', 'system-ui', 'sans-serif'] },
      colors: {
        primary: { DEFAULT: '#2563EB', dark: '#1D4ED8', soft: '#EFF6FF' },
        navy: '#172B4D',
        canvas: '#F8FAFC',
        surface: '#FFFFFF',
        line: '#E2E8F0',
        ink: { DEFAULT: '#172033', muted: '#64748B' },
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
