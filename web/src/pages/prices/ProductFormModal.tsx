import { useQueryClient } from '@tanstack/react-query';
import { Alert, Form, Input, Modal, Select, Switch } from 'antd';
import { useState } from 'react';
import {
  useCreateProduct,
  useListSuppliers,
  useUpdateProduct,
} from '../../api/generated/koopapp';
import type { ProductCategory, ProductDto } from '../../api/generated/model';
import { invalidateProducts } from './invalidate';
import {
  categoryLabel,
  MILK_CATEGORY,
  unitLabel,
  unitOfCategory,
} from './priceLabels';
import { priceErrorMessage } from './priceErrors';

type Values = {
  code: string;
  name: string;
  category: ProductCategory;
  supplierId?: string | null;
  isActive: boolean;
};

// Süt ürünü eklenemez (tek ve sabit); listede yalnızca diğer kategoriler çıkar.
const creatableCategories = (
  Object.keys(categoryLabel) as ProductCategory[]
).filter((c) => c !== MILK_CATEGORY);

type Props = {
  open: boolean;
  /** Verilirse düzenleme, yoksa yeni ürün */
  product?: ProductDto;
  onClose: () => void;
};

export default function ProductFormModal({ open, product, onClose }: Props) {
  const [form] = Form.useForm<Values>();
  const queryClient = useQueryClient();
  const create = useCreateProduct();
  const update = useUpdateProduct();
  const suppliers = useListSuppliers({ query: { enabled: open } });
  const [error, setError] = useState<string | null>(null);
  const category = Form.useWatch('category', form);
  const isMilk = product?.category === MILK_CATEGORY;

  const supplierOptions =
    suppliers.data?.status === 200
      ? suppliers.data.data.map((s) => ({ value: s.id, label: s.name }))
      : [];

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      if (product) {
        await update.mutateAsync({
          id: product.id,
          data: {
            name: values.name.trim(),
            supplierId: values.supplierId ?? null,
            isActive: isMilk ? true : values.isActive,
          },
        });
      } else {
        await create.mutateAsync({
          data: {
            code: values.code.trim(),
            name: values.name.trim(),
            category: values.category,
            supplierId: values.supplierId ?? null,
          },
        });
      }
      await invalidateProducts(queryClient);
      onClose();
    } catch (e) {
      setError(priceErrorMessage(e, 'Ürün kaydedilemedi. Tekrar deneyin.'));
    }
  };

  return (
    <Modal
      open={open}
      title={product ? 'Ürünü düzenle' : 'Ürün ekle'}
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
          code: product?.code,
          name: product?.name,
          category: product?.category,
          supplierId: product?.supplierId ?? undefined,
          isActive: product?.isActive ?? true,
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
        {isMilk && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="Süt ürünü sabittir: kategorisi değişmez ve pasifleştirilemez. Yalnızca adı ve firması düzenlenebilir."
          />
        )}
        <Form.Item
          label="Ürün kodu"
          name="code"
          extra={product ? 'Kod sonradan değiştirilemez.' : undefined}
          rules={[
            { required: true, whitespace: true, message: 'Ürün kodu gerekli.' },
            { max: 50, message: 'Kod en fazla 50 karakter olabilir.' },
          ]}
        >
          <Input disabled={!!product} autoComplete="off" />
        </Form.Item>
        <Form.Item
          label="Ürün adı"
          name="name"
          rules={[
            { required: true, whitespace: true, message: 'Ürün adı gerekli.' },
            { max: 200, message: 'Ad en fazla 200 karakter olabilir.' },
          ]}
        >
          <Input autoComplete="off" />
        </Form.Item>
        <Form.Item
          label="Kategori"
          name="category"
          rules={[{ required: true, message: 'Kategori seçin.' }]}
          extra={
            category
              ? `Fiyat birimi: ${unitLabel[unitOfCategory[category]]} (kategoriden belirlenir).`
              : undefined
          }
        >
          <Select
            disabled={!!product}
            placeholder="Kategori seçin"
            options={(product
              ? (Object.keys(categoryLabel) as ProductCategory[])
              : creatableCategories
            ).map((c) => ({ value: c, label: categoryLabel[c] }))}
          />
        </Form.Item>
        <Form.Item label="Sözleşmeli firma (isteğe bağlı)" name="supplierId">
          <Select
            allowClear
            showSearch={{ optionFilterProp: 'label' }}
            placeholder="Firma seçin"
            loading={suppliers.isPending}
            options={supplierOptions}
          />
        </Form.Item>
        {product && (
          <Form.Item
            label="Aktif"
            name="isActive"
            valuePropName="checked"
            extra="Pasif ürün listelerde varsayılan olarak gizlenir; geçmiş fiyatları korunur."
          >
            <Switch disabled={isMilk} />
          </Form.Item>
        )}
      </Form>
    </Modal>
  );
}
