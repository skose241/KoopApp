import type {
  PriceDto,
  ProductDto,
  ShiftSheetDto,
  SupplierDto,
} from '../api/generated/model';
import dayjs from '../dayjs';
import { DATE_FORMAT, todayTurkey } from '../format';

// Testler sahte veriyle çalışır; gerçek kişi/firma bilgisi yoktur.

export const makeProduct = (over: Partial<ProductDto> = {}): ProductDto => ({
  id: 'p-feed',
  code: 'YEM-1',
  name: 'Besi Yemi',
  category: 'Feed',
  unit: 'Bag',
  supplierId: 's1',
  supplierName: 'Örnek Yem A.Ş.',
  isActive: true,
  currentUnitPrice: 1250.5,
  currentPriceEffectiveFrom: '2026-11-01',
  ...over,
});

export const milkProduct = (over: Partial<ProductDto> = {}): ProductDto =>
  makeProduct({
    id: 'p-milk',
    code: 'SUT',
    name: 'Çiğ Süt',
    category: 'Milk',
    unit: 'Kg',
    supplierId: null,
    supplierName: null,
    currentUnitPrice: 18.755,
    ...over,
  });

export const makePrice = (over: Partial<PriceDto> = {}): PriceDto => ({
  id: 'pr1',
  productId: 'p-feed',
  effectiveFrom: '2026-11-01',
  validUntil: null,
  unitPrice: 1250.5,
  source: 'Manual',
  isCancelled: false,
  cancelledAtUtc: null,
  cancelReason: null,
  createdByUserId: 'u1',
  cancelledByUserId: null,
  createdAtUtc: '2026-10-30T09:00:00Z',
  ...over,
});

export const makeSupplier = (over: Partial<SupplierDto> = {}): SupplierDto => ({
  id: 's1',
  name: 'Örnek Yem A.Ş.',
  contractStart: '2026-01-01',
  contractEnd: '2026-12-31',
  note: 'Yıllık sözleşme',
  ...over,
});

export const makeSheet = (
  over: Partial<ShiftSheetDto> = {},
): ShiftSheetDto => ({
  date: todayTurkey(),
  shift: 'Morning',
  canEnter: true,
  rows: [
    {
      memberId: 'm1',
      memberCode: 'KOY-001',
      fullName: 'Ali Veli',
      record: null,
    },
    {
      memberId: 'm2',
      memberCode: 'KOY-002',
      fullName: 'Ayşe Demir',
      record: null,
    },
    {
      memberId: 'm3',
      memberCode: 'KOY-003',
      fullName: 'Can Yıldız',
      record: null,
    },
  ],
  ...over,
});

/** Gün farkı verilen tarihin "GG.AA.YYYY" yazımı (DatePicker'a yazmak için) */
export const displayDate = (daysAgo: number) =>
  dayjs(todayTurkey()).subtract(daysAgo, 'day').format('DD.MM.YYYY');

export const isoDate = (daysAgo: number) =>
  dayjs(todayTurkey()).subtract(daysAgo, 'day').format(DATE_FORMAT);
