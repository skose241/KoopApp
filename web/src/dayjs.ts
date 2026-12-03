import dayjs from 'dayjs';
import 'dayjs/locale/tr';
import timezone from 'dayjs/plugin/timezone';
import utc from 'dayjs/plugin/utc';

dayjs.extend(utc);
dayjs.extend(timezone);
dayjs.locale('tr');

// Sunucu saatleri UTC gelir; kullanıcıya her zaman Türkiye saatiyle gösteriyoruz
// (tarayıcının saat dilimi yanlış ayarlı olsa bile doğru görünsün diye).
export const TURKEY_TZ = 'Europe/Istanbul';

export const formatTurkeyTime = (utcIso: string) =>
  dayjs(utcIso).tz(TURKEY_TZ).format('DD.MM.YYYY HH:mm:ss');

export default dayjs;
