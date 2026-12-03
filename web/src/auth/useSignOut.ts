import { useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import { logout } from '../api/generated/koopapp';
import { clearSession, getRefreshToken } from './session';

// Çıkış: sunucuda refresh token ailesini iptal et + yerel temizlik + önbelleği boşalt.
export const useSignOut = () => {
  const queryClient = useQueryClient();
  return useCallback(async () => {
    const refreshToken = getRefreshToken();
    // ÖNCE yerel temizlik: oturum nesli artar, uçuştaki bir yenileme yanıtı gelse de yok sayılır
    // (yoksa çıkıştan sonra setSession kullanıcıyı yeniden girişli gösterebilirdi).
    clearSession('manual');
    // Önceki kullanıcının verisi bir sonraki oturumda görünmesin
    queryClient.clear();
    if (refreshToken) {
      try {
        await logout({ refreshToken });
      } catch {
        // Ağ/sunucu hatasında bile yerel çıkış yapıldı; refresh token zaten 30 gün sonra ölür
      }
    }
  }, [queryClient]);
};
