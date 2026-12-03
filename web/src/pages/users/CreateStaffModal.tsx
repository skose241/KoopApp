import { Alert, Button, Form, Input, Modal } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { z } from 'zod';
import { useCreateStaffAccount } from '../../api/generated/koopapp';
import { nationalIdSchema, phoneSchema } from '../../auth/schemas';
import { zodRule } from '../../auth/zodRule';
import { invalidateUserData } from './invalidate';
import { userErrorMessage } from './userErrors';

const fullNameSchema = z
  .string()
  .trim()
  .min(1, 'Ad soyad gerekli.')
  .max(200, 'Ad soyad en fazla 200 karakter olabilir.');

type Values = { nationalId: string; fullName: string; phoneNumber: string };

export default function CreateStaffModal({
  open,
  onClose,
}: {
  open: boolean;
  onClose: () => void;
}) {
  const [form] = Form.useForm<Values>();
  const queryClient = useQueryClient();
  const create = useCreateStaffAccount();
  const [error, setError] = useState<string | null>(null);
  const [createdName, setCreatedName] = useState<string | null>(null);

  const close = () => {
    form.resetFields();
    setError(null);
    setCreatedName(null);
    create.reset();
    onClose();
  };

  const onFinish = async (values: Values) => {
    setError(null);
    try {
      await create.mutateAsync({
        data: {
          nationalId: values.nationalId.trim(),
          fullName: values.fullName.trim(),
          phoneNumber: values.phoneNumber.trim(),
        },
      });
      setCreatedName(values.fullName.trim());
      await invalidateUserData(queryClient);
    } catch (e) {
      setError(userErrorMessage(e, 'Hesap açılamadı. Lütfen tekrar deneyin.'));
    }
  };

  return (
    <Modal
      open={open}
      title="Personel hesabı aç"
      onCancel={close}
      footer={
        createdName ? (
          <Button type="primary" onClick={close}>
            Tamam
          </Button>
        ) : (
          <>
            <Button onClick={close}>Vazgeç</Button>
            <Button
              type="primary"
              loading={create.isPending}
              onClick={() => form.submit()}
            >
              Hesabı aç
            </Button>
          </>
        )
      }
      maskClosable={false}
      destroyOnHidden
    >
      {createdName ? (
        <Alert
          type="success"
          showIcon
          title="Hesap açıldı"
          description={`${createdName} ilk girişte kendi PIN'ini belirleyecek. Kişi, giriş ekranındaki "İlk giriş" bölümünden TC kimlik numarası ve telefonuyla SMS kodu alıp PIN'ini oluşturur. Hesap rolsüz açıldı; rol vermek için kişiyi listeden seçin.`}
        />
      ) : (
        <Form<Values>
          form={form}
          layout="vertical"
          requiredMark={false}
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
            label="TC kimlik numarası"
            name="nationalId"
            validateTrigger="onBlur"
            rules={[zodRule(nationalIdSchema)]}
          >
            <Input inputMode="numeric" maxLength={11} autoComplete="off" />
          </Form.Item>
          <Form.Item
            label="Ad soyad"
            name="fullName"
            validateTrigger="onBlur"
            rules={[zodRule(fullNameSchema)]}
          >
            <Input autoComplete="off" />
          </Form.Item>
          <Form.Item
            label="Cep telefonu"
            name="phoneNumber"
            extra="Doğrulama kodu bu numaraya gelir. Örnek: 05xx xxx xx xx"
            validateTrigger="onBlur"
            rules={[zodRule(phoneSchema)]}
          >
            <Input inputMode="tel" autoComplete="off" />
          </Form.Item>
        </Form>
      )}
    </Modal>
  );
}
