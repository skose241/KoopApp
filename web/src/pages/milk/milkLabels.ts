import type { MilkShift, MilkSource } from '../../api/generated/model';

export const shiftLabel: Record<MilkShift, string> = {
  Morning: 'Sabah',
  Evening: 'Akşam',
};

export const sourceLabel: Record<MilkSource, string> = {
  Employee: 'Çalışan',
  Device: 'Cihaz',
  Excel: 'Excel',
};

// Tek vardiyada üst sınır (docs/sut-ve-fiyat-kurallari.md §2): yanlış yazımı yakalar.
export const MAX_KG = 2000;
