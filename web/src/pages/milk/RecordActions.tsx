import { useQueryClient } from '@tanstack/react-query';
import { Alert, Form, Input, InputNumber, Modal } from 'antd';
import { useState } from 'react';
import {
  useCorrectMilkRecord,
  useDeleteMilkRecord,
} from '../../api/generated/koopapp';
import ReasonDialog from '../../components/ReasonDialog';
import { formatDate, formatKg } from '../../format';
import { invalidateMilk } from './invalidate';
import { milkErrorMessage } from './milkErrors';
import { MAX_KG, shiftLabel } from './milkLabels';
import type { MilkShift } from '../../api/generated/model';

// Düzeltilecek/silinecek kaydın pencerede gösterilecek özeti
export type RecordTarget = {
  id: string;
  memberName: string;
  date: string;
  shift: MilkShift;
  quantityKg: number;
  note: string | null;
};

const describe = (t: RecordTarget) =>
  `${t.memberName} — ${formatDate(t.date)} ${shiftLabel[t.shift]} (${formatKg(t.quantityKg)})`;

type Values = { quantityKg: number; note?: string; reason: string };

export function CorrectRecordModal({
  target,
  onClose,
}: {
  target: RecordTarget | null;
  onClose: () => void;
}) {
  const [form] = Form.useForm<Values>();
  const queryClient = useQueryClient();
  const correct = useCorrectMilkRecord();
  const [error, setError] = useState<string | null>(null);

  const onFinish = async (values: Values) => {
    if (!target) return;
    setError(null);
    try {
      await correct.mutateAsync({
        id: target.id,
        data: {
          quantityKg: values.quantityKg,
          note: values.note?.trim() || null,
          reason: values.reason.trim(),
        },
      });
      await invalidateMilk(queryClient);
      onClose();
    } catch (e) {
      setError(milkErrorMessage(e, 'Kayıt düzeltilemedi. Tekrar deneyin.'));
    }
  };

  return (
    <Modal
      open={target !== null}
      title="Süt kaydını düzelt"
      okText="Düzeltmeyi kaydet"
      cancelText="Vazgeç"
      okButtonProps={{ loading: correct.isPending }}
      onOk={() => form.submit()}
      onCancel={onClose}
      afterClose={() => {
        form.resetFields();
        setError(null);
      }}
      maskClosable={false}
      destroyOnHidden
    >
      {target && (
        <Form<Values>
          form={form}
          layout="vertical"
          requiredMark={false}
          initialValues={{
            quantityKg: target.quantityKg,
            note: target.note ?? undefined,
          }}
          onFinish={onFinish}
          onValuesChange={() => setError(null)}
        >
          <p>{describe(target)}</p>
          {error && (
            <Alert
              type="error"
              showIcon
              title={error}
              style={{ marginBottom: 16 }}
            />
          )}
          <Form.Item
            label="Yeni miktar (kg)"
            name="quantityKg"
            rules={[
              { required: true, message: 'Miktar girin.' },
              {
                type: 'number',
                min: 0.01,
                max: MAX_KG,
                message: `Miktar 0’dan büyük, en fazla ${MAX_KG} kg olmalı.`,
              },
            ]}
          >
            <InputNumber
              min={0}
              precision={2}
              decimalSeparator=","
              style={{ width: 160 }}
            />
          </Form.Item>
          <Form.Item label="Not (isteğe bağlı)" name="note">
            <Input.TextArea rows={2} maxLength={500} />
          </Form.Item>
          <Form.Item
            label="Düzeltme gerekçesi"
            name="reason"
            extra="Gerekçe, eski ve yeni değerle birlikte işlem kaydına yazılır."
            rules={[
              { required: true, whitespace: true, message: 'Gerekçe yazın.' },
              { max: 500, message: 'Gerekçe en fazla 500 karakter olabilir.' },
            ]}
          >
            <Input.TextArea rows={2} maxLength={500} />
          </Form.Item>
        </Form>
      )}
    </Modal>
  );
}

export function DeleteRecordDialog({
  target,
  onClose,
}: {
  target: RecordTarget | null;
  onClose: () => void;
}) {
  const queryClient = useQueryClient();
  const del = useDeleteMilkRecord();
  const [error, setError] = useState<string | null>(null);

  const onSubmit = async (reason: string) => {
    if (!target) return;
    setError(null);
    try {
      await del.mutateAsync({ id: target.id, data: { reason } });
      await invalidateMilk(queryClient);
      onClose();
    } catch (e) {
      setError(milkErrorMessage(e, 'Kayıt silinemedi. Tekrar deneyin.'));
    }
  };

  return (
    <ReasonDialog
      open={target !== null}
      title="Süt kaydını sil"
      okText="Kaydı sil"
      loading={del.isPending}
      error={error}
      onSubmit={onSubmit}
      onCancel={() => {
        setError(null);
        onClose();
      }}
    >
      {target && (
        <>
          <b>{describe(target)}</b> kaydı silinecek. Silinen kayıt listelerden
          ve kazanç hesabından çıkar; işlem kaydında gerekçesiyle birlikte
          kalır.
        </>
      )}
    </ReasonDialog>
  );
}
