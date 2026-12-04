import {
  Alert,
  Button,
  DatePicker,
  Descriptions,
  Drawer,
  Space,
  Spin,
  Statistic,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import {
  useGetMilkMonthly,
  useGetMilkMonthlyTotals,
} from '../../api/generated/koopapp';
import type {
  MilkMonthlyMemberRow,
  MilkPricePeriodDto,
} from '../../api/generated/model';
import dayjs from '../../dayjs';
import {
  formatDate,
  formatKg,
  formatMoney,
  formatUnitPrice,
  todayTurkey,
} from '../../format';
import { milkErrorMessage } from './milkErrors';

const MONTH_FORMAT = 'YYYY-MM';

export default function MonthlyTab() {
  const [month, setMonth] = useState(dayjs(todayTurkey()).format(MONTH_FORMAT));
  const [memberId, setMemberId] = useState<string | null>(null);
  const query = useGetMilkMonthlyTotals({ month });
  const totals = query.data?.status === 200 ? query.data.data : undefined;

  const columns: ColumnsType<MilkMonthlyMemberRow> = [
    { title: 'Üye kodu', dataIndex: 'memberCode', width: 130 },
    { title: 'Ad soyad', dataIndex: 'fullName' },
    {
      title: 'Toplam süt',
      dataIndex: 'totalKg',
      align: 'right',
      render: (v: number) => formatKg(v),
    },
    {
      title: 'Brüt kazanç (kesintiler hariç)',
      dataIndex: 'grossEarnings',
      align: 'right',
      render: (v: number, row) => (
        <Space>
          {formatMoney(v)}
          {row.hasUnpricedMilk && <Tag color="orange">Fiyatsız gün var</Tag>}
        </Space>
      ),
    },
    {
      title: '',
      key: 'detail',
      render: (_, row) => (
        <Button
          size="small"
          onClick={() => setMemberId(row.memberId)}
          aria-label={`${row.fullName} aylık ayrıntı`}
        >
          Ayrıntı
        </Button>
      ),
    },
  ];

  return (
    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
      <DatePicker
        picker="month"
        allowClear={false}
        format={MONTH_FORMAT}
        value={dayjs(month, MONTH_FORMAT)}
        onChange={(v) => v && setMonth(v.format(MONTH_FORMAT))}
        aria-label="Ay"
      />
      {query.isError && (
        <Alert
          type="error"
          showIcon
          title="Aylık toplamlar alınamadı"
          description={milkErrorMessage(query.error, 'Sunucuya ulaşılamadı.')}
          action={<Button onClick={() => query.refetch()}>Tekrar dene</Button>}
        />
      )}
      {totals?.hasUnpricedMilk && (
        <Alert
          type="warning"
          showIcon
          title="Bazı süt kayıtları için fiyat tanımlı değil"
          description="Fiyatsız günlerin sütü kazanca eklenmedi; toplam eksik görünebilir. Fiyat girildiğinde hesap kendiliğinden güncellenir."
        />
      )}
      {totals && (
        <Space size="large">
          <Statistic
            title="Aylık toplam süt"
            value={formatKg(totals.totalKg)}
          />
          <Statistic
            title="Aylık brüt kazanç (kesintiler hariç)"
            value={formatMoney(totals.grossEarnings)}
          />
        </Space>
      )}
      <Table<MilkMonthlyMemberRow>
        rowKey="memberId"
        size="small"
        columns={columns}
        dataSource={totals?.members}
        loading={query.isPending}
        pagination={{ pageSize: 50, hideOnSinglePage: true }}
        locale={{ emptyText: 'Bu ayda süt kaydı yok' }}
      />
      <MemberMonthDrawer
        month={month}
        memberId={memberId}
        onClose={() => setMemberId(null)}
      />
    </Space>
  );
}

function MemberMonthDrawer({
  month,
  memberId,
  onClose,
}: {
  month: string;
  memberId: string | null;
  onClose: () => void;
}) {
  const query = useGetMilkMonthly(
    { month, memberId: memberId ?? '' },
    { query: { enabled: memberId !== null } },
  );
  const data = query.data?.status === 200 ? query.data.data : undefined;

  const periodColumns: ColumnsType<MilkPricePeriodDto> = [
    {
      title: 'Dönem',
      key: 'period',
      render: (_, p) => `${formatDate(p.firstDay)} – ${formatDate(p.lastDay)}`,
    },
    {
      title: 'Birim fiyat',
      dataIndex: 'unitPrice',
      align: 'right',
      render: (v: number) => `${formatUnitPrice(v)} / kg`,
    },
    {
      title: 'Süt',
      dataIndex: 'kg',
      align: 'right',
      render: (v: number) => formatKg(v),
    },
    {
      title: 'Tutar',
      dataIndex: 'grossAmount',
      align: 'right',
      render: (v: number) => formatMoney(v),
    },
  ];

  return (
    <Drawer
      open={memberId !== null}
      onClose={onClose}
      size="large"
      title={`Aylık süt özeti — ${month}`}
      destroyOnHidden
    >
      {query.isPending && memberId !== null ? (
        <Spin />
      ) : query.isError ? (
        <Alert
          type="error"
          showIcon
          title="Aylık özet alınamadı"
          description={milkErrorMessage(query.error, 'Sunucuya ulaşılamadı.')}
        />
      ) : data ? (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          {data.hasUnpricedMilk && (
            <Alert
              type="warning"
              showIcon
              title={
                data.warning ?? 'Bazı günler için süt fiyatı tanımlı değil.'
              }
              description={`Fiyatsız günler: ${data.unpricedDates
                .map((d) => formatDate(d))
                .join(', ')} (${formatKg(data.unpricedKg)} kazanca eklenmedi).`}
            />
          )}
          <Descriptions bordered size="small" column={1}>
            <Descriptions.Item label="Toplam süt">
              {formatKg(data.totalKg)}
            </Descriptions.Item>
            <Descriptions.Item label="Brüt kazanç (kesintiler hariç)">
              <b>{formatMoney(data.grossEarnings)}</b>
            </Descriptions.Item>
          </Descriptions>
          <Typography.Text strong>Fiyat dönemlerine göre döküm</Typography.Text>
          <Typography.Text type="secondary">
            Ay içinde fiyat değiştiyse her dönem kendi fiyatıyla hesaplanır;
            resmi tutar dönem tutarlarının toplamıdır.
          </Typography.Text>
          <Table<MilkPricePeriodDto>
            rowKey="priceEffectiveFrom"
            size="small"
            columns={periodColumns}
            dataSource={data.pricePeriods}
            pagination={false}
            locale={{ emptyText: 'Fiyatlı süt kaydı yok' }}
          />
        </Space>
      ) : null}
    </Drawer>
  );
}
