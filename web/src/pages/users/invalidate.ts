import type { QueryClient } from '@tanstack/react-query';

// Kullanıcı, rol önerisi ve üye listeleri birbirine bağlıdır (pasifleştirme üyeyi de etkiler,
// onay rolü atar). Bir işlemden sonra hepsi yeniden okunur.
export const invalidateUserData = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({
    predicate: ({ queryKey }) => {
      const key = String(queryKey[0]);
      return (
        key.startsWith('/api/users') ||
        key.startsWith('/api/role-proposals') ||
        key.startsWith('/api/members')
      );
    },
  });
