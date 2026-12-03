import { CheckOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Skeleton, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useListPermissions, useListRoles } from '../../api/generated/koopapp';
import type { PermissionResponse } from '../../api/generated/model';

// Yalnızca GÖRÜNTÜLEME: rol izinlerini değiştiren bir uç nokta henüz yok.
export default function RolesPage() {
  const roles = useListRoles();
  const permissions = useListPermissions();

  if (roles.isPending || permissions.isPending) {
    return (
      <Card title="Roller ve İzinler">
        <Skeleton active paragraph={{ rows: 8 }} />
      </Card>
    );
  }
  if (
    roles.isError ||
    permissions.isError ||
    roles.data.status !== 200 ||
    permissions.data.status !== 200
  ) {
    return (
      <Card title="Roller ve İzinler">
        <Alert
          type="error"
          showIcon
          title="Roller ve izinler alınamadı"
          action={
            <Button
              onClick={() => {
                roles.refetch();
                permissions.refetch();
              }}
            >
              Tekrar dene
            </Button>
          }
        />
      </Card>
    );
  }

  const roleList = roles.data.data;
  const permissionList = permissions.data.data;

  // İzinleri gruba göre kümele (backend kataloğundaki sırayı koru)
  const groups = [...new Set(permissionList.map((p) => p.group))];
  const sorted = groups.flatMap((g) =>
    permissionList.filter((p) => p.group === g),
  );

  const columns: ColumnsType<PermissionResponse> = [
    {
      title: 'Grup',
      dataIndex: 'group',
      width: 200,
      // Aynı gruptaki ardışık satırlar birleştirilir (matris okunaklı olsun)
      onCell: (_, index) => {
        const i = index ?? 0;
        if (i > 0 && sorted[i - 1].group === sorted[i].group)
          return { rowSpan: 0 };
        return {
          rowSpan: sorted.filter((p) => p.group === sorted[i].group).length,
        };
      },
    },
    {
      title: 'İzin',
      dataIndex: 'description',
      render: (description: string, p) => (
        <>
          {description} {p.isFinancial && <Tag color="gold">Mali</Tag>}
          <div>
            <code style={{ fontSize: 12, color: '#888' }}>{p.name}</code>
          </div>
        </>
      ),
    },
    ...roleList.map((role) => ({
      title: role.displayName,
      key: role.id,
      align: 'center' as const,
      width: 110,
      render: (_: unknown, p: PermissionResponse) =>
        role.permissions.includes(p.name) ? (
          <CheckOutlined
            aria-label={`${role.displayName}: var`}
            style={{ color: '#389e0d' }}
          />
        ) : null,
    })),
  ];

  return (
    <Card title="Roller ve İzinler">
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title="Rol izinlerini değiştirme yakında"
        description="Bu sayfa şimdilik yalnızca görüntülemek içindir."
      />
      <Table<PermissionResponse>
        rowKey="name"
        size="small"
        bordered
        columns={columns}
        dataSource={sorted}
        pagination={false}
        scroll={{ x: 'max-content' }}
      />
    </Card>
  );
}
