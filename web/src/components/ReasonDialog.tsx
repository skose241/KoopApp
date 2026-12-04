import { Alert, Form, Input, Modal } from 'antd';
import type { ReactNode } from 'react';

type Props = {
  open: boolean;
  title: string;
  okText: string;
  /** Pencerenin üstünde "ne olacağını" anlatan metin. */
  children: ReactNode;
  loading?: boolean;
  /** Önceki denemenin hata metni (varsa) */
  error?: string | null;
  onSubmit: (reason: string) => void;
  onCancel: () => void;
};

// Gerekçe zorunlu işlemler (fiyat iptali, süt kaydı silme): gerekçe boşken işlem yapılamaz.
// Gerekçe audit kaydına yazılır; bu yüzden istemcide de boş/sadece boşluk kabul edilmez.
export default function ReasonDialog({
  open,
  title,
  okText,
  children,
  loading,
  error,
  onSubmit,
  onCancel,
}: Props) {
  const [form] = Form.useForm<{ reason: string }>();
  return (
    <Modal
      open={open}
      title={title}
      okText={okText}
      cancelText="Vazgeç"
      okButtonProps={{ danger: true, loading }}
      cancelButtonProps={{ disabled: loading }}
      onOk={() => form.submit()}
      onCancel={onCancel}
      afterClose={() => form.resetFields()}
      maskClosable={false}
      destroyOnHidden
    >
      <div style={{ marginBottom: 16 }}>{children}</div>
      {error && (
        <Alert
          type="error"
          showIcon
          title={error}
          style={{ marginBottom: 16 }}
        />
      )}
      <Form
        form={form}
        layout="vertical"
        requiredMark={false}
        onFinish={({ reason }) => onSubmit(reason.trim())}
      >
        <Form.Item
          label="Gerekçe"
          name="reason"
          rules={[
            { required: true, whitespace: true, message: 'Gerekçe yazın.' },
            { max: 500, message: 'Gerekçe en fazla 500 karakter olabilir.' },
          ]}
        >
          <Input.TextArea rows={3} maxLength={500} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
