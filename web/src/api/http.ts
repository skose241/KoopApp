// Orval'ın ürettiği tüm istemci fonksiyonları isteği bu fonksiyon üzerinden yapar.
// Taban adres, Bearer başlığı ve 401'de oturum yenileme tek yerde yönetilsin diye böyle.
import {
  clearSession,
  getAccessToken,
  getSessionGeneration,
  getRefreshToken,
  setSession,
} from '../auth/session';
import type { AuthSessionResponse } from './generated/model';

const API_BASE_URL: string =
  import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080';

// Giriş/aktivasyon/refresh gibi auth uçları anonimdir: onlara Bearer eklenmez ve
// 401 aldıklarında (ör. yanlış PIN) oturum yenileme DENENMEZ.
const isAuthEndpoint = (url: string) => url.startsWith('/api/auth/');

// --- Oturum yenileme (single-flight) ---
// ÖNEMLİ: backend refresh token'ı her kullanımda döndürür (rotation) ve aynı token İKİ KEZ
// kullanılırsa tüm oturum ailesini iptal eder. Aynı anda birden çok istek 401 alırsa hepsi
// aynı yenileme çağrısını bekler; refresh tam bir kez gider.
let refreshInFlight: Promise<void> | null = null;

export const refreshSession = (): Promise<void> => {
  refreshInFlight ??= doRefresh().finally(() => {
    refreshInFlight = null;
  });
  return refreshInFlight;
};

const doRefresh = async (): Promise<void> => {
  const token = getRefreshToken();
  if (!token) {
    clearSession('expired');
    throw new ApiError(401, undefined, { title: 'Oturum bulunamadı' });
  }

  // Oturum nesli: yanıt gelene kadar çıkış/başka giriş olduysa sonuç YOK sayılır
  const generation = getSessionGeneration();

  // customFetch DEĞİL ham fetch: customFetch'in 401 mantığına dönüp sonsuz döngü olmasın
  const response = await fetch(`${API_BASE_URL}/api/auth/refresh`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ refreshToken: token }),
  });

  if (generation !== getSessionGeneration()) {
    // Yenileme uçuştayken oturum kapatıldı (çıkış ya da süre dolması). Gelen yeni token'ları saklamak
    // kullanıcıyı çıkış yaptıktan sonra yeniden "girişli" gösterirdi; bu yüzden atılır.
    throw new ApiError(401, undefined, { title: 'Oturum kapatıldı' });
  }
  if (response.ok) {
    setSession((await response.json()) as AuthSessionResponse);
    return;
  }
  // Refresh token geçersiz/süresi dolmuş/iptal: oturum gerçekten bitti.
  if (response.status === 400 || response.status === 401) {
    clearSession('expired');
    throw new ApiError(response.status, undefined, {
      title: 'Oturumunuz sona erdi',
    });
  }
  // 429/5xx: geçici sorun; token tüketilmemiş olabilir. Oturumu silmeyip hatayı yukarı taşıyoruz.
  throw new ApiError(response.status, undefined);
};

const send = (url: string, options: RequestInit, token: string | null) => {
  const headers = new Headers(options.headers);
  if (token) headers.set('Authorization', `Bearer ${token}`);
  return fetch(`${API_BASE_URL}${url}`, { ...options, headers });
};

export const customFetch = async <T>(
  url: string,
  options: RequestInit,
): Promise<T> => {
  const authEndpoint = isAuthEndpoint(url);
  const tokenUsed = authEndpoint ? null : getAccessToken();
  let response = await send(url, options, tokenUsed);

  if (response.status === 401 && !authEndpoint) {
    let refreshed = true;
    try {
      // Bu istek gönderildiğinden beri başka bir istek token'ı zaten yenilediyse
      // tekrar yenilemeyiz; yenilenmiş token'la doğrudan tekrar deneriz.
      const current = getAccessToken();
      if (current === null || current === tokenUsed) await refreshSession();
    } catch {
      // Yenileme başarısız: oturum temizlendi (ya da geçici hata). İlk 401 hataya çevrilir.
      refreshed = false;
    }
    if (refreshed) response = await send(url, options, getAccessToken());
  }

  // Gövde yoksa (204/205/304 ya da boş yanıt) `undefined` döneriz: "veri yok" ile
  // "boş nesne geldi" ayrılabilsin; `{}` dönmek tip güvenliğini sessizce bozardı.
  const text = [204, 205, 304].includes(response.status)
    ? ''
    : await response.text();

  let data: unknown = undefined;
  if (text) {
    try {
      data = JSON.parse(text);
    } catch {
      // Ör. bir proxy'nin ya da yük dengeleyicinin HTML hata sayfası.
      // Ham SyntaxError yerine, durum kodunu taşıyan anlaşılır bir hata veriyoruz.
      throw new ApiError(response.status, undefined, {
        title: 'Sunucudan beklenmeyen yanıt alındı',
      });
    }
  }

  // Başarısız yanıtları hataya çeviriyoruz ki TanStack Query `isError` olarak görsün.
  if (!response.ok) {
    throw new ApiError(response.status, data);
  }

  // Orval fetch istemcisi { data, status, headers } şeklinde bir nesne bekler.
  return { data, status: response.status, headers: response.headers } as T;
};

// Backend hataları RFC 9457 "problem details" biçiminde döner
// (application/problem+json): title, detail ve doğrulama için errors alanı.
// Faz 1'de form hatalarını `errors` üzerinden alan alan göstereceğiz.
export type ProblemDetails = {
  title?: string;
  detail?: string;
  // Makine okunur hata kodu (ör. invalid_credentials, account_locked, otp_cooldown). İstemci davranışını
  // durum koduna ya da metne değil BU koda göre seçer; metin (detail) yalnızca kullanıcıya gösterilir.
  code?: string;
  retryAfterSeconds?: number;
  errors?: Record<string, string[]>;
};

export class ApiError extends Error {
  readonly status: number;
  readonly body: unknown;
  readonly title?: string;
  readonly detail?: string;
  readonly code?: string;
  readonly retryAfterSeconds?: number;
  readonly errors?: Record<string, string[]>;

  constructor(status: number, body: unknown, problem?: ProblemDetails) {
    const p = problem ?? extractProblem(body);
    super(p.title ?? `API hatası (HTTP ${status})`);
    this.status = status;
    this.body = body;
    this.title = p.title;
    this.detail = p.detail;
    this.code = p.code;
    this.retryAfterSeconds = p.retryAfterSeconds;
    this.errors = p.errors;
  }
}

const extractProblem = (body: unknown): ProblemDetails => {
  if (typeof body !== 'object' || body === null) return {};
  const b = body as Record<string, unknown>;
  return {
    title: typeof b.title === 'string' ? b.title : undefined,
    detail: typeof b.detail === 'string' ? b.detail : undefined,
    code: typeof b.code === 'string' ? b.code : undefined,
    retryAfterSeconds:
      typeof b.retryAfterSeconds === 'number' ? b.retryAfterSeconds : undefined,
    errors:
      typeof b.errors === 'object' && b.errors !== null
        ? (b.errors as Record<string, string[]>)
        : undefined,
  };
};
