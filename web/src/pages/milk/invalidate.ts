import type { QueryClient } from '@tanstack/react-query';

// Süt kaydı değişince vardiya tablosu, liste, günlük ve aylık toplamlar hep bayatlar
// (anahtarlar '/api/milk/...' ile başlar).
export const invalidateMilk = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({
    predicate: (q) =>
      typeof q.queryKey[0] === 'string' &&
      q.queryKey[0].startsWith('/api/milk'),
  });
