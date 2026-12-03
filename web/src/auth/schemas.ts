// Giriş ekranı form şemaları (Zod). Kurallar validation/ altındaki modüllerdedir;
// burada yalnızca Zod'a bağlanır. Sunucu yine son sözü söyler.
import { z } from 'zod';
import { nationalIdError } from './validation/nationalId';
import { phoneError } from './validation/phone';
import { PIN_LENGTH, validatePin } from './validation/pin';

export const nationalIdSchema = z
  .string()
  .trim()
  .min(1, 'TC kimlik numarası gerekli.')
  .superRefine((v, ctx) => {
    const message = nationalIdError(v);
    if (message) ctx.addIssue({ code: 'custom', message });
  });

export const phoneSchema = z
  .string()
  .trim()
  .min(1, 'Telefon numarası gerekli.')
  .superRefine((v, ctx) => {
    const message = phoneError(v);
    if (message) ctx.addIssue({ code: 'custom', message });
  });

// Girişte yalnızca biçim denetlenir: PIN'in "kolay" olması giriş için sorun değil
// (eski/kayıtlı PIN kolay olabilir); yalnızca yeni PIN belirlerken uygulanır.
export const loginPinSchema = z
  .string()
  .regex(
    new RegExp(`^[0-9]{${PIN_LENGTH}}$`),
    `PIN ${PIN_LENGTH} haneli olmalıdır.`,
  );

export const otpCodeSchema = z
  .string()
  .regex(/^[0-9]{6}$/, 'SMS kodu 6 haneli olmalıdır.');

export const loginSchema = z.object({
  nationalId: nationalIdSchema,
  pin: loginPinSchema,
});

export const identitySchema = z.object({
  nationalId: nationalIdSchema,
  phoneNumber: phoneSchema,
});

export const newPinSchema = (context: {
  nationalId: string;
  phoneNumber: string;
}) =>
  z.object({ pin: z.string(), pinRepeat: z.string() }).superRefine((v, ctx) => {
    for (const message of validatePin(v.pin, context)) {
      ctx.addIssue({ code: 'custom', message, path: ['pin'] });
    }
    if (v.pin !== v.pinRepeat) {
      ctx.addIssue({
        code: 'custom',
        message: 'PIN ve PIN tekrarı aynı olmalıdır.',
        path: ['pinRepeat'],
      });
    }
  });
