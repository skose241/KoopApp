import type { ProductCategory, ProductUnit } from '../../api/generated/model';

export const categoryLabel: Record<ProductCategory, string> = {
  Milk: 'Süt',
  Feed: 'Yem',
  Fertilizer: 'Gübre',
  Medicine: 'İlaç',
  Water: 'Su',
  Machine: 'Makine',
};

export const unitLabel: Record<ProductUnit, string> = {
  Kg: 'kg',
  Bag: 'çuval',
  Piece: 'adet',
  Hour: 'saat',
};

// Birim kategoriden türetilir (CLAUDE.md "Verilen Hizmetlerdeki Tanımlamalar"); ürün eklerken
// kullanıcıya hangi birimle fiyatlanacağını göstermek için. Asıl kararı sunucu verir.
export const unitOfCategory: Record<ProductCategory, ProductUnit> = {
  Milk: 'Kg',
  Feed: 'Bag',
  Fertilizer: 'Bag',
  Medicine: 'Piece',
  Water: 'Hour',
  Machine: 'Hour',
};

// Süt ürünü sistemde tek ve sabittir: eklenemez, kategorisi/durumu değişmez.
export const MILK_CATEGORY: ProductCategory = 'Milk';

export const priceSourceLabel = (source: string): string => {
  switch (source.toLowerCase()) {
    case 'manual':
      return 'Elle girildi';
    case 'excel':
      return 'Excel';
    default:
      return source;
  }
};
