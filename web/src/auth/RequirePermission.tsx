import { Alert, Button, Result, Skeleton } from 'antd';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { usePermissions } from './usePermissions';

type Props = {
  /** Bu izinlerden EN AZ BİRİ yeterlidir. */
  anyOf: string[];
  children: ReactNode;
};

// İzinsiz sayfaya doğrudan gidilirse 403 gösterir. (Menüden gizleme tek başına yetmez.)
export default function RequirePermission({ anyOf, children }: Props) {
  const { isLoading, isError, refetch, hasAny } = usePermissions();

  if (isLoading) return <Skeleton active paragraph={{ rows: 4 }} />;
  if (isError) {
    return (
      <Alert
        type="error"
        showIcon
        title="İzinleriniz alınamadı"
        description="Sunucuya ulaşılamadı. Lütfen tekrar deneyin."
        action={<Button onClick={() => refetch()}>Tekrar dene</Button>}
      />
    );
  }
  if (!hasAny(...anyOf)) {
    return (
      <Result
        status="403"
        title="Bu sayfayı görüntüleme yetkiniz yok"
        subTitle="Yetkinizin olması gerektiğini düşünüyorsanız kooperatif yönetimiyle iletişime geçin."
        extra={
          <Link to="/">
            <Button type="primary">Ana sayfaya dön</Button>
          </Link>
        }
      />
    );
  }
  return <>{children}</>;
}
