import { keepPreviousData, useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Select, Space, Table, Tabs, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import {
  useApproveRoleProposal,
  useListRoleProposals,
  useRejectRoleProposal,
} from '../../api/generated/koopapp';
import {
  ProposalStatus,
  type RoleProposalItem,
} from '../../api/generated/model';
import { Permissions } from '../../auth/permissions';
import { usePermissions } from '../../auth/usePermissions';
import ConfirmDialog from '../../components/ConfirmDialog';
import dayjs, { TURKEY_TZ } from '../../dayjs';
import { invalidateUserData } from '../users/invalidate';
import { userErrorMessage } from '../users/userErrors';

const statusLabel: Record<ProposalStatus, string> = {
  Pending: 'Onay bekliyor',
  Approved: 'Onaylandı',
  Rejected: 'Reddedildi',
  Withdrawn: 'Geri çekildi',
};
const statusColor: Record<ProposalStatus, string> = {
  Pending: 'blue',
  Approved: 'green',
  Rejected: 'red',
  Withdrawn: 'default',
};

const formatTime = (utc: string) =>
  dayjs(utc).tz(TURKEY_TZ).format('DD.MM.YYYY HH:mm');

const PAGE_SIZE = 20;

type Decision = { kind: 'approve' | 'reject'; proposal: RoleProposalItem };

export default function RoleProposalsPage() {
  const { has } = usePermissions();
  // Yalnızca Yönetim Kurulu karar verir; Admin (Users.Roles.Manage) listeyi salt okunur görür.
  const canDecide = has(Permissions.UsersRolesApproveFinancial);
  const queryClient = useQueryClient();
  const approve = useApproveRoleProposal();
  const reject = useRejectRoleProposal();

  const [tab, setTab] = useState<'pending' | 'history'>('pending');
  const [historyStatus, setHistoryStatus] = useState<ProposalStatus>(
    ProposalStatus.Approved,
  );
  const [page, setPage] = useState(1);
  const [decision, setDecision] = useState<Decision | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  const status = tab === 'pending' ? ProposalStatus.Pending : historyStatus;
  const { data, isPending, isFetching, isError, refetch } =
    useListRoleProposals(
      { status, page, pageSize: PAGE_SIZE },
      { query: { placeholderData: keepPreviousData } },
    );
  const result = data?.status === 200 ? data.data : undefined;

  const onDecide = async () => {
    if (!decision) return;
    const { kind, proposal } = decision;
    setError(null);
    setSuccess(null);
    try {
      if (kind === 'approve') await approve.mutateAsync({ id: proposal.id });
      else await reject.mutateAsync({ id: proposal.id });
      setSuccess(
        kind === 'approve'
          ? `${proposal.targetFullName} kişisine "${proposal.roleDisplayName}" rolü verildi.`
          : `${proposal.targetFullName} için "${proposal.roleDisplayName}" önerisi reddedildi.`,
      );
    } catch (e) {
      setError(userErrorMessage(e, 'İşlem yapılamadı. Lütfen tekrar deneyin.'));
    } finally {
      setDecision(null);
      await invalidateUserData(queryClient);
    }
  };

  const columns: ColumnsType<RoleProposalItem> = [
    {
      title: 'Kime',
      key: 'target',
      render: (_: unknown, p) => (
        <>
          {p.targetFullName}
          <div style={{ fontSize: 12, color: '#888' }}>
            {p.targetNationalIdMasked}
          </div>
        </>
      ),
    },
    {
      title: 'Önerilen rol',
      dataIndex: 'roleDisplayName',
      render: (name: string) => <Tag color="gold">{name}</Tag>,
    },
    {
      title: 'Şu anki rolleri',
      dataIndex: 'targetCurrentRoleNames',
      render: (names: string[]) =>
        names.length === 0 ? (
          <span style={{ color: '#999' }}>Rol yok</span>
        ) : (
          names.join(', ')
        ),
    },
    { title: 'Öneren', dataIndex: 'proposedByName' },
    {
      title: 'Öneri zamanı',
      dataIndex: 'proposedAtUtc',
      render: formatTime,
    },
  ];

  if (tab === 'history') {
    columns.push(
      {
        title: 'Sonuç',
        dataIndex: 'status',
        render: (s: ProposalStatus) => (
          <Tag color={statusColor[s]}>{statusLabel[s]}</Tag>
        ),
      },
      {
        title: 'Karar veren',
        key: 'decided',
        render: (_: unknown, p) =>
          p.decidedAtUtc
            ? `${p.decidedByName ?? ''} (${formatTime(p.decidedAtUtc)})`
            : null,
      },
    );
  } else if (canDecide) {
    columns.push({
      title: 'İşlem',
      key: 'actions',
      render: (_: unknown, p) => (
        <Space>
          <Button
            type="primary"
            size="small"
            onClick={() => setDecision({ kind: 'approve', proposal: p })}
            aria-label={`${p.targetFullName} için ${p.roleDisplayName} önerisini onayla`}
          >
            Onayla
          </Button>
          <Button
            danger
            size="small"
            onClick={() => setDecision({ kind: 'reject', proposal: p })}
            aria-label={`${p.targetFullName} için ${p.roleDisplayName} önerisini reddet`}
          >
            Reddet
          </Button>
        </Space>
      ),
    });
  }

  const table = (
    <>
      {isError && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title="Öneriler alınamadı"
          action={<Button onClick={() => refetch()}>Tekrar dene</Button>}
        />
      )}
      {tab === 'history' && (
        <Select<ProposalStatus>
          aria-label="Sonuç"
          style={{ width: 200, marginBottom: 16 }}
          value={historyStatus}
          options={[
            { value: ProposalStatus.Approved, label: statusLabel.Approved },
            { value: ProposalStatus.Rejected, label: statusLabel.Rejected },
            { value: ProposalStatus.Withdrawn, label: statusLabel.Withdrawn },
          ]}
          onChange={(v) => {
            setHistoryStatus(v);
            setPage(1);
          }}
        />
      )}
      <Table<RoleProposalItem>
        rowKey="id"
        columns={columns}
        dataSource={result?.items}
        loading={isPending || isFetching}
        locale={{
          emptyText:
            tab === 'pending' ? 'Onay bekleyen öneri yok' : 'Kayıt bulunamadı',
        }}
        pagination={{
          current: page,
          pageSize: PAGE_SIZE,
          total: result?.totalCount ?? 0,
          onChange: setPage,
        }}
      />
    </>
  );

  return (
    <Card title="Rol önerileri">
      {!canDecide && (
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
          title="Bu sayfayı yalnızca görüntüleyebilirsiniz. Önerilere Yönetim Kurulu karar verir."
        />
      )}
      {success && (
        <Alert
          type="success"
          showIcon
          style={{ marginBottom: 16 }}
          title={success}
          closable={{ onClose: () => setSuccess(null) }}
        />
      )}
      {error && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={error}
          closable={{ onClose: () => setError(null) }}
        />
      )}
      <Tabs
        activeKey={tab}
        onChange={(k) => {
          setTab(k as 'pending' | 'history');
          setPage(1);
        }}
        items={[
          {
            key: 'pending',
            label: 'Onay bekleyenler',
            children: tab === 'pending' ? table : null,
          },
          {
            key: 'history',
            label: 'Geçmiş',
            children: tab === 'history' ? table : null,
          },
        ]}
      />
      <ConfirmDialog
        open={decision !== null}
        title={
          decision?.kind === 'approve' ? 'Öneriyi onayla' : 'Öneriyi reddet'
        }
        okText={decision?.kind === 'approve' ? 'Onayla' : 'Reddet'}
        danger={decision?.kind === 'reject'}
        loading={approve.isPending || reject.isPending}
        onOk={onDecide}
        onCancel={() => setDecision(null)}
      >
        {decision?.kind === 'approve'
          ? `${decision.proposal.targetFullName} kişisine "${decision.proposal.roleDisplayName}" rolü verilecek. Bu rol mali bilgilere erişim sağlar.`
          : decision
            ? `${decision.proposal.targetFullName} için "${decision.proposal.roleDisplayName}" önerisi reddedilecek. Rol verilmeyecek.`
            : null}
      </ConfirmDialog>
    </Card>
  );
}
