import { useQueryClient } from '@tanstack/react-query';
import { Alert, DatePicker, Form, InputNumber, Modal } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { useAddPrice } from '../../api/generated/koopapp';
import type { ProductDto } from '../../api/generated/model';
import dayjs from '../../dayjs';
import { DATE_FORMAT, DISPLAY_DATE_FORMAT, todayTurkey } from '../../format';
import { invalidateProducts } from './invalidate';
import { priceErrorMessage } from './priceErrors';
import { unitLabel } from './priceLabels';

type Values = { effectiveFrom: Dayjs; unitPrice: number };

export default function AddPriceModal({
  product,
  onClose,
}: {
  /** Fiyat eklenecek ürün; null ise pencere kapalı */
  product: ProductDto | null;
  onClose: () => void;
}) {
  const [form] = Form.useForm<Values>();
  const queryClient = useQueryClient();
  const add = useAddPrice();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    if (!product) return;
    setError(null);
    try {
      await add.mutateAsync({
        id: product.id,
        data: {
          effectiveFrom: values.effectiveFrom.format(DATE_FORMAT),
          unitPrice: values.unitPrice,
        },
      });
      await invalidateProducts(queryClient);
      onClose();
    } catch (e) {
      setError(priceErrorMessage(e, 'Fiyat eklenemedi. Tekrar deneyin.'));
    }
  };

  return (
    <Modal
      open={product !== null}
      title={product ? `Fiyat ekle — ${product.name}` : 'Fiyat ekle'}
      okText="Fiyatı ekle"
      cancelText="Vazgeç"
      okButtonProps={{ loading: add.isPending }}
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
        initialValues={{ effectiveFrom: dayjs(todayTurkey()) }}
        onFinish={onFinish}
        onValuesChange={() => setError(null)}
      >
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
          title="Fiyatlar üzerine yazılmaz: yeni fiyat, geçerlilik tarihinden itibaren önceki fiyatın yerine geçer. İleri tarih girebilirsiniz."
        />
        {error && (
          <Alert
            type="error"
            showIcon
            title={error}
            style={{ marginBottom: 16 }}
          />
        )}
        <Form.Item
          label="Geçerlilik başlangıç tarihi"
          name="effectiveFrom"
          rules={[{ required: true, message: 'Tarih seçin.' }]}
        >
          <DatePicker format={DISPLAY_DATE_FORMAT} allowClear={false} />
        </Form.Item>
        <Form.Item
          label={`Birim fiyat (₺${product ? ` / ${unitLabel[product.unit]}` : ''})`}
          name="unitPrice"
          extra="En fazla 4 ondalık girilebilir (örn. 18,7550)."
          rules={[
            { required: true, message: 'Birim fiyat girin.' },
            {
              type: 'number',
              min: 0.0001,
              message: 'Fiyat 0’dan büyük olmalı.',
            },
          ]}
        >
          <InputNumber
            min={0}
            precision={4}
            decimalSeparator=","
            style={{ width: 200 }}
            suffix="₺"
          />
        </Form.Item>
      </Form>
    </Modal>
  );
}
