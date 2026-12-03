import type { Location } from 'react-router-dom';

// Giriş sayfasına yönlendirirken taşınan durum (bkz. auth/RequireAuth.tsx)
export type LoginLocationState = {
  from?: Pick<Location, 'pathname' | 'search' | 'hash'>;
  expired?: boolean;
};

// Giriş sonrası dönülecek yer: istenen sayfa, yoksa ana sayfa.
export const returnPath = (
  state: LoginLocationState | null | undefined,
): string => {
  const from = state?.from;
  if (!from || from.pathname.startsWith('/giris')) return '/';
  return `${from.pathname}${from.search}${from.hash}`;
};
