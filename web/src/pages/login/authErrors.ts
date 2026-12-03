import { ApiError } from '../../api/http';

export const NETWORK_ERROR_MESSAGE =
  'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.';

// Backend ProblemDetails: `title` kısa sabit metin, kullanıcıya gösterilecek açıklama `detail`,
// ayırt edici alan `code`. Davranış HER ZAMAN code'a göre seçilir (durum koduna/metne göre değil).
export const ErrorCodes = {
  InvalidCredentials: 'invalid_credentials',
  AccountLocked: 'account_locked',
  OtpCooldown: 'otp_cooldown',
  RateLimited: 'rate_limited',
  InvalidCode: 'invalid_code',
  WeakPassword: 'weak_password',
  ImportBusy: 'import_busy',
  ImportConflict: 'import_conflict',
  ValidationError: 'validation_error',
  BadRequest: 'bad_request',
  ServerError: 'server_error',
} as const;

export const ACCOUNT_LOCKED_MESSAGE =
  "Çok fazla hatalı deneme. Hesabınız geçici olarak kilitlendi, 15 dakika sonra tekrar deneyin ya da 'PIN'imi unuttum'u kullanın.";
export const RATE_LIMITED_MESSAGE =
  'Çok fazla istek gönderildi, lütfen biraz bekleyin.';

export const retryAfterSeconds = (error: unknown): number | undefined =>
  error instanceof ApiError ? error.retryAfterSeconds : undefined;

// Kullanıcıya gösterilecek metin: önce detail, yoksa title. Doğrulama hatasında (validation_error)
// asıl mesajlar alan bazlı `errors` içindedir.
export const apiErrorMessage = (error: unknown, fallback: string): string => {
  if (!(error instanceof ApiError)) return NETWORK_ERROR_MESSAGE;
  if (error.code === ErrorCodes.RateLimited) return RATE_LIMITED_MESSAGE;
  if (error.code === ErrorCodes.ValidationError || !error.detail) {
    const fields = Object.values(error.errors ?? {}).flat();
    if (fields.length > 0) return [...new Set(fields)].join(' ');
  }
  return error.detail ?? error.title ?? fallback;
};

export type LoginFailure =
  | { kind: 'invalid'; message: string } // 401 invalid_credentials
  | { kind: 'locked' } // 429 account_locked
  | { kind: 'other'; message: string };

// Tüm başarısız girişler (yanlış PIN, kayıtsız TC, pasif, aktivasyon bekleyen, PIN'i geçersiz) tek 401'dir
// (kullanıcı numaralandırma yok); backend'in detail metni zaten "PIN'imi unuttum"u önerir.
export const classifyLoginError = (error: unknown): LoginFailure => {
  if (error instanceof ApiError) {
    if (error.code === ErrorCodes.InvalidCredentials) {
      return {
        kind: 'invalid',
        message: error.detail ?? 'TC kimlik numarası veya PIN hatalı.',
      };
    }
    if (error.code === ErrorCodes.AccountLocked) return { kind: 'locked' };
  }
  return {
    kind: 'other',
    message: apiErrorMessage(error, 'Giriş yapılamadı. Lütfen tekrar deneyin.'),
  };
};
