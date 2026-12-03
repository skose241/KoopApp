import type { Rule } from 'antd/es/form';
import type { ZodType } from 'zod';

// Ant Design Form kuralı olarak Zod şeması: ilk hata mesajı alanın altında gösterilir.
export const zodRule =
  (schema: ZodType): Rule =>
  () => ({
    validator: async (_rule, value: unknown) => {
      const result = schema.safeParse(value ?? '');
      if (!result.success) throw new Error(result.error.issues[0].message);
    },
  });
