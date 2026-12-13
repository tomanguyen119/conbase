import { useEffect, useState } from 'react';
import { Search } from 'lucide-react';
import { Input } from '../design-system';
import { useDebounce } from '../hooks/useDebounce';

/** Debounced search input that pushes to the server query (min. 2 chars or empty). */
export function SearchBox({ value, onChange, placeholder = 'Tìm kiếm…', label = 'Tìm kiếm' }: { value?: string; onChange: (v: string) => void; placeholder?: string; label?: string }) {
  const [text, setText] = useState(value ?? '');
  const debounced = useDebounce(text);
  useEffect(() => { setText(value ?? ''); }, [value]);
  useEffect(() => {
    const t = debounced.trim();
    if ((t.length === 0 || t.length >= 2) && t !== (value ?? '')) onChange(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [debounced]);
  return <Input type="search" aria-label={label} placeholder={placeholder} value={text} onChange={e => setText(e.target.value)} leading={<Search className="h-4 w-4" />} className="w-full sm:w-72" />;
}
