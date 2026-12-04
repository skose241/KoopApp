import { Card, Tabs } from 'antd';
import { useSearchParams } from 'react-router-dom';
import { Permissions } from '../../auth/permissions';
import { usePermissions } from '../../auth/usePermissions';
import MemberImportPage from '../members/MemberImportPage';
import MilkImportTab from './MilkImportTab';
import PriceImportTab from './PriceImportTab';

// Üç Excel içe aktarma tek ekranda sekme olarak durur. Sayfaya girmek için "içe aktarma" izni yeter;
// fiyat ve süt sekmeleri ilgili alan iznini de ister (backend iki izni birlikte arar):
// fiyat yazan içe aktarma "fiyat girme", süt yazan içe aktarma "her kaydı ekleme" yetkisinin dolaylı yolu olmasın.
export default function ImportPage() {
  const { has } = usePermissions();
  const [params, setParams] = useSearchParams();

  const items = [
    {
      key: 'uyeler',
      label: 'Üyeler',
      children: <MemberImportPage embedded />,
    },
    ...(has(Permissions.ContractsPricesManage)
      ? [{ key: 'fiyat', label: 'Fiyat geçmişi', children: <PriceImportTab /> }]
      : []),
    ...(has(Permissions.MilkRecordsEditAny)
      ? [{ key: 'sut', label: 'Süt kayıtları', children: <MilkImportTab /> }]
      : []),
  ];
  const requested = params.get('sekme');
  const active = items.some((i) => i.key === requested) ? requested! : 'uyeler';

  return (
    <Card title="Excel İçe Aktarma">
      <Tabs
        activeKey={active}
        onChange={(key) => setParams({ sekme: key }, { replace: true })}
        items={items}
      />
    </Card>
  );
}
