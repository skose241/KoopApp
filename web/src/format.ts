import dayjs, { TURKEY_TZ } from './dayjs';

// Para ve miktar gösterimi tek yerde: Türkçe biçim (binlik nokta, ondalık virgül).
// Burada HESAP YAPILMAZ; sunucunun döndürdüğü değer yalnızca biçimlenir.
const moneyFormat = new Intl.NumberFormat('tr-TR', {
  style: 'currency',
  currency: 'TRY',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
// Birim fiyat kuruşun altını da taşıyabilir (örn. 18,7550 ₺/kg): en az 2, en çok 4 ondalık.
const unitPriceFormat = new Intl.NumberFormat('tr-TR', {
  style: 'currency',
  currency: 'TRY',
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
});
const kgFormat = new Intl.NumberFormat('tr-TR', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 2,
});

export const formatMoney = (value: number) => moneyFormat.format(value);
export const formatUnitPrice = (value: number) => unitPriceFormat.format(value);
export const formatKg = (value: number) => `${kgFormat.format(value)} kg`;
export const formatNumber = (value: number) => kgFormat.format(value);

export const DATE_FORMAT = 'YYYY-MM-DD'; // API tarih biçimi
export const DISPLAY_DATE_FORMAT = 'DD.MM.YYYY';

// "2026-12-04" -> "04.12.2026"
export const formatDate = (isoDate: string) =>
  dayjs(isoDate).format(DISPLAY_DATE_FORMAT);

// Bugünün Türkiye tarihi (tarayıcının saat dilimi yanlış olsa bile doğru gün).
export const todayTurkey = (): string =>
  dayjs().tz(TURKEY_TZ).format(DATE_FORMAT);

// Türkiye saatine göre öğleden önce sabah, sonra akşam vardiyası varsayılır.
export const guessShift = (): 'Morning' | 'Evening' =>
  dayjs().tz(TURKEY_TZ).hour() < 12 ? 'Morning' : 'Evening';
