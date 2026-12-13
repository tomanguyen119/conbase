import { forwardRef, useId, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react';
import { cx } from './cx';
import { FieldContext, useFieldControl } from './fieldContext';

const control = 'block w-full rounded-lg border bg-surface px-3 text-sm text-ink placeholder:text-slate-400 focus:outline-none focus:ring-2 focus:ring-primary/30 disabled:bg-slate-50 disabled:text-ink-muted';
const ok = 'border-line focus:border-primary';
const bad = 'border-danger focus:border-danger focus:ring-danger/20';

export interface FieldProps { label: string; error?: string; hint?: string; required?: boolean; className?: string; children: ReactNode }
/** Label + hint + error for any control nested inside (even inside wrappers). */
export function Field({ label, error, hint, required, className, children }: FieldProps) {
  const id = useId();
  const describedBy = [error && `${id}-err`, hint && !error && `${id}-hint`].filter(Boolean).join(' ') || undefined;
  return (
    <FieldContext.Provider value={{ id, describedBy, invalid: !!error, required }}>
      <div className={className}>
        <label htmlFor={id} className="mb-1.5 block text-sm font-medium text-ink">
          {label}{required && <span className="ml-0.5 text-danger" aria-hidden>*</span>}
        </label>
        {children}
        {hint && !error && <p id={`${id}-hint`} className="mt-1 text-xs text-ink-muted">{hint}</p>}
        {error && <p id={`${id}-err`} role="alert" className="mt-1 text-xs font-medium text-danger">{error}</p>}
      </div>
    </FieldContext.Provider>
  );
}

type Inv = { invalid?: boolean };
export const Input = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement> & Inv & { leading?: ReactNode }>(function Input({ invalid: inv, id: idp, className, leading, ...rest }, ref) {
  const { id, invalid, aria } = useFieldControl({ id: idp, invalid: inv, 'aria-describedby': rest['aria-describedby'] });
  rest = { ...aria, ...rest, id } as typeof rest;
  if (leading) {
    return (
      <div className="relative">
        <span className="pointer-events-none absolute inset-y-0 left-3 flex items-center text-ink-muted">{leading}</span>
        <input ref={ref} className={cx(control, 'h-10 pl-9', invalid ? bad : ok, className)} {...rest} />
      </div>
    );
  }
  return <input ref={ref} className={cx(control, 'h-10', invalid ? bad : ok, className)} {...rest} />;
});
export const Select = forwardRef<HTMLSelectElement, SelectHTMLAttributes<HTMLSelectElement> & Inv>(function Select({ invalid: inv, id: idp, className, ...rest }, ref) {
  const { id, invalid, aria } = useFieldControl({ id: idp, invalid: inv, 'aria-describedby': rest['aria-describedby'] });
  rest = { ...aria, ...rest, id } as typeof rest;
  return <select ref={ref} className={cx(control, 'h-10 pr-8', invalid ? bad : ok, className)} {...rest} />;
});
export const Textarea = forwardRef<HTMLTextAreaElement, TextareaHTMLAttributes<HTMLTextAreaElement> & Inv>(function Textarea({ invalid: inv, id: idp, className, rows = 3, ...rest }, ref) {
  const { id, invalid, aria } = useFieldControl({ id: idp, invalid: inv, 'aria-describedby': rest['aria-describedby'] });
  rest = { ...aria, ...rest, id } as typeof rest;
  return <textarea ref={ref} rows={rows} className={cx(control, 'py-2', invalid ? bad : ok, className)} {...rest} />;
});
export function Checkbox({ label, checked, onChange, disabled }: { label: string; checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return (
    <label className="inline-flex min-h-[40px] cursor-pointer items-center gap-2 text-sm text-ink">
      <input type="checkbox" className="h-4 w-4 rounded border-line text-primary focus:ring-primary" checked={checked} disabled={disabled} onChange={e => onChange(e.target.checked)} />
      {label}
    </label>
  );
}
