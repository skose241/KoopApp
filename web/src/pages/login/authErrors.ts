import { ApiError } from '../../api/http';

export const NETWORK_ERROR_MESSAGE =
  'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.';

// Backend 429 yanıtında retryAfterSeconds uzantısını gönderir (OTP isteği için).
export const retryAfterSeconds = (error: unknown): number | undefined => {
  if (!(error instanceof ApiError)) return undefined;
  const body = error.body as { retryAfterSeconds?: unknown } | undefined;
  return typeof body?.retryAfterSeconds === 'number'
    ? body.retryAfterSeconds
    : undefined;
};

export type LoginFailure =
  | { kind: 'invalid' } // 401
  | { kind: 'locked' } // 429
  | { kind: 'pinInvalidated' } // 403
  | { kind: 'other'; message: string };

// Backend'in gerçek kodları (AuthEndpoints.ToSession): 401 TC/PIN hatalı (tek mesaj; kullanıcı
// numaralandırma yok), 429 kilitli (5 yanlış = 15 dk), 403 PIN geçersiz kılındı (3 ardışık kilit),
// 400 biçim hatası.
export const classifyLoginError = (error: unknown): LoginFailure => {
  if (error instanceof ApiError) {
    if (error.status === 401) return { kind: 'invalid' };
    if (error.status === 429) return { kind: 'locked' };
    if (error.status === 403) return { kind: 'pinInvalidated' };
    return { kind: 'other', message: apiErrorMessage(error, error.message) };
  }
  return { kind: 'other', message: NETWORK_ERROR_MESSAGE };
};

export const apiErrorMessage = (error: unknown, fallback: string): string => {
  if (error instanceof ApiError) {
    // FluentValidation 400'ü: title "Doğrulama hatası", asıl Türkçe mesajlar errors içindedir
    const details = Object.values(error.errors ?? {}).flat();
    if (details.length > 0) return [...new Set(details)].join(' ');
    // Sunucu Türkçe başlık veriyorsa onu kullan; "API hatası (HTTP ..)" gibi teknik metni değil
    return error.title ?? fallback;
  }
  return NETWORK_ERROR_MESSAGE;
};
