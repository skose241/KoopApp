import { useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Descriptions,
  Drawer,
  List,
  Radio,
  Skeleton,
  Space,
  Tag,
  Typography,
} from 'antd';
import { useState } from 'react';
import {
  useActivateUser,
  useAssignRole,
  useDeactivateUser,
  useGetUser,
  useListRoles,
  useRemoveRole,
  useWithdrawRoleProposal,
} from '../../api/generated/koopapp';
import {
  RoleAssignmentStatus,
  type PendingProposalItem,
  type RoleResponse,
  type UserRoleItem,
} from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { usePermissions } from '../../auth/usePermissions';
import ConfirmDialog from '../../components/ConfirmDialog';
import dayjs, { TURKEY_TZ } from '../../dayjs';
import {
  accountStatusColor,
  accountStatusLabel,
} from '../members/accountStatus';
import { invalidateUserData } from './invalidate';
import { userErrorMessage } from './userErrors';

type Pending =
  | { kind: 'remove'; role: UserRoleItem }
  | { kind: 'withdraw'; proposal: PendingProposalItem }
  | { kind: 'deactivate' }
  | { kind: 'activate' };

export const FINANCIAL_ROLE_NOTICE =
  'Bu rol Yönetim Kurulu onayından sonra geçerli olur.';
export const PROPOSAL_SENT_MESSAGE = 'Öneri Yönetim Kurulu onayına gönderildi.';

// Seçilemeyen rolün nedeni; seçilebiliyorsa null. Son karar sunucuda (409) verilir; bu yalnızca erken uyarıdır.
const disabledReason = (
  role: RoleResponse,
  assignedRoleIds: Set<string>,
  userHasAdmin: boolean,
  userHasFinancial: boolean,
): string | null => {
  if (assignedRoleIds.has(role.id)) return 'Bu rol kişide zaten var.';
  if (role.isAdmin && role.isFinancial)
    return 'Bu rol hem Yönetici hem mali yetki içerdiği için kimseye verilemez.';
  if (role.isFinancial && userHasAdmin)
    return 'Kişide Yönetici (Admin) rolü var. Yönetici mali rol alamaz.';
  if (role.isAdmin && userHasFinancial)
    return 'Kişide mali bir rol var. Mali rolü olan kişi Yönetici olamaz.';
  return null;
};

