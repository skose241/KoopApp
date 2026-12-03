import { Alert, Descriptions, Drawer, Skeleton, Tag } from 'antd';
import { useGetMember } from '../../api/generated/koopapp';
import { accountStatusColor, accountStatusLabel } from './accountStatus';

export default function MemberDrawer({
  memberId,
  onClose,
}: {
  memberId: string | null;
  onClose: () => void;
}) {
  // memberId yokken (Drawer kapalı) istek atılmaz
  const { data, isPending, isError } = useGetMember(memberId ?? '', {
    query: { enabled: memberId !== null },
  });
  const member = data?.status === 200 ? data.data : undefined;

  return (
    <Drawer
      title="Üye detayı"
      open={memberId !== null}
      onClose={onClose}
      size={420}
    >
      {isError && <Alert type="error" showIcon title="Üye bilgisi alınamadı" />}
      {memberId !== null && isPending && <Skeleton active />}
      {member && (
        <Descriptions column={1} bordered size="small">
          <Descriptions.Item label="Üye kodu">
            {member.memberCode}
          </Descriptions.Item>
          <Descriptions.Item label="Ad soyad">
            {member.fullName}
          </Descriptions.Item>
          {/* Aşağıdaki alanlar yalnızca View.All iznindeyse sunucudan gelir */}
          {member.nationalIdMasked != null && (
            <Descriptions.Item label="TC kimlik no">
              {member.nationalIdMasked}
            </Descriptions.Item>
          )}
          {member.phoneNumber != null && (
            <Descriptions.Item label="Telefon">
              {member.phoneNumber}
            </Descriptions.Item>
          )}
          {member.neighborhood != null && (
            <Descriptions.Item label="Mahalle / Mevki">
              {member.neighborhood}
            </Descriptions.Item>
          )}
          {member.accountStatus && (
            <Descriptions.Item label="Hesap durumu">
              <Tag color={accountStatusColor[member.accountStatus]}>
                {accountStatusLabel[member.accountStatus]}
              </Tag>
            </Descriptions.Item>
          )}
          {member.isActive != null && (
            <Descriptions.Item label="Durum">
              {member.isActive ? (
                <Tag color="green">Aktif</Tag>
              ) : (
                <Tag>Pasif</Tag>
              )}
            </Descriptions.Item>
          )}
        </Descriptions>
      )}
    </Drawer>
  );
}
