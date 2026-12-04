import { newClientId } from '../../clientId';
import {
  Alert,
  Button,
  Card,
  DatePicker,
  Input,
  Segmented,
  Space,
  Spin,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useQueryClient } from '@tanstack/react-query';
import { useRef, useState } from 'react';
import {
  useGetShiftSheet,
  useSaveMilkBatch,
} from '../../api/generated/koopapp';
import type {
  MilkShift,
  SaveMilkBatchSummary,
  ShiftSheetDto,
  ShiftSheetRow,
} from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { usePermissions } from '../../auth/usePermissions';
import dayjs from '../../dayjs';
import {
  DATE_FORMAT,
  DISPLAY_DATE_FORMAT,
  formatKg,
  guessShift,
  todayTurkey,
} from '../../format';
import { invalidateMilk } from './invalidate';
import { milkErrorMessage, milkRowErrorMessage } from './milkErrors';
import { MAX_KG, shiftLabel } from './milkLabels';
import {
  CorrectRecordModal,
  DeleteRecordDialog,
  type RecordTarget,
} from './RecordActions';

type Parsed =
  | { state: 'empty' }
  | { state: 'invalid'; message: string }
  | { state: 'ok'; kg: number };

// Defterden yazarken virgül de nokta da kabul edilir. Boş satır = o gün süt yok, kaydedilmez.
const parseQuantity = (text: string | undefined): Parsed => {
  const t = (text ?? '').trim().replace(',', '.');
  if (t === '') return { state: 'empty' };
  if (!/^\d+(\.\d{1,2})?$/.test(t))
    return {
      state: 'invalid',
      message: 'Sayı girin (en fazla 2 ondalık, örn. 125,5).',
    };
  const kg = Number(t);
  if (kg <= 0)
    return { state: 'invalid', message: 'Miktar 0’dan büyük olmalı.' };
  if (kg > MAX_KG)
    return {
      state: 'invalid',
      message: `Miktar ${MAX_KG} kg’ı aşıyor; yanlış yazılmış olabilir.`,
    };
  return { state: 'ok', kg };
};

export default function MilkEntryPage() {
  const { has } = usePermissions();
  // Çalışan yalnızca bugün ve dün için girer; her kaydı düzeltebilen (Muhasebe) geçmişe de girer.
  const canBackdate = has(Permissions.MilkRecordsEditAny);
  const today = todayTurkey();
  const [date, setDate] = useState(today);
  const [shift, setShift] = useState<MilkShift>(guessShift);

  const sheetQuery = useGetShiftSheet({ date, shift });
  const sheet =
    sheetQuery.data?.status === 200 ? sheetQuery.data.data : undefined;

  const disabledDate = (current: dayjs.Dayjs) =>
    current.isAfter(dayjs(today), 'day') ||
    (!canBackdate && current.isBefore(dayjs(today).subtract(1, 'day'), 'day'));

  return (
    <Card title="Süt Girişi (Vardiya Tablosu)">
      <Space size="large" wrap style={{ marginBottom: 16 }}>
        <Space>
          <Typography.Text>Tarih:</Typography.Text>
          <DatePicker
            allowClear={false}
            format={DISPLAY_DATE_FORMAT}
            value={dayjs(date)}
            disabledDate={disabledDate}
            onChange={(v) => v && setDate(v.format(DATE_FORMAT))}
            aria-label="Tarih"
          />
        </Space>
        <Segmented<MilkShift>
          value={shift}
          onChange={setShift}
          options={[
            { label: 'Sabah', value: 'Morning' },
            { label: 'Akşam', value: 'Evening' },
          ]}
        />
      </Space>
      {!canBackdate && (
        <Typography.Paragraph type="secondary">
          Yalnızca bugün ve dün için kayıt girebilirsiniz. Daha eski tarihleri
          Muhasebe girer.
        </Typography.Paragraph>
      )}

      {sheetQuery.isPending ? (
        <Spin style={{ display: 'block', margin: '40px auto' }} />
      ) : sheetQuery.isError || !sheet ? (
        <Alert
          type="error"
          showIcon
          title="Vardiya tablosu alınamadı"
          description={milkErrorMessage(
            sheetQuery.error,
            'Sunucuya ulaşılamadı ya da bu tarihe giriş yetkiniz yok.',
          )}
          action={
            <Button onClick={() => sheetQuery.refetch()}>Tekrar dene</Button>
          }
        />
      ) : (
        // Tarih/vardiya değişince tablo sıfırdan kurulur: yazılan değerler ve satır kimlikleri başka vardiyaya taşınmaz.
        <ShiftSheetTable key={`${date}-${shift}`} sheet={sheet} />
      )}
    </Card>
  );
}

