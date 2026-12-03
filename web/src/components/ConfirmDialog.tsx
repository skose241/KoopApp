import { Modal } from 'antd';
import type { ReactNode } from 'react';

type Props = {
  open: boolean;
  title: string;
  okText: string;
  /** Geri alınması zor işlemlerde (kaldırma, pasifleştirme, reddetme) kırmızı düğme. */
  danger?: boolean;
  loading?: boolean;
  onOk: () => void;
  onCancel: () => void;
  children: ReactNode;
};

// Onay penceresi: işlem düğmesine basınca doğrudan yapılmasın, önce ne olacağı söylensin.
export default function ConfirmDialog({
  open,
  title,
  okText,
  danger,
  loading,
  onOk,
  onCancel,
  children,
}: Props) {
  return (
    <Modal
      open={open}
      title={title}
      okText={okText}
      cancelText="Vazgeç"
      okButtonProps={{ danger, loading }}
      cancelButtonProps={{ disabled: loading }}
      onOk={onOk}
      onCancel={onCancel}
      maskClosable={false}
      destroyOnHidden
    >
      {children}
    </Modal>
  );
}
