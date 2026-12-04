import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  DatePicker,
  Descriptions,
  Drawer,
  Space,
  Spin,
  Switch,
  Table,
  Tag,
  Tooltip,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { lazy, Suspense, useState } from 'react';
import {
  useCancelPrice,
  useGetPriceHistory,
  useListProductPrices,
} from '../../api/generated/koopapp';
import type { PriceDto, ProductDto } from '../../api/generated/model';
import dayjs from '../../dayjs';
import {
  DATE_FORMAT,
  DISPLAY_DATE_FORMAT,
  formatDate,
  formatUnitPrice,
  todayTurkey,
} from '../../format';
import ReasonDialog from '../../components/ReasonDialog';
import { invalidateProducts } from './invalidate';
import { priceErrorMessage } from './priceErrors';
import { categoryLabel, priceSourceLabel, unitLabel } from './priceLabels';

// Grafik kütüphanesi büyük; yalnızca ayrıntı açılınca indirilir.
const PriceChart = lazy(() => import('./PriceChart'));

type Props = {
  product: ProductDto | null;
  canManage: boolean;
  onClose: () => void;
  onAddPrice: (product: ProductDto) => void;
};

export default function ProductDrawer({
  product,
  canManage,
  onClose,
  onAddPrice,
}: Props) {
  return (
    <Drawer
      open={product !== null}
      onClose={onClose}
      size="large"
      title={product ? `${product.name} — fiyat geçmişi` : 'Ürün'}
      destroyOnHidden
    >
      {product && (
        <DrawerBody
          product={product}
          canManage={canManage}
          onAddPrice={onAddPrice}
        />
      )}
    </Drawer>
  );
}

