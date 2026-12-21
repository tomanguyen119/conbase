import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@fontsource-variable/inter';
import '@fontsource-variable/manrope';
import './index.css';
import App from './App';

// iOS Safari bỏ qua user-scalable=no trong thẻ viewport, nên chặn cử chỉ chụm hai ngón (gesture*) ở mức trang.
// Các khung 3D/canvas vẫn nhận pointer/touch event riêng của chúng.
for (const ev of ['gesturestart', 'gesturechange', 'gestureend']) {
  document.addEventListener(ev, e => e.preventDefault(), { passive: false });
}

createRoot(document.getElementById('root')!).render(<StrictMode><App /></StrictMode>);
