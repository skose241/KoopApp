import type { QueryClient } from '@tanstack/react-query';

// Ürün, fiyat listesi, fiyat geçmişi ve grafik sorguları '/api/products...' ile başlar;
// fiyat/ürün değişince hepsi bayatlar (tek ön ek eşleşmesi yetmez, çünkü anahtarlar '/api/products/{id}/...').
export const invalidateProducts = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({
    predicate: (q) =>
      typeof q.queryKey[0] === 'string' &&
      q.queryKey[0].startsWith('/api/products'),
  });
