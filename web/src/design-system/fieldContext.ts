import { createContext, useContext } from 'react';

export interface FieldCtx { id: string; describedBy?: string; invalid: boolean; required?: boolean }
export const FieldContext = createContext<FieldCtx | null>(null);

/** Control props wired from the enclosing <Field> (label/for, aria-describedby, aria-invalid). Explicit props win. */
export function useFieldControl<T extends { id?: string; invalid?: boolean; 'aria-describedby'?: string }>(props: T) {
  const f = useContext(FieldContext);
  const invalid = props.invalid ?? f?.invalid ?? false;
  return {
    id: props.id ?? f?.id,
    invalid,
    aria: { 'aria-invalid': invalid || undefined, 'aria-describedby': props['aria-describedby'] ?? f?.describedBy, 'aria-required': f?.required || undefined },
  };
}

