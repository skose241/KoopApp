import { AccountStatus } from '../../api/generated/model';

export const accountStatusLabel: Record<AccountStatus & string, string> = {
  PendingActivation: 'Aktivasyon bekliyor',
  Active: 'Aktif',
  PasswordResetRequired: 'PIN sıfırlama gerekli',
};

export const accountStatusColor: Record<AccountStatus & string, string> = {
  PendingActivation: 'gold',
  Active: 'green',
  PasswordResetRequired: 'orange',
};
