import { useQueryClient } from '@tanstack/react-query';
import { Button, Statistic, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router-dom';
import { importPrices, previewPriceImport } from '../../api/generated/koopapp';
import type {
  PriceImportReport,
  PriceImportRowResult,
} from '../../api/generated/model';
import { formatDate, formatUnitPrice } from '../../format';
import { invalidateProducts } from '../prices/invalidate';
import ExcelImportWizard from './ExcelImportWizard';

const statusLabel: Record<
  PriceImportRowResult['status'],
  { text: string; color: string }
> = {
  Create: { text: 'Eklenecek', color: 'green' },
  Unchanged: { text: 'Değişmeyecek', color: 'default' },
  Error: { text: 'Hatalı', color: 'red' },
};

const sectionLabel = (section: string) =>
  section === 'Current'
    ? 'Güncel fiyat'
    : section === 'History'
      ? 'Fiyat geçmişi'
      : section;

const columns: ColumnsType<PriceImportRowResult> = [
  { title: 'Satır no', dataIndex: 'rowNumber', width: 90 },
  {
    title: 'Bölüm',
    dataIndex: 'section',
    width: 120,
    render: (s: string) => sectionLabel(s),
  },
  {
    title: 'Ürün',
    key: 'product',
    render: (_, row) => (
      <>
        {row.productName ?? '—'}
        {row.productCode ? ` (${row.productCode})` : ''}
        {/* Yeni ürün/firma oluşturulacaksa belirgin gösterilir: yazım hatası yeni ürün üretmesin */}
        {row.newProduct && (
          <Tag color="gold" style={{ marginLeft: 8 }}>
            Yeni ürün oluşturulacak
          </Tag>
        )}
        {row.newSupplier && (
          <Tag color="gold" style={{ marginLeft: 8 }}>
            Yeni firma oluşturulacak
          </Tag>
        )}
      </>
    ),
  },
  {
    title: 'Geçerlilik başlangıcı',
    dataIndex: 'effectiveFrom',
    render: (d: string | null) => (d ? formatDate(d) : '—'),
  },
  {
    title: 'Birim fiyat',
    dataIndex: 'unitPrice',
    align: 'right',
    render: (v: number | null) => (v === null ? '—' : formatUnitPrice(v)),
  },
  {
    title: 'Durum',
    dataIndex: 'status',
    width: 130,
    render: (s: PriceImportRowResult['status']) => (
      <Tag color={statusLabel[s].color}>{statusLabel[s].text}</Tag>
    ),
  },
];

export default function PriceImportTab() {
  const queryClient = useQueryClient();
  return (
    <ExcelImportWizard<PriceImportRowResult, PriceImportReport>
      forbiddenText="Fiyat içe aktarma yetkiniz yok."
      expectedHeaders={
        <>
          <div>
            <b>Sozlesme_ve_Fiyatlar</b> sayfası: ürün adı/kodu, geçerlilik
            başlangıç tarihi ve birim fiyat.
          </div>
          <div>
            Bilinmeyen ürün ya da firma önizlemede “yeni oluşturulacak” diye
            işaretlenir; yazım hatalarını onaydan önce kontrol edin.
          </div>
          <div>
            Tekrar yüklenebilir: aynı ürün, tarih ve fiyat atlanır; aynı tarihte{' '}
            <b>farklı</b> fiyat hata sayılır (üzerine yazılmaz).
          </div>
        </>
      }
      preview={async (file) => {
        const res = await previewPriceImport({ file });
        return res.status === 200 ? res.data : undefined;
      }}
      apply={async (file) => {
        const res = await importPrices({ file });
        return res.status === 200 ? res.data : undefined;
      }}
      columns={columns}
      stats={(r) => (
        <>
          <Statistic title="Eklenecek fiyat" value={r.summary.create} />
          <Statistic title="Değişmeyecek" value={r.summary.unchanged} />
          <Statistic title="Yeni ürün" value={r.summary.newProducts} />
          <Statistic title="Yeni firma" value={r.summary.newSuppliers} />
          <Statistic
            title="Hatalı"
            value={r.summary.error}
            styles={{
              content: { color: r.summary.error > 0 ? '#cf1322' : undefined },
            }}
          />
          <Statistic title="Uyarı" value={r.summary.warningCount} />
        </>
      )}
      errorCount={(r) => r.summary.error}
      changeCount={(r) => r.summary.create}
      nothingToDoText="Uygulanacak değişiklik yok; tüm fiyatlar zaten kayıtlı."
      confirmText={(r) =>
        `${r.summary.create} fiyat eklenecek (${r.summary.newProducts} yeni ürün, ${r.summary.newSuppliers} yeni firma oluşturulacak).`
      }
      resultText={(r) =>
        `${r.summary.create} fiyat eklendi, ${r.summary.unchanged} fiyat zaten kayıtlıydı.`
      }
      onApplied={() => invalidateProducts(queryClient)}
      resultExtra={
        <Link key="list" to="/fiyatlar">
          <Button type="primary">Fiyatlara git</Button>
        </Link>
      }
    />
  );
}
