// PIN politikası. Kural, backend'deki Features/Auth/PasswordPolicy.cs ile AYNIDIR (sunucu yine son söz).
// 6 haneli PIN'in uzayı küçüktür; bu yüzden en kolay tahmin edilenler reddedilir.
// Neden her kuralı ayrı söylüyoruz: kullanıcı "neden olmadı"yı anlayıp bir sonrakini doğru seçsin.
import { normalizeTurkishMobile } from './phone';

export const PIN_LENGTH = 6;

const isSingleRepeatedDigit = (pin: string) =>
  [...pin].every((c) => c === pin[0]);

// 123456, 234567, 654321, 012345, 543210
const isSequence = (pin: string) => {
  const step = pin.charCodeAt(1) - pin.charCodeAt(0);
  if (step !== 1 && step !== -1) return false;
  for (let i = 1; i < pin.length; i++) {
    if (pin.charCodeAt(i) - pin.charCodeAt(i - 1) !== step) return false;
  }
  return true;
};

// 121212, 123123, 112233, 454545
const isRepeatedPattern = (pin: string) =>
  (pin.slice(0, 2) === pin.slice(2, 4) && pin.slice(0, 2) === pin.slice(4)) || // ababab
  pin.slice(0, 3) === pin.slice(3) || // abcabc
  (pin[0] === pin[1] && pin[2] === pin[3] && pin[4] === pin[5]); // aabbcc

// İlk 4 hane 1900-2099: doğum yılı biçimi (ör. 198503)
const looksLikeBirthYear = (pin: string) => {
  const year = Number(pin.slice(0, 4));
  return year >= 1900 && year <= 2099;
};

// Kaynak (TC / telefon) rakamlarında PIN ile aynı 6 ardışık hane var mı?
const containsWindow = (source: string | null | undefined, pin: string) =>
  !!source && source.replace(/\D/g, '').includes(pin);

export type PinContext = {
  nationalId?: string | null;
  phoneNumber?: string | null;
};

/** Türkçe hata mesajları; boşsa PIN kabul edilir. */
export const validatePin = (
  pin: string,
  context: PinContext = {},
): string[] => {
  if (pin.length !== PIN_LENGTH || !/^[0-9]+$/.test(pin)) {
    return [`PIN tam ${PIN_LENGTH} haneli rakamlardan oluşmalıdır.`];
  }

  const errors: string[] = [];
  if (isSingleRepeatedDigit(pin)) {
    errors.push('Tüm haneler aynı olamaz (ör. 111111).');
  } else if (isSequence(pin)) {
    errors.push('Ardışık rakamlar olamaz (ör. 123456 ya da 654321).');
  } else if (isRepeatedPattern(pin)) {
    errors.push('Tekrar eden desenler olamaz (ör. 121212, 123123, 112233).');
  } else if (looksLikeBirthYear(pin)) {
    errors.push('PIN 1900-2099 arası bir yılla (doğum yılı gibi) başlayamaz.');
  }

  if (containsWindow(context.nationalId, pin)) {
    errors.push('PIN, TC kimlik numaranızın bir parçası olamaz.');
  }
  // Backend telefonu E.164 (+90...) saklar; aynı biçimle karşılaştırıyoruz
  const phone =
    normalizeTurkishMobile(context.phoneNumber) ?? context.phoneNumber;
  if (containsWindow(phone, pin)) {
    errors.push('PIN, telefon numaranızın bir parçası olamaz.');
  }
  return errors;
};