function DrawerBody({
  product,
  canManage,
  onAddPrice,
}: {
  product: ProductDto;
  canManage: boolean;
  onAddPrice: (product: ProductDto) => void;
}) {
  const today = todayTurkey();
  const queryClient = useQueryClient();
  const [showCancelled, setShowCancelled] = useState(false);
  // Grafik aralığı: varsayılan son 12 ay
  const [range, setRange] = useState<[string, string]>([
    dayjs(today).subtract(12, 'month').format(DATE_FORMAT),
    today,
  ]);
  const [cancelTarget, setCancelTarget] = useState<PriceDto | null>(null);
  const [cancelError, setCancelError] = useState<string | null>(null);
  const cancel = useCancelPrice();
  const unit = unitLabel[product.unit];

  const prices = useListProductPrices(product.id, {
    includeCancelled: showCancelled,
  });
  const history = useGetPriceHistory(product.id, {
    from: range[0],
    to: range[1],
  });
  const rows = prices.data?.status === 200 ? prices.data.data : undefined;
  const points = history.data?.status === 200 ? history.data.data.points : [];

  const onCancel = async (reason: string) => {
    if (!cancelTarget) return;
    setCancelError(null);
    try {
      await cancel.mutateAsync({ id: cancelTarget.id, data: { reason } });
      await invalidateProducts(queryClient);
      setCancelTarget(null);
    } catch (e) {
      setCancelError(priceErrorMessage(e, 'Fiyat iptal edilemedi.'));
    }
  };

  const columns: ColumnsType<PriceDto> = [
    {
      title: 'Geçerlilik başlangıcı',
      dataIndex: 'effectiveFrom',
      render: (d: string) => formatDate(d),
    },
    {
      title: 'Bitiş',
      dataIndex: 'validUntil',
      render: (d: string | null, row) =>
        row.isCancelled ? '—' : d ? formatDate(d) : 'süresiz',
    },
    {
      title: `Birim fiyat (₺/${unit})`,
      dataIndex: 'unitPrice',
      align: 'right',
      render: (v: number, row) => (
        <span
          style={
            row.isCancelled ? { textDecoration: 'line-through' } : undefined
          }
        >
          {formatUnitPrice(v)}
        </span>
      ),
    },
    {
      title: 'Durum',
      key: 'state',
      render: (_, row) => {
        if (row.isCancelled)
          return (
            <Tooltip title={row.cancelReason ?? undefined}>
              <Tag color="red">İptal edildi</Tag>
            </Tooltip>
          );
        if (row.effectiveFrom > today)
          return <Tag color="blue">İleri tarihli</Tag>;
        if (!row.validUntil || row.validUntil >= today)
          return <Tag color="green">Geçerli</Tag>;
        return <Tag>Geçmiş</Tag>;
      },
    },
    {
      title: 'Kaynak',
      dataIndex: 'source',
      render: (s: string) => priceSourceLabel(s),
    },
  ];
  if (canManage) {
    columns.push({
      title: '',
      key: 'actions',
      render: (_, row) =>
        row.isCancelled ? (
          row.cancelReason ? (
            <Typography.Text type="secondary">
              Gerekçe: {row.cancelReason}
            </Typography.Text>
          ) : null
        ) : (
          <Button
            size="small"
            danger
            onClick={() => {
              setCancelError(null);
              setCancelTarget(row);
            }}
          >
            İptal et
          </Button>
        ),
    });
  }

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Descriptions size="small" column={2} bordered>
        <Descriptions.Item label="Kod">{product.code}</Descriptions.Item>
        <Descriptions.Item label="Kategori">
          {categoryLabel[product.category]}
        </Descriptions.Item>
        <Descriptions.Item label="Birim">{unit}</Descriptions.Item>
        <Descriptions.Item label="Firma">
          {product.supplierName ?? '—'}
        </Descriptions.Item>
        <Descriptions.Item label="Güncel fiyat" span={2}>
          {product.currentUnitPrice === null
            ? 'Fiyat tanımlı değil'
            : `${formatUnitPrice(product.currentUnitPrice)} / ${unit}`}
        </Descriptions.Item>
      </Descriptions>

      <div>
        <Space style={{ marginBottom: 12 }} wrap>
          <Typography.Text strong>Fiyat grafiği</Typography.Text>
          <DatePicker.RangePicker
            allowClear={false}
            format={DISPLAY_DATE_FORMAT}
            value={[dayjs(range[0]), dayjs(range[1])]}
            onChange={(v) => {
              if (v?.[0] && v[1])
                setRange([v[0].format(DATE_FORMAT), v[1].format(DATE_FORMAT)]);
            }}
          />
        </Space>
        {history.isError ? (
          <Alert
            type="error"
            showIcon
            title="Grafik verisi alınamadı"
            action={
              <Button onClick={() => history.refetch()}>Tekrar dene</Button>
            }
          />
        ) : history.isPending ? (
          <Spin />
        ) : points.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="Seçilen aralıkta gösterilecek fiyat yok."
          />
        ) : (
          <Suspense fallback={<Spin />}>
            <PriceChart points={points} to={range[1]} unitText={unit} />
          </Suspense>
        )}
      </div>

      <div>
        <Space style={{ marginBottom: 12, width: '100%' }} wrap>
          <Typography.Text strong>Fiyat geçmişi</Typography.Text>
          <Switch
            checked={showCancelled}
            onChange={setShowCancelled}
            checkedChildren="İptaller görünüyor"
            unCheckedChildren="İptalleri göster"
            aria-label="İptal edilen fiyatları göster"
          />
          {canManage && (
            <Button type="primary" onClick={() => onAddPrice(product)}>
              Fiyat ekle
            </Button>
          )}
        </Space>
        {prices.isError && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 12 }}
            title="Fiyat geçmişi alınamadı"
            action={
              <Button onClick={() => prices.refetch()}>Tekrar dene</Button>
            }
          />
        )}
        <Table<PriceDto>
          rowKey="id"
          size="small"
          columns={columns}
          dataSource={rows}
          loading={prices.isPending}
          pagination={{ pageSize: 10, hideOnSinglePage: true }}
          locale={{ emptyText: 'Bu ürün için fiyat girilmemiş' }}
        />
      </div>

      <ReasonDialog
        open={cancelTarget !== null}
        title="Fiyatı iptal et"
        okText="Fiyatı iptal et"
        loading={cancel.isPending}
        error={cancelError}
        onSubmit={onCancel}
        onCancel={() => setCancelTarget(null)}
      >
        {cancelTarget && (
          <>
            {formatDate(cancelTarget.effectiveFrom)} tarihli{' '}
            {formatUnitPrice(cancelTarget.unitPrice)} fiyatı iptal edilecek.
            Fiyat silinmez, geçmişte “iptal” olarak görünür ama hesaplarda
            kullanılmaz. Doğru fiyatı sonra ayrıca girin.
          </>
        )}
      </ReasonDialog>
    </Space>
  );
}
