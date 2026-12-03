import { keepPreviousData } from '@tanstack/react-query';
import { Alert, Button, Card, Input, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { useListMembers } from '../../api/generated/koopapp';
import type { MemberDto } from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { usePermissions } from '../../auth/usePermissions';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import { accountStatusColor, accountStatusLabel } from './accountStatus';
import MemberDrawer from './MemberDrawer';

const DEFAULT_PAGE_SIZE = 20;

export default function MembersPage() {
  const { has } = usePermissions();
  // Sunucu yalnızca View.All'da TC/telefon/mahalle/durum alanlarını gönderir (View.Basic'te JSON'a hiç yazılmaz);
  // sütunları da buna göre göstermiyoruz ki boş sütun görünmesin.
  const showFull = has(Permissions.MembersRecordsViewAll);

  const [searchText, setSearchText] = useState('');
  const search = useDebouncedValue(searchText.trim());
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(DEFAULT_PAGE_SIZE);
  const [selectedId, setSelectedId] = useState<string | null>(null);

  const { data, isPending, isError, isFetching, refetch } = useListMembers(
    { search: search || undefined, page, pageSize },
    // Sayfa/arama değişirken önceki sonuç ekranda kalsın (tablo titremesin)
    { query: { placeholderData: keepPreviousData } },
  );
  const result = data?.status === 200 ? data.data : undefined;

  const columns: ColumnsType<MemberDto> = [
    { title: 'Üye kodu', dataIndex: 'memberCode', width: 130 },
    { title: 'Ad soyad', dataIndex: 'fullName' },
  ];
  if (showFull) {
    columns.push(
      { title: 'TC kimlik no', dataIndex: 'nationalIdMasked' },
      { title: 'Telefon', dataIndex: 'phoneNumber' },
      { title: 'Mahalle / Mevki', dataIndex: 'neighborhood' },
      {
        title: 'Hesap durumu',
        dataIndex: 'accountStatus',
        render: (status: MemberDto['accountStatus']) =>
          status ? (
            <Tag color={accountStatusColor[status]}>
              {accountStatusLabel[status]}
            </Tag>
          ) : null,
      },
      {
        title: 'Durum',
        dataIndex: 'isActive',
        render: (active: boolean | null) =>
          active === null ? null : active ? (
            <Tag color="green">Aktif</Tag>
          ) : (
            <Tag>Pasif</Tag>
          ),
      },
    );
  }

  return (
    <Card title="Üyeler">
      {isError && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title="Üyeler alınamadı"
          description="Sunucuya ulaşılamadı ya da bu listeyi görüntüleme yetkiniz yok."
          action={<Button onClick={() => refetch()}>Tekrar dene</Button>}
        />
      )}
      <Input.Search
        allowClear
        placeholder="Ad soyad ya da üye kodu ile ara"
        style={{ maxWidth: 360, marginBottom: 16 }}
        value={searchText}
        onChange={(e) => {
          setSearchText(e.target.value);
          setPage(1);
        }}
      />
      <Table<MemberDto>
        rowKey="id"
        columns={columns}
        dataSource={result?.items}
        loading={isPending || isFetching}
        locale={{ emptyText: 'Kayıt bulunamadı' }}
        onRow={(row) => ({
          onClick: () => setSelectedId(row.id),
          style: { cursor: 'pointer' },
        })}
        pagination={{
          current: page,
          pageSize,
          total: result?.totalCount ?? 0,
          showSizeChanger: true,
          showTotal: (total) => `Toplam ${total} üye`,
          onChange: (p, size) => {
            setPage(size === pageSize ? p : 1);
            setPageSize(size);
          },
        }}
      />
      <MemberDrawer memberId={selectedId} onClose={() => setSelectedId(null)} />
    </Card>
  );
}