function ShiftSheetTable({ sheet }: { sheet: ShiftSheetDto }) {
  const queryClient = useQueryClient();
  const saveBatch = useSaveMilkBatch();
  const containerRef = useRef<HTMLDivElement>(null);
  const [values, setValues] = useState<Record<string, string>>({});
  const [rowErrors, setRowErrors] = useState<Record<string, string>>({});
  // Her satırın istemci kayıt kimliği BİR KEZ üretilir ve tekrar gönderimde aynı kalır:
  // ağ hatasında "tekrar dene" aynı kimlikle gider, sunucu çift kayıt yazmaz (idempotent).
  const clientIds = useRef<Record<string, string>>({});
  const [summary, setSummary] = useState<SaveMilkBatchSummary | null>(null);
  const [networkError, setNetworkError] = useState<string | null>(null);
  const [correcting, setCorrecting] = useState<RecordTarget | null>(null);
  const [deleting, setDeleting] = useState<RecordTarget | null>(null);

  const readOnly = !sheet.canEnter;
  const saving = saveBatch.isPending;

  // Kaydedilmemiş (kaydı olmayan) satırlar ve girilen değerlerin durumu
  const newRows = sheet.rows.filter((r) => !r.record);
  const parsed = new Map(
    newRows.map((r) => [r.memberId, parseQuantity(values[r.memberId])]),
  );
  const okRows = newRows.filter((r) => parsed.get(r.memberId)?.state === 'ok');
  const invalidCount = newRows.filter(
    (r) => parsed.get(r.memberId)?.state === 'invalid',
  ).length;

  // Toplam: kayıtlı + yeni yazılanlar. Sayıları "yüzde bir kg" tamsayısıyla topluyoruz ki 0,1+0,2 gibi
  // kayan nokta artığı görünmesin.
  const totalHundredths =
    sheet.rows.reduce(
      (sum, r) => sum + (r.record ? Math.round(r.record.quantityKg * 100) : 0),
      0,
    ) +
    okRows.reduce((sum, r) => {
      const p = parsed.get(r.memberId);
      return sum + (p?.state === 'ok' ? Math.round(p.kg * 100) : 0);
    }, 0);

  const save = async () => {
    setNetworkError(null);
    setSummary(null);
    const entries = okRows.map((r) => {
      clientIds.current[r.memberId] ??= newClientId();
      const p = parsed.get(r.memberId);
      return {
        clientRecordId: clientIds.current[r.memberId],
        memberId: r.memberId,
        date: sheet.date,
        shift: sheet.shift,
        quantityKg: p?.state === 'ok' ? p.kg : 0,
      };
    });
    if (entries.length === 0) return;
    try {
      const res = await saveBatch.mutateAsync({ data: { entries } });
      if (res.status !== 200) return;
      const errors: Record<string, string> = {};
      const savedIds: string[] = [];
      for (const r of res.data.results) {
        if (r.status === 'Rejected')
          errors[r.memberId] = milkRowErrorMessage(r.errorCode, r.message);
        else {
          savedIds.push(r.memberId);
          // Kaydedilen satırın kimliği/değeri bırakılır: kayıt sonradan silinirse yeni giriş yeni kimlik alsın
          delete clientIds.current[r.memberId];
        }
      }
      setRowErrors(errors);
      setValues((prev) => {
        const next = { ...prev };
        for (const id of savedIds) delete next[id];
        return next;
      });
      setSummary(res.data.summary);
      // Kaydedilen satırlar sunucudan "kayıtlı satır" olarak yeniden gelir
      await invalidateMilk(queryClient);
    } catch (e) {
      setNetworkError(
        milkErrorMessage(e, 'Kayıtlar gönderilemedi. Tekrar deneyin.'),
      );
    }
  };

  // Enter / aşağı ok: bir alt satırın kutusuna geç (defterden hızlı aktarım için)
  const onKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key !== 'Enter' && e.key !== 'ArrowDown' && e.key !== 'ArrowUp')
      return;
    const inputs = Array.from(
      containerRef.current?.querySelectorAll<HTMLInputElement>(
        'input[data-milk-input]:not(:disabled)',
      ) ?? [],
    );
    const i = inputs.indexOf(e.currentTarget);
    const next = inputs[e.key === 'ArrowUp' ? i - 1 : i + 1];
    if (next) {
      e.preventDefault();
      next.focus();
    } else if (e.key === 'Enter') {
      e.preventDefault();
    }
  };

  const columns: ColumnsType<ShiftSheetRow> = [
    { title: 'Üye kodu', dataIndex: 'memberCode', width: 130 },
    { title: 'Ad soyad', dataIndex: 'fullName' },
    {
      title: 'Süt (kg)',
      key: 'quantity',
      width: 360,
      render: (_, row) => {
        if (row.record) {
          const rec = row.record;
          const target: RecordTarget = {
            id: rec.id,
            memberName: row.fullName,
            date: sheet.date,
            shift: sheet.shift,
            quantityKg: rec.quantityKg,
            note: rec.note,
          };
          return (
            <Space>
              <Tag color="green">Kayıtlı</Tag>
              <b>{formatKg(rec.quantityKg)}</b>
              {rec.canEdit && (
                <>
                  {/* tabIndex -1: Tab ile gezerken yalnızca giriş kutuları durur (hızlı giriş için) */}
                  <Button
                    size="small"
                    tabIndex={-1}
                    onClick={() => setCorrecting(target)}
                    aria-label={`${row.fullName} kaydını düzelt`}
                  >
                    Düzelt
                  </Button>
                  <Button
                    size="small"
                    danger
                    tabIndex={-1}
                    onClick={() => setDeleting(target)}
                    aria-label={`${row.fullName} kaydını sil`}
                  >
                    Sil
                  </Button>
                </>
              )}
            </Space>
          );
        }
        const p = parsed.get(row.memberId);
        const message =
          p?.state === 'invalid' ? p.message : rowErrors[row.memberId];
        return (
          <div>
            <Input
              data-milk-input
              aria-label={`${row.fullName} süt miktarı (kg)`}
              inputMode="decimal"
              autoComplete="off"
              style={{ width: 160 }}
              suffix="kg"
              disabled={readOnly || saving}
              status={message ? 'error' : undefined}
              value={values[row.memberId] ?? ''}
              onFocus={(e) => e.target.select()}
              onKeyDown={onKeyDown}
              onChange={(e) => {
                const v = e.target.value;
                setValues((prev) => ({ ...prev, [row.memberId]: v }));
                // Yazmaya başlayınca sunucudan gelen eski hata silinir
                setRowErrors((prev) => {
                  const next = { ...prev };
                  delete next[row.memberId];
                  return next;
                });
                setSummary(null);
              }}
            />
            {message && (
              <div>
                <Typography.Text type="danger" style={{ fontSize: 12 }}>
                  {message}
                </Typography.Text>
              </div>
            )}
          </div>
        );
      },
    },
  ];

  return (
    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
      {readOnly && (
        <Alert
          type="warning"
          showIcon
          title="Bu tarihe kayıt girme yetkiniz yok; tablo yalnızca okunur."
        />
      )}
      {networkError && (
        <Alert
          type="error"
          showIcon
          title={networkError}
          description="Tekrar denerseniz aynı kayıtlar aynı kimlikle gönderilir; çift kayıt oluşmaz."
          action={<Button onClick={save}>Tekrar dene</Button>}
        />
      )}
      {summary && (
        <Alert
          type={summary.rejected > 0 ? 'warning' : 'success'}
          showIcon
          title={
            summary.rejected > 0
              ? `${summary.saved + summary.alreadySaved} satır kaydedildi, ${summary.rejected} satır kaydedilemedi.`
              : `${summary.saved + summary.alreadySaved} satır kaydedildi.`
          }
          description={
            summary.rejected > 0
              ? 'Kaydedilemeyen satırlar kırmızı işaretlendi; düzeltip tekrar kaydedin. Kaydedilenler tekrar gönderilmez.'
              : undefined
          }
        />
      )}

      <div ref={containerRef}>
        <Table<ShiftSheetRow>
          rowKey="memberId"
          size="small"
          columns={columns}
          dataSource={sheet.rows}
          pagination={false}
          locale={{ emptyText: 'Aktif üye yok' }}
          onRow={(row) => ({
            style: row.record ? { background: '#f6ffed' } : undefined,
          })}
          summary={() => (
            <Table.Summary fixed>
              <Table.Summary.Row>
                <Table.Summary.Cell index={0} colSpan={2}>
                  <b>Vardiya toplamı ({shiftLabel[sheet.shift]})</b>
                </Table.Summary.Cell>
                <Table.Summary.Cell index={2}>
                  <b>{formatKg(totalHundredths / 100)}</b>
                </Table.Summary.Cell>
              </Table.Summary.Row>
            </Table.Summary>
          )}
        />
      </div>

      <Space>
        <Button
          type="primary"
          size="large"
          loading={saving}
          disabled={readOnly || okRows.length === 0 || invalidCount > 0}
          onClick={save}
        >
          Kaydet
          {okRows.length > 0 ? ` (${okRows.length} satır)` : ''}
        </Button>
        {invalidCount > 0 && (
          <Typography.Text type="danger">
            Kırmızı işaretli {invalidCount} satırı düzeltin ya da boşaltın.
          </Typography.Text>
        )}
        {invalidCount === 0 && okRows.length === 0 && !readOnly && (
          <Typography.Text type="secondary">
            Süt veren üyelerin satırına kg yazın; boş satırlar kaydedilmez.
          </Typography.Text>
        )}
      </Space>

      <CorrectRecordModal
        target={correcting}
        onClose={() => setCorrecting(null)}
      />
      <DeleteRecordDialog target={deleting} onClose={() => setDeleting(null)} />
    </Space>
  );
}
