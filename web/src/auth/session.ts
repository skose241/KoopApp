// Oturum deposu (React'ten bağımsız; http.ts de kullanır).
//
// SAKLAMA KARARI:
// - Access token YALNIZCA BELLEKTE (modül değişkeni): sayfa yenilenince kaybolur, XSS ile
//   kalıcı depodan çalınamaz; kısa ömürlüdür (15 dk), kaybı sorun değil (refresh ile geri gelir).
// - Refresh token sessionStorage'da: sayfa yenilemede oturum sessizce geri yüklenir, ama
//   sekme/tarayıcı kapanınca oturum biter. Kooperatif paneli ortak bilgisayarlarda açılabileceği için
//   localStorage'dan (kalıcı) bilerek kaçınıldı.
// - İLERİDE: refresh token httpOnly + Secure + SameSite cookie'ye taşınmalı (JS'ten hiç okunamaz,
//   XSS'e karşı en güçlüsü). Bu BACKEND değişikliği gerektirir (cookie yazma, CSRF önlemi, CORS credentials).
//
// Bilinen sınır: sekmeyi "çoğalt" (duplicate) sessionStorage'ı kopyalar; iki sekme aynı refresh token'ı
// kullanırsa backend rotation'ı yeniden kullanım sanıp oturum ailesini iptal eder (güvenli taraf: yeniden giriş).

import type { AuthSessionResponse, AuthUserInfo } from '../api/generated/model';

const REFRESH_TOKEN_KEY = 'koopapp.refreshToken';
const USER_KEY = 'koopapp.user';

export type SessionStatus = 'loading' | 'authenticated' | 'anonymous';
// Oturum neden kapandı: giriş ekranı buna göre mesaj gösterir / dönüş adresini hatırlar.
export type SessionEndReason = 'expired' | 'manual' | null;

export type SessionSnapshot = {
  status: SessionStatus;
  user: AuthUserInfo | null;
  endReason: SessionEndReason;
};

const storage = {
  get(key: string): string | null {
    try {
      return window.sessionStorage.getItem(key);
    } catch {
      return null;
    }
  },
  set(key: string, value: string) {
    try {
      window.sessionStorage.setItem(key, value);
    } catch {
      // Depolama kapalıysa oturum yalnızca bellekte yaşar; sayfa yenilenince giriş istenir
    }
  },
  remove(key: string) {
    try {
      window.sessionStorage.removeItem(key);
    } catch {
      // yoksay
    }
  },
};

let accessToken: string | null = null;
// Her oturum değişikliğinde (giriş, yenileme, çıkış) artar. Uçuştaki bir yenilemenin sonucu,
// başlarken ve biterken nesil aynı değilse geçersizdir (bkz. http.ts doRefresh).
let generation = 0;
export const getSessionGeneration = () => generation;
let snapshot: SessionSnapshot = initialSnapshot();
const listeners = new Set<() => void>();

function initialSnapshot(): SessionSnapshot {
  // Kayıtlı refresh token varsa oturum geri yüklenene kadar "loading" (tam sayfa Spin)
  return {
    status: storage.get(REFRESH_TOKEN_KEY) ? 'loading' : 'anonymous',
    user: readStoredUser(),
    endReason: null,
  };
}

// Kullanıcı adı (yalnızca görünen ad) üst bar için hemen gösterilsin diye saklanır;
// hassas değildir, refresh sonrası yine sunucudan gelen değerle ezilir.
function readStoredUser(): AuthUserInfo | null {
  const raw = storage.get(USER_KEY);
  if (!raw) return null;
  try {
    return JSON.parse(raw) as AuthUserInfo;
  } catch {
    return null;
  }
}

const emit = (next: SessionSnapshot) => {
  snapshot = next;
  listeners.forEach((l) => l());
};

export const subscribeSession = (listener: () => void) => {
  listeners.add(listener);
  return () => listeners.delete(listener);
};
export const getSessionSnapshot = () => snapshot;
export const getAccessToken = () => accessToken;
export const getRefreshToken = () => storage.get(REFRESH_TOKEN_KEY);

export const setSession = (session: AuthSessionResponse) => {
  generation++;
  accessToken = session.accessToken;
  storage.set(REFRESH_TOKEN_KEY, session.refreshToken);
  storage.set(USER_KEY, JSON.stringify(session.user));
  emit({ status: 'authenticated', user: session.user, endReason: null });
};

export const clearSession = (reason: Exclude<SessionEndReason, null>) => {
  generation++;
  accessToken = null;
  storage.remove(REFRESH_TOKEN_KEY);
  storage.remove(USER_KEY);
  emit({ status: 'anonymous', user: null, endReason: reason });
};

// Geri yükleme ağ hatasıyla başarısız olursa (refresh token silinmeden) giriş ekranına düşülür
export const markAnonymous = () => {
  // Oturum zaten kapatıldıysa (ör. süre doldu) nedeni ezme
  if (snapshot.status !== 'loading') return;
  generation++;
  accessToken = null;
  emit({ status: 'anonymous', user: null, endReason: null });
};

/** Yalnızca testler için: depoyu sıfırdan başlatır. */
export const resetSessionForTests = () => {
  accessToken = null;
  emit(initialSnapshot());
};
