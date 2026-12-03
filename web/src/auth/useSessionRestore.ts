import { useQueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { refreshSession } from '../api/http';
import { markAnonymous } from './session';
import { useAuth } from './useAuth';

// Sayfa yenilenince sessionStorage'daki refresh token ile oturumu sessizce geri yükler.
// Single-flight sayesinde StrictMode'un çift effect çalıştırması refresh token'ı iki kez harcamaz
// (ikinci kullanım backend'de tüm oturum ailesini iptal ederdi).
export function useSessionRestore() {
  const { status } = useAuth();
  const queryClient = useQueryClient();

  useEffect(() => {
    if (status !== 'loading') return;
    refreshSession().catch(() => {
      // Süresi dolmuşsa refreshSession oturumu zaten temizledi (anonymous).
      // Geçici hata (ağ/5xx) ise durum hâlâ 'loading': giriş ekranına düşeriz.
      markAnonymous();
    });
  }, [status]);

  // Oturum kapanınca (çıkış ya da süre dolması) önbellek boşalır: başka kullanıcı eski veriyi görmesin
  useEffect(() => {
    if (status === 'anonymous') queryClient.clear();
  }, [status, queryClient]);
}
