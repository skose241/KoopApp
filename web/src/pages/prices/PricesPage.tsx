import { Alert, Button, Card, Space, Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { useListProducts } from '../../api/generated/koopapp';
import type { ProductDto } from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { usePermissions } from '../../auth/usePermissions';
import { formatDate, formatUnitPrice } from '../../format';
import AddPriceModal from './AddPriceModal';
import { categoryLabel, unitLabel } from './priceLabels';
import ProductDrawer from './ProductDrawer';
import ProductFormModal from './ProductFormModal';

export default function PricesPage() {
  const { has } = usePermissions();
  // Fiyatları görmek herkese açık; ürün/fiyat girmek yalnızca Muhasebe (Contracts.Prices.Manage).
  const canManage = has(Permissions.ContractsPricesManage);

  // Pasif ürünleri yalnızca yönetebilen görür (sunucu da böyle davranır)
  const { data, isPending, isError, refetch } = useListProducts({
    includeInactive: canManage || undefined,
  });
  const products = data?.status === 200 ? data.data : undefined;

  // Ayrıntı çekmecesi güncel listeden okunur: fiyat eklenince 'güncel fiyat' kendiliğinden tazelenir
  const [detailId, setDetailId] = useState<string | null>(null);
  const detail = products?.find((p) => p.id === detailId) ?? null;
  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<ProductDto | undefined>();
  const [priceFor, setPriceFor] = useState<ProductDto | null>(null);

  const columns: ColumnsType<ProductDto> = [
    { title: 'Kod', dataIndex: 'code', width: 120 },
    { title: 'Ürün', dataIndex: 'name' },
    {
      title: 'Kategori',
      dataIndex: 'category',
      filters: Object.entries(categoryLabel).map(([value, text]) => ({
        value,
        text,
      })),
      onFilter: (value, row) => row.category === value,
      render: (c: ProductDto['category']) => <Tag>{categoryLabel[c]}</Tag>,
    },
    {
      title: 'Birim',
      dataIndex: 'unit',
      width: 90,
      render: (u: ProductDto['unit']) => unitLabel[u],
    },
    {
      title: 'Firma',
      dataIndex: 'supplierName',
      render: (n: string | null) => n ?? '—',
    },
    {
      title: 'Güncel fiyat',
      key: 'price',
      align: 'right',
      render: (_, row) =>
        row.currentUnitPrice === null ? (
          <Typography.Text type="secondary">
            Fiyat tanımlı değil
          </Typography.Text>
        ) : (
          <span>
            {formatUnitPrice(row.currentUnitPrice)} / {unitLabel[row.unit]}
            {row.currentPriceEffectiveFrom && (
              <Typography.Text
                type="secondary"
                style={{ display: 'block', fontSize: 12 }}
              >
                {formatDate(row.currentPriceEffectiveFrom)} tarihinden beri
              </Typography.Text>
            )}
          </span>
        ),
    },
  ];
  if (canManage) {
    columns.push(
      {
        title: 'Durum',
        dataIndex: 'isActive',
        width: 90,
        render: (a: boolean) =>
          a ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>,
      },
      {
        title: '',
        key: 'actions',
        render: (_, row) => (
          <Space>
            <Button
              size="small"
              onClick={(e) => {
                e.stopPropagation();
                setPriceFor(row);
              }}
            >
              Fiyat ekle
            </Button>
            <Button
              size="small"
              onClick={(e) => {
                e.stopPropagation();
                setEditing(row);
                setFormOpen(true);
              }}
            >
              Düzenle
            </Button>
          </Space>
        ),
      },
    );
  }

  return (
    <Card
      title="Ürünler ve Fiyatlar"
      extra={
        canManage && (
          <Button
            type="primary"
            onClick={() => {
              setEditing(undefined);
              setFormOpen(true);
            }}
          >
            Ürün ekle
          </Button>
        )
      }
    >
      {isError && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title="Ürünler alınamadı"
          description="Sunucuya ulaşılamadı. Biraz sonra tekrar deneyin."
          action={<Button onClick={() => refetch()}>Tekrar dene</Button>}
        />
      )}
      <Typography.Paragraph type="secondary">
        Bir ürüne tıklayarak fiyat geçmişini ve fiyat grafiğini görebilirsiniz.
      </Typography.Paragraph>
      <Table<ProductDto>
        rowKey="id"
        columns={columns}
        dataSource={products}
        loading={isPending}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        locale={{ emptyText: 'Henüz ürün yok' }}
        onRow={(row) => ({
          onClick: () => setDetailId(row.id),
          style: { cursor: 'pointer' },
        })}
      />

      <ProductDrawer
        product={detail}
        canManage={canManage}
        onClose={() => setDetailId(null)}
        onAddPrice={setPriceFor}
      />
      {canManage && (
        <>
          <ProductFormModal
            open={formOpen}
            product={editing}
            onClose={() => setFormOpen(false)}
          />
          <AddPriceModal product={priceFor} onClose={() => setPriceFor(null)} />
        </>
      )}
    </Card>
  );
}
