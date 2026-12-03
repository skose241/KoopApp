import { useGetMyPermissions } from '../api/generated/koopapp';
import { useAuth } from './useAuth';

// Kullanıcının izinleri (GET /api/me/permissions). Yetki kararı HER ZAMAN izin adıyla verilir,
// rol adıyla asla (docs/roller-ve-izinler.md ilke 1). Backend yine de her uçta kendisi denetler;
// buradaki kontrol yalnızca arayüzü (menü, sayfa) doğru göstermek içindir.
export const usePermissions = () => {
  const { status } = useAuth();
  const query = useGetMyPermissions({
    // Rol izinleri değişince en geç 1 dk sonra yansır (backend önbelleği de 1 dk)
    query: { enabled: status === 'authenticated', staleTime: 60_000 },
  });

  const permissions =
    query.data?.status === 200 ? query.data.data.permissions : undefined;
  const set = new Set(permissions ?? []);

  return {
    isLoading: query.isPending,
    isError: query.isError,
    refetch: query.refetch,
    permissions: permissions ?? [],
    has: (permission: string) => set.has(permission),
    hasAny: (...list: string[]) => list.some((p) => set.has(p)),
  };
};