export default function UserDrawer({
  userId,
  onClose,
}: {
  userId: string | null;
  onClose: () => void;
}) {
  const queryClient = useQueryClient();
  const { has } = usePermissions();
  const user = useGetUser(userId ?? '', {
    query: { enabled: userId !== null },
  });
  const roles = useListRoles();
  const assign = useAssignRole();
  const remove = useRemoveRole();
  const withdraw = useWithdrawRoleProposal();
  const deactivate = useDeactivateUser();
  const activate = useActivateUser();

  const [selectedRoleId, setSelectedRoleId] = useState<string | null>(null);
  const [pending, setPending] = useState<Pending | null>(null);
  const [success, setSuccess] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const item = user.data?.status === 200 ? user.data.data : undefined;
  const roleList = roles.data?.status === 200 ? roles.data.data : [];

  const reset = () => {
    setSelectedRoleId(null);
    setPending(null);
    setSuccess(null);
    setError(null);
  };
  const close = () => {
    reset();
    onClose();
  };

  const run = async (action: () => Promise<unknown>, okMessage: string) => {
    setError(null);
    setSuccess(null);
    try {
      await action();
      setSuccess(okMessage);
      await invalidateUserData(queryClient);
    } catch (e) {
      setError(userErrorMessage(e, 'İşlem yapılamadı. Lütfen tekrar deneyin.'));
      // Başkası aynı anda değiştirmiş olabilir; güncel durumu göster
      await invalidateUserData(queryClient);
    } finally {
      setPending(null);
    }
  };

  const onAssign = async () => {
    if (!item || !selectedRoleId) return;
    setError(null);
    setSuccess(null);
    try {
      const res = await assign.mutateAsync({
        id: item.id,
        data: { roleId: selectedRoleId },
      });
      const status = res.status === 200 ? res.data.status : undefined;
      setSuccess(
        status === RoleAssignmentStatus.ProposalCreated
          ? PROPOSAL_SENT_MESSAGE
          : 'Rol eklendi.',
      );
      setSelectedRoleId(null);
    } catch (e) {
      setError(userErrorMessage(e, 'Rol eklenemedi. Lütfen tekrar deneyin.'));
    }
    await invalidateUserData(queryClient);
  };

  const assignedIds = new Set(item?.roles.map((r) => r.roleId) ?? []);
  const roleById = new Map(roleList.map((r) => [r.id, r]));
  const userHasAdmin = (item?.roles ?? []).some(
    (r) => roleById.get(r.roleId)?.isAdmin,
  );
  const userHasFinancial = (item?.roles ?? []).some((r) => r.isFinancial);
  const selectedRole = selectedRoleId
    ? roleById.get(selectedRoleId)
    : undefined;

  const busy =
    remove.isPending ||
    withdraw.isPending ||
    deactivate.isPending ||
    activate.isPending;

  const confirmCopy = (() => {
    if (!pending || !item) return null;
    switch (pending.kind) {
      case 'remove':
        return {
          title: 'Rolü kaldır',
          okText: 'Rolü kaldır',
          text: `${item.fullName} kişisinden "${pending.role.displayName}" rolü kaldırılacak. Kişi bu rolün izinlerini hemen kaybeder.`,
        };
      case 'withdraw':
        return {
          title: 'Öneriyi geri çek',
          okText: 'Geri çek',
          text: `"${pending.proposal.roleDisplayName}" rolü için gönderilen öneri geri çekilecek. Yönetim Kurulu artık bunu görmeyecek.`,
        };
      case 'deactivate':
        return {
          title: 'Kişiyi pasifleştir',
          okText: 'Pasifleştir',
          text: `${item.fullName} sisteme giriş yapamaz hale gelecek${item.isMember ? ' ve üyelik kaydı da pasif olacak' : ''}. Daha sonra tekrar aktifleştirebilirsiniz.`,
        };
      case 'activate':
        return {
          title: 'Kişiyi aktifleştir',
          okText: 'Aktifleştir',
          text: `${item.fullName} tekrar aktif olacak ve giriş yapabilecek.`,
        };
    }
  })();

  const onConfirm = () => {
    if (!pending || !item) return;
    switch (pending.kind) {
      case 'remove':
        return run(
          () =>
            remove.mutateAsync({ id: item.id, roleId: pending.role.roleId }),
          'Rol kaldırıldı.',
        );
      case 'withdraw':
        return run(
          () => withdraw.mutateAsync({ id: pending.proposal.proposalId }),
          'Öneri geri çekildi.',
        );
      case 'deactivate':
        return run(
          () => deactivate.mutateAsync({ id: item.id }),
          'Kişi pasifleştirildi.',
        );
      case 'activate':
        return run(
          () => activate.mutateAsync({ id: item.id }),
          'Kişi tekrar aktifleştirildi.',
        );
    }
  };

  return (
    <Drawer
      title="Kullanıcı ayrıntısı"
      open={userId !== null}
      onClose={close}
      size={520}
      destroyOnHidden
    >
      {user.isError && (
        <Alert type="error" showIcon title="Kullanıcı bilgisi alınamadı" />
      )}
      {userId !== null && user.isPending && <Skeleton active />}
      {item && (
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          {success && (
            <Alert
              type="success"
              showIcon
              closable={{ onClose: () => setSuccess(null) }}
              title={success}
            />
          )}
          {error && (
            <Alert
              type="error"
              showIcon
              closable={{ onClose: () => setError(null) }}
              title={error}
            />
          )}

          <Descriptions column={1} bordered size="small">
            <Descriptions.Item label="Ad soyad">
              {item.fullName}
            </Descriptions.Item>
            <Descriptions.Item label="TC kimlik no">
              {item.nationalIdMasked ?? '-'}
            </Descriptions.Item>
            {item.isMember && (
              <Descriptions.Item label="Üye kodu">
                {item.memberCode}
              </Descriptions.Item>
            )}
            <Descriptions.Item label="Durum">
              <Space>
                {item.isActive ? (
                  <Tag color="green">Aktif</Tag>
                ) : (
                  <Tag>Pasif</Tag>
                )}
                {item.accountStatus && (
                  <Tag color={accountStatusColor[item.accountStatus]}>
                    {accountStatusLabel[item.accountStatus]}
                  </Tag>
                )}
              </Space>
            </Descriptions.Item>
          </Descriptions>

          <section>
            <Typography.Title level={5}>Roller</Typography.Title>
            <List
              size="small"
              bordered
              locale={{ emptyText: 'Bu kişinin rolü yok' }}
              dataSource={item.roles}
              renderItem={(role) => (
                <List.Item
                  actions={[
                    <Button
                      key="remove"
                      size="small"
                      danger
                      disabled={busy}
                      onClick={() => setPending({ kind: 'remove', role })}
                      aria-label={`${role.displayName} rolünü kaldır`}
                    >
                      Kaldır
                    </Button>,
                  ]}
                >
                  {role.displayName}{' '}
                  {role.isFinancial && <Tag color="gold">Mali rol</Tag>}
                </List.Item>
              )}
            />
          </section>

          {item.pendingProposals.length > 0 && (
            <section>
              <Typography.Title level={5}>
                Onay bekleyen öneriler
              </Typography.Title>
              <List
                size="small"
                bordered
                dataSource={item.pendingProposals}
                renderItem={(p) => (
                  <List.Item
                    actions={[
                      <Button
                        key="withdraw"
                        size="small"
                        disabled={busy}
                        onClick={() =>
                          setPending({ kind: 'withdraw', proposal: p })
                        }
                        aria-label={`${p.roleDisplayName} önerisini geri çek`}
                      >
                        Geri çek
                      </Button>,
                    ]}
                  >
                    <List.Item.Meta
                      title={p.roleDisplayName}
                      description={`Öneren: ${p.proposedByName}, ${dayjs(p.proposedAtUtc).tz(TURKEY_TZ).format('DD.MM.YYYY HH:mm')}`}
                    />
                  </List.Item>
                )}
              />
            </section>
          )}

          <section>
            <Typography.Title level={5}>Rol ekle</Typography.Title>
            <Radio.Group
              value={selectedRoleId}
              onChange={(e) => {
                setSelectedRoleId(e.target.value as string);
                setSuccess(null);
                setError(null);
              }}
              style={{ width: '100%' }}
            >
              <Space orientation="vertical" style={{ width: '100%' }}>
                {roleList.map((role) => {
                  const reason = disabledReason(
                    role,
                    assignedIds,
                    userHasAdmin,
                    userHasFinancial,
                  );
                  return (
                    <div key={role.id}>
                      <Radio value={role.id} disabled={reason !== null}>
                        {role.displayName}{' '}
                        {role.isFinancial && <Tag color="gold">Mali rol</Tag>}
                      </Radio>
                      {reason && (
                        <div>
                          <Typography.Text
                            type="secondary"
                            style={{ marginLeft: 24, fontSize: 12 }}
                          >
                            {reason}
                          </Typography.Text>
                        </div>
                      )}
                    </div>
                  );
                })}
              </Space>
            </Radio.Group>
            {selectedRole?.isFinancial && (
              <Alert
                type="warning"
                showIcon
                style={{ marginTop: 12 }}
                title={FINANCIAL_ROLE_NOTICE}
                description="Rol hemen verilmez. Önce Yönetim Kuruluna öneri olarak gider."
              />
            )}
            <Button
              type="primary"
              style={{ marginTop: 12 }}
              disabled={!selectedRoleId}
              loading={assign.isPending}
              onClick={onAssign}
            >
              {selectedRole?.isFinancial ? 'Onaya gönder' : 'Rolü ekle'}
            </Button>
          </section>

          {has(Permissions.MembersRecordsDeactivate) && (
            <section>
              <Typography.Title level={5}>Hesap durumu</Typography.Title>
              {item.isActive ? (
                <Button
                  danger
                  disabled={busy}
                  onClick={() => setPending({ kind: 'deactivate' })}
                >
                  Pasifleştir
                </Button>
              ) : (
                <Button
                  disabled={busy}
                  onClick={() => setPending({ kind: 'activate' })}
                >
                  Tekrar aktifleştir
                </Button>
              )}
            </section>
          )}
        </Space>
      )}

      <ConfirmDialog
        open={pending !== null}
        title={confirmCopy?.title ?? ''}
        okText={confirmCopy?.okText ?? 'Tamam'}
        danger={pending?.kind !== 'activate'}
        loading={busy}
        onOk={onConfirm}
        onCancel={() => setPending(null)}
      >
        {confirmCopy?.text}
      </ConfirmDialog>
    </Drawer>
  );
}
