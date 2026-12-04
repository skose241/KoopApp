import { Line } from '@ant-design/charts';
import type { PriceHistoryPoint } from '../../api/generated/model';
import { formatDate, formatUnitPrice } from '../../format';

type Props = {
  points: PriceHistoryPoint[];
  /** Çizginin biteceği tarih (seçilen aralığın sonu): son fiyat o güne kadar sürer. */
  to: string;
  unitText: string;
};

// Zamana bağlı fiyat grafiği. Fiyat bir sonraki fiyata kadar SABİTTİR; bu yüzden eğri değil
// basamaklı (step) çizgi kullanılır (shapeField: 'hv').
// Bu dosya ayrı yüklenir (lazy): grafik kütüphanesi yalnızca fiyat ayrıntısı açılınca iner.
export default function PriceChart({ points, to, unitText }: Props) {
  const data = points.map((p) => ({
    date: p.effectiveFrom,
    price: p.unitPrice,
  }));
  const last = points[points.length - 1];
  // Son basamağın düz uzayabilmesi için aralık sonuna bir uç nokta eklenir (yeni fiyat anlamına gelmez).
  if (last && last.effectiveFrom < to) {
    data.push({ date: to, price: last.unitPrice });
  }

  return (
    <Line
      data={data}
      xField="date"
      yField="price"
      shapeField="hv"
      height={300}
      point={{ shapeField: 'circle', sizeField: 3 }}
      axis={{
        x: { labelFormatter: (d: string) => formatDate(d) },
        y: {
          title: `Birim fiyat (₺/${unitText})`,
          labelFormatter: (v: number) => formatUnitPrice(v),
        },
      }}
      tooltip={{
        title: (d: { date: string }) => formatDate(d.date),
        items: [
          {
            channel: 'y',
            name: 'Birim fiyat',
            valueFormatter: (v: number) =>
              `${formatUnitPrice(v)} / ${unitText}`,
          },
        ],
      }}
    />
  );
}
