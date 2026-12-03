import { Alert, Button, Card, Descriptions, Skeleton, Tag } from 'antd';
import { useGetSystemStatus } from '../api/generated/koopapp';
import { formatTurkeyTime } from '../dayjs';

// Backend Development dışında yalnızca durum ve veritabanı bağlantısını döndürür (bilgi sızdırmamak için);
// eksik alanlar "—" gösterilir.
const DASH = '—';

export default function SystemStatusPage() {
  const { data, isPending, isError, refetch, isFetching } =
    useGetSystemStatus();

  if (isPending) {
    return (
      <Card title="Sistem Durumu">
        <Skeleton active paragraph={{ rows: 4 }} />
      </Card>
    );
  }

  // API'ye hiç ulaşılamadığında (ağ hatası) ya da sunucu hata döndüğünde
  if (isError) {
    return (
      <Card title="Sistem Durumu">
        <Alert
          type="error"
          showIcon
          title="Sunucuya ulaşılamadı"
          description="API'ye bağlanılamadı ya da sunucu hata döndürdü. Sunucunun çalıştığından emin olup tekrar deneyin."
          action={
            <Button onClick={() => refetch()} loading={isFetching}>
              Tekrar dene
            </Button>
          }
        />
      </Card>
    );
  }

  // Orval yanıtı { data, status, headers } olarak sarar; asıl içerik data.data
  const status = data.data;
  const db = status.database;

  return (
    <Card
      title="Sistem Durumu"
      extra={
        <Button onClick={() => refetch()} loading={isFetching}>
          Yenile
        </Button>
      }
    >
      <Descriptions column={1} bordered>
        <Descriptions.Item label="API sürümü">
          {status.apiVersion ?? DASH}
        </Descriptions.Item>
        <Descriptions.Item label="Ortam">
          {status.environment ?? DASH}
        </Descriptions.Item>
        <Descriptions.Item label="Sunucu saati (Türkiye)">
          {status.serverTimeUtc ? formatTurkeyTime(status.serverTimeUtc) : DASH}
        </Descriptions.Item>
        <Descriptions.Item label="Veritabanı">
          {db.connected ? (
            <Tag color="green">Bağlı</Tag>
          ) : (
            <Tag color="red">Bağlantı yok</Tag>
          )}
          {db.provider}
        </Descriptions.Item>
        {db.error && (
          <Descriptions.Item label="Veritabanı hatası">
            {db.error}
          </Descriptions.Item>
        )}
      </Descriptions>
    </Card>
  );
}
