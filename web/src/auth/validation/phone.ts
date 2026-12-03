// Türkiye cep telefonu. Kural backend'deki TurkishMobileNumber.TryNormalize ile aynıdır:
// 05xx..., 5xx..., 905xx..., +905xx..., 00905xx...; boşluk, tire, nokta, parantez serbest.
// Sabit hatlar (0212...) reddedilir: SMS ulaşmaz.

/** Geçerliyse E.164 ("+905xxxxxxxxx"), değilse null. */
export const normalizeTurkishMobile = (
  raw: string | null | undefined,
): string | null => {
  if (!raw || raw.trim() === '') return null;

  let digits = '';
  for (let i = 0; i < raw.length; i++) {
    const c = raw[i];
    if (c >= '0' && c <= '9') digits += c;
    else if (c === '+' && i === 0)
      continue; // başta tek '+' serbest
    else if (' -.() '.includes(c))
      continue; // biçimlendirme karakteri
    else return null;
  }

  if (digits.startsWith('00')) digits = digits.slice(2);
  if (digits.length === 12 && digits.startsWith('90')) digits = digits.slice(2);
  else if (digits.length === 11 && digits[0] === '0') digits = digits.slice(1);

  // Cep numaraları 5 ile başlar ve 10 hanedir
  if (digits.length !== 10 || digits[0] !== '5') return null;
  return `+90${digits}`;
};

export const phoneError = (value: string | null | undefined): string | null =>
  normalizeTurkishMobile(value)
    ? null
    : 'Geçerli bir cep telefonu numarası girin (ör. 05xx xxx xx xx).';
