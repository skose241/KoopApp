import { ApiError } from '../../api/http';
import { apiErrorMessage } from '../login/authErrors';
import { MAX_KG } from './milkLabels';

// Süt uçlarının hata kodları: toplu kayıtta satır bazında (errorCode), düzeltme/silmede ProblemDetails.code.
export const MilkErrorCodes = {
  QuantityInvalid: 'quantity_invalid',
  QuantityTooLarge: 'quantity_too_large',
  RecordExists: 'record_exists',
  DateInFuture: 'date_in_future',
  DateTooOld: 'date_too_old',
  MemberNotFound: 'member_not_found',
  MemberInactive: 'member_inactive',
  PeriodLocked: 'period_locked',
  ClientIdConflict: 'client_id_conflict',
  DuplicateInRequest: 'duplicate_in_request',
  NoteTooLong: 'note_too_long',
  Forbidden: 'forbidden',
  MilkRecordNotFound: 'milk_record_not_found',
  MilkEditNotOwner: 'milk_edit_not_owner',
  MilkEditDayPassed: 'milk_edit_day_passed',
} as const;

const messages: Record<string, string> = {
  [MilkErrorCodes.QuantityInvalid]:
    'Miktar geçersiz: 0’dan büyük olmalı ve en fazla 2 ondalık içermeli.',
  [MilkErrorCodes.QuantityTooLarge]: `Miktar çok büyük (en fazla ${MAX_KG} kg). Yanlış yazılmış olabilir.`,
  [MilkErrorCodes.RecordExists]:
    'Bu üye için bu gün ve vardiyada zaten kayıt var. Tabloyu yenileyip mevcut kaydı düzeltin.',
  [MilkErrorCodes.DateInFuture]: 'Gelecek tarihe süt kaydı girilemez.',
  [MilkErrorCodes.DateTooOld]:
    'Bu tarih çok eski; geçmiş tarihli kaydı yalnızca Muhasebe girebilir.',
  [MilkErrorCodes.MemberNotFound]: 'Üye bulunamadı.',
  [MilkErrorCodes.MemberInactive]:
    'Bu üye pasif; pasif üyeye süt kaydı girilemez.',
  [MilkErrorCodes.PeriodLocked]:
    'Bu tarihin hakediş ayı kilitli; kayıt eklenemez ya da değiştirilemez.',
  [MilkErrorCodes.ClientIdConflict]:
    'Bu satır daha önce farklı bir miktarla gönderilmiş. Tabloyu yenileyip kontrol edin.',
  [MilkErrorCodes.DuplicateInRequest]:
    'Aynı üye bu gönderimde birden fazla kez yer alıyor.',
  [MilkErrorCodes.NoteTooLong]: 'Not çok uzun.',
  [MilkErrorCodes.Forbidden]: 'Bu işlem için yetkiniz yok.',
  [MilkErrorCodes.MilkRecordNotFound]:
    'Kayıt bulunamadı (silinmiş olabilir). Liste yenilendi.',
  [MilkErrorCodes.MilkEditNotOwner]:
    'Bu kaydı siz girmediniz; yalnızca kendi girdiğiniz kaydı düzeltebilirsiniz. Diğer kayıtları Muhasebe düzeltir.',
  [MilkErrorCodes.MilkEditDayPassed]:
    'Kaydın girildiği gün geçti; artık yalnızca Muhasebe düzeltebilir ya da silebilir.',
};

// Satır bazlı kod -> sade Türkçe. Bilinmeyen kodda sunucunun metni, o da yoksa genel mesaj.
export const milkRowErrorMessage = (
  code: string | null | undefined,
  serverMessage?: string | null,
): string =>
  (code && messages[code]) ?? serverMessage ?? 'Bu satır kaydedilemedi.';

export const milkErrorMessage = (error: unknown, fallback: string): string => {
  if (error instanceof ApiError) {
    if (error.code && messages[error.code]) return messages[error.code];
    if (error.status === 403) return 'Bu işlem için yetkiniz yok.';
  }
  return apiErrorMessage(error, fallback);
};
