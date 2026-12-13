import { create } from 'zustand';

type ToastTone = 'success' | 'error' | 'info';
interface ToastItem { id: number; tone: ToastTone; message: string }
interface ToastState { items: ToastItem[]; push: (tone: ToastTone, message: string) => void; dismiss: (id: number) => void }
let seq = 0;
export const useToasts = create<ToastState>(set => ({
  items: [],
  push: (tone, message) => {
    const id = ++seq;
    set(s => ({ items: [...s.items.slice(-3), { id, tone, message }] }));
    setTimeout(() => set(s => ({ items: s.items.filter(t => t.id !== id) })), tone === 'error' ? 7000 : 4000);
  },
  dismiss: id => set(s => ({ items: s.items.filter(t => t.id !== id) })),
}));
export const toast = {
  success: (m: string) => useToasts.getState().push('success', m),
  error: (e: unknown) => useToasts.getState().push('error', e instanceof Error ? e.message : String(e)),
  info: (m: string) => useToasts.getState().push('info', m),
};
