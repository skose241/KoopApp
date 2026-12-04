import { keepPreviousData } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Card,
  DatePicker,
  Select,
  Space,
  Statistic,
  Table,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import {
  useGetMilkDaily,
  useListMilkRecords,
} from '../../api/generated/koopapp';
import type {
  MilkDailyRow,
  MilkRecordDto,
  MilkShift,
} from '../../api/generated/model';
import dayjs from '../../dayjs';
import {
  DATE_FORMAT,
  DISPLAY_DATE_FORMAT,
  formatDate,
  formatKg,
  formatMoney,
  formatUnitPrice,
  todayTurkey,
} from '../../format';
import { milkErrorMessage } from './milkErrors';
import { shiftLabel, sourceLabel } from './milkLabels';
import MemberSelect from './MemberSelect';
import MonthlyTab from './MonthlyTab';
import {
  CorrectRecordModal,
  DeleteRecordDialog,
  type RecordTarget,
} from './RecordActions';

const PAGE_SIZE = 50;

export default function MilkRecordsPage() {
  const today = todayTurkey();
  // Varsayılan aralık: bu ayın başından bugüne
  const [range, setRange] = useState<[string, string]>([
    dayjs(today).startOf('month').format(DATE_FORMAT),
    today,
  ]);
  const [memberId, setMemberId] = useState<string | undefined>();
  const [shift, setShift] = useState<MilkShift | undefined>();

  return (
    <Card title="Süt Kayıtları ve Toplamlar">
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title="Gösterilen kazanç BRÜT tutardır: yem, borç, hizmet gibi kesintiler henüz düşülmemiştir. Net ödeme hakediş aşamasında hesaplanır."
      />
      <Tabs
        items={[
          {
            key: 'records',
            label: 'Kayıtlar',
            children: (
              <>
                <Filters
                  range={range}
                  onRange={setRange}
                  memberId={memberId}
                  onMember={setMemberId}
                  shift={shift}
                  onShift={setShift}
                  showShift
                />
                <RecordsTab range={range} memberId={memberId} shift={shift} />
              </>
            ),
          },
          {
            key: 'daily',
            label: 'Günlük toplamlar',
            children: (
              <>
                <Filters
                  range={range}
                  onRange={setRange}
                  memberId={memberId}
                  onMember={setMemberId}
                />
                <DailyTab range={range} memberId={memberId} />
              </>
            ),
          },
          {
            key: 'monthly',
            label: 'Aylık toplamlar',
            children: <MonthlyTab />,
          },
        ]}
      />
    </Card>
  );
}

function Filters({
  range,
  onRange,
  memberId,
  onMember,
  shift,
  onShift,
  showShift,
}: {
  range: [string, string];
  onRange: (r: [string, string]) => void;
  memberId?: string;
  onMember: (id: string | undefined) => void;
  shift?: MilkShift;
  onShift?: (s: MilkShift | undefined) => void;
  showShift?: boolean;
}) {
  return (
    <Space wrap style={{ marginBottom: 16 }}>
      <DatePicker.RangePicker
        allowClear={false}
        format={DISPLAY_DATE_FORMAT}
        value={[dayjs(range[0]), dayjs(range[1])]}
        onChange={(v) => {
          if (v?.[0] && v[1])
            onRange([v[0].format(DATE_FORMAT), v[1].format(DATE_FORMAT)]);
        }}
      />
      <MemberSelect value={memberId} onChange={onMember} />
      {showShift && (
        <Select<MilkShift>
          allowClear
          placeholder="Tüm vardiyalar"
          style={{ width: 160 }}
          value={shift}
          onChange={(v) => onShift?.(v)}
          options={[
            { value: 'Morning', label: 'Sabah' },
            { value: 'Evening', label: 'Akşam' },
          ]}
          aria-label="Vardiya"
        />
      )}
    </Space>
  );
}

