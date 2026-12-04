import { useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Space, Table } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import {
  getListSuppliersQueryKey,
  useDeleteSupplier,
  useListSuppliers,
} from '../../api/generated/koopapp';
import type { SupplierDto } from '../../api/generated/model';
import ConfirmDialog from '../../components/ConfirmDialog';
import { formatDate } from '../../format';
import { invalidateProducts } from '../prices/invalidate';
import { priceErrorMessage } from '../prices/priceErrors';
import SupplierFormModal from './SupplierFormModal';

export default function SuppliersPage() {
  const queryClient = useQueryClient();
  const { data, isPending, isError, refetch } = useListSuppliers();
  const suppliers = data?.status === 200 ? data.data : undefined;
  const del = useDeleteSupplier();

  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<SupplierDto | undefined>();
  const [deleting, setDeleting] = useState<SupplierDto | null>(null);
  const [deleteError, setDeleteError] = useState<string | null>(null);

  const onDelete = async () => {
    if (!deleting) return;
    setDeleteError(null);
    try {
      await del.mutateAsync({ id: deleting.id });
      await queryClient.invalidateQueries({
        queryKey: getListSuppliersQueryKey(),
      });
      await invalidateProducts(queryClient);
      setDeleting(null);
    } catch (e) {
      // Ürüne bağlı firma (409 supplier_in_use) burada açıkça anlatılır
      setDeleteError(priceErrorMessage(e, 'Firma silinemedi. Tekrar deneyin.'));
    }
  };

  const columns: ColumnsType<SupplierDto> = [
    { title: 'Firma', dataIndex: 'name' },
    {
      title: 'Sözleşme başlangıcı',
      dataIndex: 'contractStart',
      render: (d: string | null) => (d ? formatDate(d) : '—'),
    },
    {
      title: 'Sözleşme bitişi',
      dataIndex: 'contractEnd',
      render: (d: string | null) => (d ? formatDate(d) : '—'),
    },
    { title: 'Not', dataIndex: 'note', render: (n: string | null) => n ?? '—' },
    {
      title: '',
      key: 'actions',
      render: (_, row) => (
        <Space>
          <Button
            size="small"
            onClick={() => {
              setEditing(row);
              setFormOpen(true);
            }}
          >
            Düzenle
          </Button>
          <Button
            size="small"
            danger
            onClick={() => {
              setDeleteError(null);
              setDeleting(row);
            }}
          >
            Sil
          </Button>
        </Space>
      ),
    },
  ];

  return (
    <Card
      title="Firmalar ve Sözleşmeler"
      extra={
        <Button
          type="primary"
          onClick={() => {
            setEditing(undefined);
            setFormOpen(true);
          }}
        >
          Firma ekle
        </Button>
      }
    >
      {isError && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title="Firmalar alınamadı"
          action={<Button onClick={() => refetch()}>Tekrar dene</Button>}
        />
      )}
      <Table<SupplierDto>
        rowKey="id"
        columns={columns}
        dataSource={suppliers}
        loading={isPending}
        pagination={{ pageSize: 20, hideOnSinglePage: true }}
        locale={{ emptyText: 'Henüz firma eklenmemiş' }}
      />
      <SupplierFormModal
        open={formOpen}
        supplier={editing}
        onClose={() => setFormOpen(false)}
      />
      <ConfirmDialog
        open={deleting !== null}
        title="Firmayı sil"
        okText="Sil"
        danger
        loading={del.isPending}
        onOk={onDelete}
        onCancel={() => setDeleting(null)}
      >
        {deleteError && (
          <Alert
            type="error"
            showIcon
            title={deleteError}
            style={{ marginBottom: 12 }}
          />
        )}
        <p>
          “{deleting?.name}” firması silinecek. Firmaya bağlı ürün varsa silme
          yapılmaz.
        </p>
      </ConfirmDialog>
    </Card>
  );
}
