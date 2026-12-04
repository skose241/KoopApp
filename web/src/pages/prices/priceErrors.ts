import { ApiError } from '../../api/http';
import { apiErrorMessage } from '../login/authErrors';

// Ürün / fiyat / firma uçlarının hata kodları (backend ApiErrorCodes). Davranış koda göre seçilir.
export const PriceErrorCodes = {
  ProductCodeInUse: 'product_code_in_use',
  MilkProductFixed: 'milk_product_fixed',
  PriceExists: 'price_exists',
  PriceAlreadyCancelled: 'price_already_cancelled',
  SupplierInUse: 'supplier_in_use',
  SupplierNameInUse: 'supplier_name_in_use',
  PeriodLocked: 'period_locked',
  NotFound: 'not_found',
} as const;

const messages: Record<string, string> = {
  [PriceErrorCodes.ProductCodeInUse]:
    'Bu ürün kodu başka bir üründe kullanılıyor. Farklı bir kod girin.',
  [PriceErrorCodes.MilkProductFixed]:
    'Süt ürünü sistemde sabittir; kategorisi değiştirilemez, pasifleştirilemez ve yeni süt ürünü eklenemez.',
  [PriceErrorCodes.PriceExists]:
    'Bu ürün için bu geçerlilik tarihinde zaten bir fiyat var. Yanlışsa önce o fiyatı iptal edin, sonra doğrusunu girin.',
  [PriceErrorCodes.PriceAlreadyCancelled]:
    'Bu fiyat zaten iptal edilmiş. Liste yenilendi.',
  [PriceErrorCodes.SupplierInUse]:
    'Bu firma bir ya da daha fazla ürüne bağlı olduğu için silinemez. Önce ürünlerin firmasını değiştirin.',
  [PriceErrorCodes.SupplierNameInUse]:
    'Bu isimde başka bir firma zaten var. Farklı bir ad girin.',
  [PriceErrorCodes.PeriodLocked]:
    'Bu fiyat kilitli bir hakediş ayını etkilediği için iptal edilemez.',
  [PriceErrorCodes.NotFound]:
    'Kayıt bulunamadı. Sayfayı yenileyip tekrar deneyin.',
};

export const priceErrorMessage = (error: unknown, fallback: string): string => {
  if (error instanceof ApiError) {
    if (error.code && messages[error.code]) return messages[error.code];
    if (error.status === 403) return 'Bu işlem için yetkiniz yok.';
  }
  return apiErrorMessage(error, fallback);
};