function RecordsTab({
  range,
  memberId,
  shift,
}: {
  range: [string, string];
  memberId?: string;
  shift?: MilkShift;
}) {
  const [page, setPage] = useState(1);
  const [correcting, setCorrecting] = useState<RecordTarget | null>(null);
  const [deleting, setDeleting] = useState<RecordTarget | null>(null);

  const query = useListMilkRecords(
    {
      from: range[0],
      to: range[1],
      memberId,
      shift,
      page,
      pageSize: PAGE_SIZE,
    },
    { query: { placeholderData: keepPreviousData } },
  );
  const result = query.data?.status === 200 ? query.data.data : undefined;

  const target = (r: MilkRecordDto): RecordTarget => ({
    id: r.id,
    memberName: r.memberName,
    date: r.date,
    shift: r.shift,
    quantityKg: r.quantityKg,
    note: r.note,
  });

  const columns: ColumnsType<MilkRecordDto> = [
    {
      title: 'Tarih',
      dataIndex: 'date',
      width: 110,
      render: (d: string) => formatDate(d),
    },
    {
      title: 'Vardiya',
      dataIndex: 'shift',
      width: 90,
      render: (s: MilkShift) => shiftLabel[s],
    },
    { title: 'Üye kodu', dataIndex: 'memberCode', width: 120 },
    { title: 'Ad soyad', dataIndex: 'memberName' },
    {
      title: 'Miktar',
      dataIndex: 'quantityKg',
      align: 'right',
      render: (kg: number) => formatKg(kg),
    },
    {
      title: 'Kaynak',
      dataIndex: 'source',
      render: (s: MilkRecordDto['source']) => <Tag>{sourceLabel[s]}</Tag>,
    },
    {
      title: 'Giren',
      dataIndex: 'enteredByName',
      render: (n: string | null) => n ?? '—',
    },
    {
      title: 'Not',
      dataIndex: 'note',
      ellipsis: true,
      render: (n: string | null) => n ?? '',
    },
    {
      title: '',
      key: 'actions',
      render: (_, row) =>
        // canEdit sunucudan gelir: çalışan yalnızca kendi girdiği ve aynı gün içindeki kaydı düzeltebilir
        row.canEdit ? (
          <Space>
            <Button
              size="small"
              onClick={() => setCorrecting(target(row))}
              aria-label={`${row.memberName} ${formatDate(row.date)} kaydını düzelt`}
            >
              Düzelt
            </Button>
            <Button
              size="small"
              danger
              onClick={() => setDeleting(target(row))}
              aria-label={`${row.memberName} ${formatDate(row.date)} kaydını sil`}
            >
              Sil
            </Button>
          </Space>
        ) : null,
    },
  ];

  return (
    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
      {query.isError && (
        <Alert
          type="error"
          showIcon
          title="Kayıtlar alınamadı"
          description={milkErrorMessage(query.error, 'Sunucuya ulaşılamadı.')}
          action={<Button onClick={() => query.refetch()}>Tekrar dene</Button>}
        />
      )}
      {result && (
        <Statistic
          title="Seçili süzgeçteki toplam süt"
          value={formatKg(result.totalKg)}
        />
      )}
      <Table<MilkRecordDto>
        rowKey="id"
        size="small"
        columns={columns}
        dataSource={result?.items}
        loading={query.isPending || query.isFetching}
        locale={{ emptyText: 'Bu süzgeçte kayıt yok' }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: result?.totalCount ?? 0,
          showSizeChanger: false,
          showTotal: (total) => `Toplam ${total} kayıt`,
          onChange: setPage,
        }}
      />
      <CorrectRecordModal
        target={correcting}
        onClose={() => setCorrecting(null)}
      />
      <DeleteRecordDialog target={deleting} onClose={() => setDeleting(null)} />
    </Space>
  );
}

function DailyTab({
  range,
  memberId,
}: {
  range: [string, string];
  memberId?: string;
}) {
  const query = useGetMilkDaily({ from: range[0], to: range[1], memberId });
  const daily = query.data?.status === 200 ? query.data.data : undefined;
  const unpriced = daily?.days.filter((d) => !d.priceDefined) ?? [];

  const columns: ColumnsType<MilkDailyRow> = [
    {
      title: 'Tarih',
      dataIndex: 'date',
      render: (d: string) => formatDate(d),
    },
    {
      title: 'Sabah',
      dataIndex: 'morningKg',
      align: 'right',
      render: (v: number) => formatKg(v),
    },
    {
      title: 'Akşam',
      dataIndex: 'eveningKg',
      align: 'right',
      render: (v: number) => formatKg(v),
    },
    {
      title: 'Toplam',
      dataIndex: 'totalKg',
      align: 'right',
      render: (v: number) => <b>{formatKg(v)}</b>,
    },
    { title: 'Üye sayısı', dataIndex: 'memberCount', align: 'right' },
    {
      title: 'Birim fiyat',
      dataIndex: 'unitPrice',
      align: 'right',
      render: (v: number | null) => (v === null ? '—' : formatUnitPrice(v)),
    },
    {
      title: 'Brüt kazanç (kesintiler hariç)',
      dataIndex: 'grossAmount',
      align: 'right',
      render: (v: number | null, row) =>
        row.priceDefined && v !== null ? (
          formatMoney(v)
        ) : (
          <Tag color="orange">Fiyat tanımlı değil</Tag>
        ),
    },
  ];

  return (
    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
      {query.isError && (
        <Alert
          type="error"
          showIcon
          title="Günlük toplamlar alınamadı"
          description={milkErrorMessage(query.error, 'Sunucuya ulaşılamadı.')}
          action={<Button onClick={() => query.refetch()}>Tekrar dene</Button>}
        />
      )}
      {unpriced.length > 0 && (
        <Alert
          type="warning"
          showIcon
          title="Bazı günler için süt fiyatı tanımlı değil"
          description={`Bu günlerin kazancı hesaplanamadı: ${unpriced
            .map((d) => formatDate(d.date))
            .join(', ')}. Fiyatlar ekranından geçerli bir süt fiyatı girin.`}
        />
      )}
      {daily && (
        <Statistic
          title="Aralıktaki toplam süt"
          value={formatKg(daily.totalKg)}
        />
      )}
      <Typography.Text type="secondary">
        Günlük kazanç bilgi amaçlıdır; günlüklerin toplamı aylık resmi tutardan
        birkaç kuruş farklı olabilir. Resmi tutar “Aylık toplamlar”dadır.
      </Typography.Text>
      <Table<MilkDailyRow>
        rowKey="date"
        size="small"
        columns={columns}
        dataSource={daily?.days}
        loading={query.isPending}
        pagination={{ pageSize: 31, hideOnSinglePage: true }}
        locale={{ emptyText: 'Bu aralıkta süt kaydı yok' }}
      />
    </Space>
  );
}
