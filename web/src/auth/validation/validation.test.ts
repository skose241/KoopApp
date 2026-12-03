import { describe, expect, it } from 'vitest';
import { checkNationalId, nationalIdError } from './nationalId';
import { normalizeTurkishMobile } from './phone';
import { validatePin } from './pin';

// Örnekler backend testlerinden alınmıştır (NationalIdValidatorTests, TurkishMobileNumberTests, PasswordPolicyTests).
describe('TC kimlik no', () => {
  it('bilinen algoritma örneği geçerli', () => {
    expect(checkNationalId('12345678264')).toBe('Valid');
    expect(nationalIdError('12345678264')).toBeNull();
  });

  it('10. ya da 11. hane bozulursa InvalidChecksum', () => {
    expect(checkNationalId('12345678265')).toBe('InvalidChecksum'); // 11. hane
    expect(checkNationalId('12345678274')).toBe('InvalidChecksum'); // 10. hane
    expect(nationalIdError('12345678265')).toMatch(/geçerli değil/);
  });

  it('backend geliştirme admin TC numarası (bootstrap) algoritmaya uyar', () => {
    expect(checkNationalId('10000000078')).toBe('Valid');
  });

  it.each([
    [null, 'InvalidLength'],
    ['', 'InvalidLength'],
    ['1234567890', 'InvalidLength'],
    ['123456789012', 'InvalidLength'],
    ['1234567890a', 'NonDigit'],
    ['12345 78264', 'NonDigit'],
    ['02345678264', 'LeadingZero'],
  ] as const)('%s -> %s', (value, expected) => {
    expect(checkNationalId(value)).toBe(expected);
  });

  it('hata mesajları Türkçe ve nedeni söyler', () => {
    expect(nationalIdError('123')).toBe(
      'TC kimlik numarası 11 haneli olmalıdır.',
    );
    expect(nationalIdError('1234567890a')).toMatch(/yalnızca rakam/);
    expect(nationalIdError('02345678264')).toMatch(/ilk hanesi 0/);
  });
});

describe('Cep telefonu', () => {
  it.each([
    '05551234567',
    '5551234567',
    '+905551234567',
    '905551234567',
    '00905551234567',
    '0555 123 45 67',
    '(0555) 123-45-67',
    '+90 555 123 45 67',
  ])('%s geçerli ve +905551234567 olur', (raw) => {
    expect(normalizeTurkishMobile(raw)).toBe('+905551234567');
  });

  it.each([
    '',
    '   ',
    '02121234567',
    '0555123456',
    '055512345678',
    '0555abc4567',
    '+445551234567',
  ])('%j geçersiz', (raw) => {
    expect(normalizeTurkishMobile(raw)).toBeNull();
  });
});

describe('PIN politikası', () => {
  const ctx = { nationalId: '10000000078', phoneNumber: '+905550000001' };

  it.each(['739518', '482916', '905173', '189912', '210001'])(
    '%s kabul edilir',
    (pin) => {
      expect(validatePin(pin, ctx)).toEqual([]);
    },
  );

  it.each(['', '12345', '1234567', '73951a', 'abcdef', '73 518'])(
    '%j biçim hatası',
    (pin) => {
      expect(validatePin(pin, ctx)).toEqual([
        'PIN tam 6 haneli rakamlardan oluşmalıdır.',
      ]);
    },
  );

  it.each([
    ['111111', /aynı/],
    ['000000', /aynı/],
    ['123456', /Ardışık/],
    ['234567', /Ardışık/],
    ['654321', /Ardışık/],
    ['012345', /Ardışık/],
    ['543210', /Ardışık/],
    ['121212', /Tekrar/],
    ['123123', /Tekrar/],
    ['112233', /Tekrar/],
    ['454545', /Tekrar/],
    ['198503', /1900-2099/],
    ['190001', /1900-2099/],
    ['209912', /1900-2099/],
    ['200105', /1900-2099/],
  ])('%s reddedilir ve nedeni söylenir', (pin, reason) => {
    const errors = validatePin(pin); // bağlam yok: yalnızca kolay-PIN kuralları
    expect(errors).toHaveLength(1);
    expect(errors[0]).toMatch(reason);
  });

  it("TC'nin herhangi 6 ardışık hanesi reddedilir", () => {
    const tc = '10000000078';
    for (let i = 0; i + 6 <= tc.length; i++) {
      expect(
        validatePin(tc.slice(i, i + 6), { nationalId: tc }).join(' '),
      ).toMatch(/TC/);
    }
  });

  it('telefonun 6 ardışık hanesi her yazımda reddedilir (önek dahil)', () => {
    const digits = '905550000001';
    for (let i = 0; i + 6 <= digits.length; i++) {
      expect(
        validatePin(digits.slice(i, i + 6), {
          phoneNumber: '+905550000001',
        }).join(' '),
      ).toMatch(/telefon/);
    }
    expect(
      validatePin('555000', { phoneNumber: '0555 000 00 01' }).join(' '),
    ).toMatch(/telefon/);
  });
});
