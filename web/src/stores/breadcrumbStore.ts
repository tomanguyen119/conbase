import { useEffect } from 'react';
import { create } from 'zustand';

/** Pages register a human label for their path (e.g. /projects/12 → project code). */
export const useBreadcrumbLabel = create<{ labels: Record<string, string>; set: (path: string, label: string) => void }>(set => ({
  labels: {},
  set: (path, label) => set(s => (s.labels[path] === label ? s : { labels: { ...s.labels, [path]: label } })),
}));
export function useCrumb(path: string, label: string | undefined) {
  const setLabel = useBreadcrumbLabel(s => s.set);
  useEffect(() => { if (label) setLabel(path, label); }, [path, label, setLabel]);
}
