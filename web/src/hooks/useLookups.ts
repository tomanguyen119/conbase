import { useQuery } from '@tanstack/react-query';
import { lookupApi } from '../services/api';

const day = 24 * 60 * 60 * 1000;
export const useLookup = (type: string) => useQuery({ queryKey: ['lookup', type], queryFn: () => lookupApi.get(type), staleTime: day });
export const useCurrencies = () => useQuery({ queryKey: ['lookup', 'currencies'], queryFn: lookupApi.currencies, staleTime: day });
export const useCountries = () => useQuery({ queryKey: ['lookup', 'countries'], queryFn: lookupApi.countries, staleTime: day });
export const useBranches = (enabled = true) => useQuery({ queryKey: ['branches'], queryFn: lookupApi.branches, staleTime: 5 * 60_000, enabled, retry: false });
