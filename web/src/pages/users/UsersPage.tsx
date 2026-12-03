import { PlusOutlined } from '@ant-design/icons';
import { keepPreviousData } from '@tanstack/react-query';
import { Alert, Button, Card, Input, Select, Space, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { useListRoles, useListUsers } from '../../api/generated/koopapp';
import type { UserListItem } from '../../api/generated/model';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import {
  accountStatusColor,
  accountStatusLabel,
} from '../members/accountStatus';
import CreateStaffModal from './CreateStaffModal';
import UserDrawer from './UserDrawer';

const DEFAULT_PAGE_SIZE = 20;

export default function UsersPage() {
  const [searchText, setSearchText] = useState('');
  const search = useDebouncedValue(searchText.trim());
  const [roleId, setRoleId] = useState<string | undefined>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(DEFAULT_PAGE_SIZE);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);

  const roles = useListRoles();
  const roleList = roles.data?.status === 200 ? roles.data.data : [];

  const { data, isPending, isError, isFetching, refetch } = useListUsers(
    { search: search || undefined, roleId, page, pageSize },
    { query: { placeholderData: keepPreviousData } },
  );
  const result = data?.status === 200 ? data.data : undefined;

  const columns: ColumnsType<UserListItem> = [
    { title: 'Ad soyad', dataIndex: 'fullName' },
    { title: 'TC kimlik no', dataIndex: 'nationalIdMasked' },
    {
      title: 'Roller',
      dataIndex: 'roles',
      render: (_: unknown, u) =>
        u.roles.length === 0 ? (
          <span style={{ color: '#999' }}>Rol yok</span>
        ) : (
          u.roles.map((r) => (
            <Tag key={r.roleId} color={r.isFinancial ? 'gold' : undefined}>
              {r.displayName}
              {r.isFinancial ? ' (mali)' : ''}
            </Tag>
          ))
        ),
    },
    {
      title: 'Durum',
      key: 'status',
      render: (_: unknown, u) => (
        <>
          {u.isActive ? <Tag color="green">Aktif</Tag> : <Tag>Pasif</Tag>}
          {u.accountStatus && (
            <Tag color={accountStatusColor[u.accountStatus]}>
              {accountStatusLabel[u.accountStatus]}
            </Tag>
          )}
        </>
      ),
    },
    {
      title: 'Onay bekleyen',
      key: 'pending',
      render: (_: unknown, u) =>
        u.pendingProposals.map((p) => (
          <Tag key={p.proposalId} color="blue">
            {p.roleDisplayName}
          </Tag>
        )),
    },
  ];

  return (
    <Card
      title="Kullanıcılar"
      extra={
        <Button
          type="primary"
          icon={<PlusOutlined />}
          onClick={() => setCreating(true)}
        >
          Personel hesabı aç
        </Button>
      }
    >
      {isError && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title="Kullanıcılar alınamadı"
          description="Sunucuya ulaşılamadı ya da bu listeyi görüntüleme yetkiniz yok."
          action={<Button onClick={() => refetch()}>Tekrar dene</Button>}
        />
      )}
      <Space wrap style={{ marginBottom: 16 }}>
        <Input.Search
          allowClear
          placeholder="Ad, üye kodu ya da tam TC ile ara"
          style={{ width: 320 }}
          value={searchText}
          onChange={(e) => {
            setSearchText(e.target.value);
            setPage(1);
          }}
        />
        <Select
          allowClear
          placeholder="Role göre süz"
          aria-label="Role göre süz"
          style={{ width: 220 }}
          value={roleId}
          options={roleList.map((r) => ({ value: r.id, label: r.displayName }))}
          onChange={(v) => {
            setRoleId(v);
            setPage(1);
          }}
        />
      </Space>
      <Table<UserListItem>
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
          showTotal: (total) => `Toplam ${total} kullanıcı`,
          onChange: (p, size) => {
            setPage(size === pageSize ? p : 1);
            setPageSize(size);
          },
        }}
      />
      <UserDrawer userId={selectedId} onClose={() => setSelectedId(null)} />
      <CreateStaffModal open={creating} onClose={() => setCreating(false)} />
    </Card>
  );
}
