// T.C. kimlik no doğrulaması. Kural, backend'deki
// backend/src/KoopApp.Domain/Members/NationalIdValidator.cs ile AYNIDIR (sunucu yine son söz).
// Neden istemcide de: yazım hatasını sunucuya gitmeden, nedenini söyleyerek yakalamak.

export type NationalIdCheck =
  'Valid' | 'InvalidLength' | 'NonDigit' | 'LeadingZero' | 'InvalidChecksum';

export const checkNationalId = (
  value: string | null | undefined,
): NationalIdCheck => {
  if (value == null || value.length !== 11) return 'InvalidLength';
  if (!/^[0-9]+$/.test(value)) return 'NonDigit';
  if (value[0] === '0') return 'LeadingZero';

  const d = [...value].map(Number);
  // 10. hane = ((1,3,5,7,9. hanelerin toplamı * 7) - (2,4,6,8. hanelerin toplamı)) mod 10
  const odd = d[0] + d[2] + d[4] + d[6] + d[8];
  const even = d[1] + d[3] + d[5] + d[7];
  // JS'te % negatif sonuç verebilir (C#'taki gibi); 0..9'a çekiyoruz
  const tenth = (((odd * 7 - even) % 10) + 10) % 10;
  // 11. hane = ilk 10 hanenin toplamı mod 10
  const eleventh = (odd + even + d[9]) % 10;

  return d[9] === tenth && d[10] === eleventh ? 'Valid' : 'InvalidChecksum';
};

// Geliştirmede örnek veri algoritmaya uymayan sahte TC içerir (backend'de
// MemberImport:ValidateNationalIdChecksum=false ile aynı gerekçe). Üretimde kontrol HER ZAMAN açık;
// kapatma yalnızca web/.env.development içindeki bayrakla mümkündür.
const enforceChecksum =
  import.meta.env.VITE_VALIDATE_NATIONAL_ID_CHECKSUM !== 'false';

/** Kullanıcıya gösterilecek Türkçe neden; geçerliyse null. */
export const nationalIdError = (
  value: string | null | undefined,
): string | null => {
  switch (checkNationalId(value)) {
    case 'Valid':
      return null;
    case 'InvalidLength':
      return 'TC kimlik numarası 11 haneli olmalıdır.';
    case 'NonDigit':
      return 'TC kimlik numarası yalnızca rakamlardan oluşmalıdır.';
    case 'LeadingZero':
      return 'TC kimlik numarasının ilk hanesi 0 olamaz.';
    case 'InvalidChecksum':
      return enforceChecksum
        ? 'Bu TC kimlik numarası geçerli değil. Lütfen rakamları kontrol edin.'
        : null;
  }
};
