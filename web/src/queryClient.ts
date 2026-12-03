import { QueryClient } from '@tanstack/react-query';

// Varsayılanlar: panel verisi çok sık değişmez; 30 sn taze sayılır,
// ağ hatasında 1 kez daha denenir (sürekli tekrar kullanıcıyı bekletir).
export const createQueryClient = () =>
  new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        retry: 1,
        refetchOnWindowFocus: false,
      },
    },
  });
