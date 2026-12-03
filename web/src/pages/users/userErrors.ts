import { ApiError } from '../../api/http';
import { apiErrorMessage } from '../login/authErrors';

// Kullanıcı/rol/telefon uçlarının hata kodları (backend ApiErrorCodes). Davranış durum koduna ya da
// sunucu metnine değil koda göre seçilir; metin burada sade Türkçe ile verilir.
export const UserErrorCodes = {
  NationalIdInUse: 'national_id_in_use',
  PhoneInUse: 'phone_in_use',
  PhoneUnchanged: 'phone_unchanged',
  AdminFinancialConflict: 'admin_financial_conflict',
  LastAdmin: 'last_admin',
  RoleAlreadyAssigned: 'role_already_assigned',
  RoleNotAssigned: 'role_not_assigned',
  ProposalExists: 'proposal_exists',
  ProposalNotPending: 'proposal_not_pending',
  RoleUnassignable: 'role_unassignable',
  NoNationalId: 'no_national_id',
  NotFound: 'not_found',
  InvalidCode: 'invalid_code',
  SmsUnavailable: 'sms_unavailable',
  OtpCooldown: 'otp_cooldown',
  RateLimited: 'rate_limited',
} as const;

const messages: Record<string, string> = {
  [UserErrorCodes.NationalIdInUse]:
    'Bu TC kimlik numarasıyla kayıtlı bir hesap zaten var. Kişi üyeyse Kullanıcılar listesinden bulup rol verin.',
  [UserErrorCodes.PhoneInUse]:
    'Bu telefon numarası başka bir kişiye ait. Bir telefon yalnızca bir kişide olabilir.',
  [UserErrorCodes.PhoneUnchanged]:
    'Yeni telefon numarası şu anki numarayla aynı. Farklı bir numara girin.',
  [UserErrorCodes.AdminFinancialConflict]:
    'Yönetici (Admin) rolü ile mali bir rol aynı kişide olamaz. Yönetici, mali bilgileri göremez.',
  [UserErrorCodes.LastAdmin]:
    'Sistemde en az bir aktif Yönetici (Admin) kalmalı. Bu işlem son Yöneticiyi etkilediği için yapılamaz.',
  [UserErrorCodes.RoleAlreadyAssigned]: 'Bu rol kişide zaten var.',
  [UserErrorCodes.RoleNotAssigned]: 'Bu rol kişide yok; liste yenilendi.',
  [UserErrorCodes.ProposalExists]:
    'Bu kişi için bu rolde zaten onay bekleyen bir öneri var.',
  [UserErrorCodes.ProposalNotPending]:
    'Bu öneri artık beklemede değil (karar verilmiş ya da geri çekilmiş). Liste yenilendi.',
  [UserErrorCodes.RoleUnassignable]:
    'Bu rol hem Yönetici hem mali yetki içerdiği için hiç kimseye verilemez.',
  [UserErrorCodes.NoNationalId]:
    'Bu hesabın TC kimlik numarası kayıtlı değil, telefon değiştirilemez.',
  [UserErrorCodes.NotFound]:
    'Kayıt bulunamadı. Sayfayı yenileyip tekrar deneyin.',
  [UserErrorCodes.InvalidCode]:
    'Girilen kod hatalı ya da süresi dolmuş. Kodu kontrol edin ya da yeni kod isteyin.',
  [UserErrorCodes.SmsUnavailable]:
    'SMS şu anda gönderilemiyor. Biraz sonra tekrar deneyin.',
};

export const userErrorCode = (error: unknown): string | undefined =>
  error instanceof ApiError ? error.code : undefined;

export const userErrorMessage = (error: unknown, fallback: string): string => {
  if (error instanceof ApiError) {
    if (error.code === UserErrorCodes.OtpCooldown) {
      return `Çok sık kod istendi. ${error.retryAfterSeconds ?? 60} saniye sonra tekrar deneyin.`;
    }
    if (error.code === UserErrorCodes.RateLimited || error.status === 429) {
      return 'Bu telefon için çok fazla kod istendi. Lütfen biraz bekleyip tekrar deneyin.';
    }
    if (error.code && messages[error.code]) return messages[error.code];
    if (error.status === 403) return 'Bu işlem için yetkiniz yok.';
    if (error.status === 503) return messages[UserErrorCodes.SmsUnavailable];
  }
  return apiErrorMessage(error, fallback);
};
