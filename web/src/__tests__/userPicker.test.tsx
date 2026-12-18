import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { UserPicker } from '../components/EntityPicker';
import { Field } from '../design-system';
import { lookupApi } from '../services/api';

afterEach(() => vi.restoreAllMocks());

function Host({ onPick }: { onPick: (id: number | null) => void }) {
  const [v, setV] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  return <Field label="Người thực hiện"><UserPicker value={v.id} valueLabel={v.label} onChange={(id, label) => { setV({ id, label }); onPick(id); }} /></Field>;
}

describe('UserPicker (người phụ trách)', () => {
  it('searches internal staff and picks one', async () => {
    const staff = vi.spyOn(lookupApi, 'staff').mockResolvedValue([{ id: 7, fullName: 'Nguyễn Văn QS', userName: 'qs01' }]);
    const onPick = vi.fn();
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><Host onPick={onPick} /></QueryClientProvider>);
    const box = screen.getByRole('combobox', { name: 'Người thực hiện' });
    fireEvent.focus(box);
    fireEvent.change(box, { target: { value: 'qs' } });
    const opt = await screen.findByRole('option', { name: /Nguyễn Văn QS/ });
    expect(opt).toHaveTextContent('qs01');
    fireEvent.mouseDown(opt);
    expect(onPick).toHaveBeenCalledWith(7);
      expect(staff).toHaveBeenCalled();
    expect(screen.getByRole('combobox', { name: 'Người thực hiện' })).toHaveValue('Nguyễn Văn QS');
  });
});
