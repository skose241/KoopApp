import { useQueryClient } from '@tanstack/react-query';
import { Alert, DatePicker, Form, Input, Modal } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import {
  getListSuppliersQueryKey,
  useCreateSupplier,
  useUpdateSupplier,
} from '../../api/generated/koopapp';
import type { SupplierDto } from '../../api/generated/model';
import dayjs from '../../dayjs';
import { DATE_FORMAT, DISPLAY_DATE_FORMAT } from '../../format';
import { invalidateProducts } from '../prices/invalidate';
import { priceErrorMessage } from '../prices/priceErrors';

type Values = {
  name: string;
  contractStart?: Dayjs | null;
  contractEnd?: Dayjs | null;
  note?: string;
};

export default function SupplierFormModal({
  open,
  supplier,
  onClose,
}: {
  open: boolean;
  supplier?: SupplierDto;
  onClose: () => void;
}) {
  const [form] = Form.useForm<Values>();
  const queryClient = useQueryClient();
  const create = useCreateSupplier();
  const update = useUpdateSupplier();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    setError(null);
    const data = {
      name: values.name.trim(),
      contractStart: values.contractStart?.format(DATE_FORMAT) ?? null,
      contractEnd: values.contractEnd?.format(DATE_FORMAT) ?? null,
      note: values.note?.trim() || null,
    };
    try {
      if (supplier) await update.mutateAsync({ id: supplier.id, data });
      else await create.mutateAsync({ data });
      await queryClient.invalidateQueries({
        queryKey: getListSuppliersQueryKey(),
      });
      // Ürün listesi firma adını gösterir
      await invalidateProducts(queryClient);
      onClose();
    } catch (e) {
      setError(priceErrorMessage(e, 'Firma kaydedilemedi. Tekrar deneyin.'));
    }
  };

  return (
    <Modal
      open={open}
      title={supplier ? 'Firmayı düzenle' : 'Firma ekle'}
      okText="Kaydet"
      cancelText="Vazgeç"
      okButtonProps={{ loading: create.isPending || update.isPending }}
      onOk={() => form.submit()}
      onCancel={onClose}
      afterClose={() => {
        form.resetFields();
        setError(null);
      }}
      maskClosable={false}
      destroyOnHidden
    >
      <Form<Values>
        form={form}
        layout="vertical"
        requiredMark={false}
        initialValues={{
          name: supplier?.name,
          contractStart: supplier?.contractStart
            ? dayjs(supplier.contractStart)
            : null,
          contractEnd: supplier?.contractEnd
            ? dayjs(supplier.contractEnd)
            : null,
          note: supplier?.note ?? undefined,
        }}
        onFinish={onFinish}
        onValuesChange={() => setError(null)}
      >
        {error && (
          <Alert
            type="error"
            showIcon
            title={error}
            style={{ marginBottom: 16 }}
          />
        )}
        <Form.Item
          label="Firma adı"
          name="name"
          rules={[
            { required: true, whitespace: true, message: 'Firma adı gerekli.' },
            { max: 200, message: 'Ad en fazla 200 karakter olabilir.' },
          ]}
        >
          <Input autoComplete="off" />
        </Form.Item>
        <Form.Item label="Sözleşme başlangıcı" name="contractStart">
          <DatePicker format={DISPLAY_DATE_FORMAT} />
        </Form.Item>
        <Form.Item
          label="Sözleşme bitişi"
          name="contractEnd"
          dependencies={['contractStart']}
          rules={[
            ({ getFieldValue }) => ({
              validator: (_, end: Dayjs | null) => {
                const start = getFieldValue('contractStart') as Dayjs | null;
                return end && start && end.isBefore(start, 'day')
                  ? Promise.reject(
                      new Error('Bitiş tarihi başlangıçtan önce olamaz.'),
                    )
                  : Promise.resolve();
              },
            }),
          ]}
        >
          <DatePicker format={DISPLAY_DATE_FORMAT} />
        </Form.Item>
        <Form.Item
          label="Not"
          name="note"
          extra="Sözleşme notu yalnızca bilgi amaçlıdır; fiyat hesabını etkilemez."
          rules={[
            { max: 1000, message: 'Not en fazla 1000 karakter olabilir.' },
          ]}
        >
          <Input.TextArea rows={3} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
