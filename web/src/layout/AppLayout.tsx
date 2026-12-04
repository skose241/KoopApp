import {
  AuditOutlined,
  BankOutlined,
  CloudServerOutlined,
  EditOutlined,
  LineChartOutlined,
  TableOutlined,
  LogoutOutlined,
  PhoneOutlined,
  SafetyCertificateOutlined,
  UserOutlined,
  TeamOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { Badge, Button, Layout, Menu, Space, Typography } from 'antd';
import type { ReactNode } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useListRoleProposals } from '../api/generated/koopapp';
import { Permissions } from '../auth/permissions';
import { useAuth } from '../auth/useAuth';
import { usePermissions } from '../auth/usePermissions';
import { useSignOut } from '../auth/useSignOut';

const { Header, Sider, Content } = Layout;

type NavItem = {
  key: string;
  icon: ReactNode;
  label: string;
  // Menü öğesini göstermek için bu izinlerden en az biri gerekir; boşsa (yalnızca giriş) herkese görünür.
  // Rol adına ASLA bakılmaz (docs/roller-ve-izinler.md ilke 1).
  anyOf: string[];
};

// Menü öğeleri tek listede; yeni sayfa eklerken buraya satır eklenir.
// Not: menüden gizlemek güvenlik değildir; sayfalar ayrıca <RequirePermission> ile korunur.
const navItems: NavItem[] = [
  {
    key: '/sistem-durumu',
    icon: <CloudServerOutlined />,
    label: 'Sistem Durumu',
    anyOf: [],
  },
  {
    key: '/uyeler',
    icon: <TeamOutlined />,
    label: 'Üyeler',
    anyOf: [
      Permissions.MembersRecordsViewAll,
      Permissions.MembersRecordsViewBasic,
    ],
  },
  {
    key: '/ice-aktar',
    icon: <UploadOutlined />,
    label: 'İçe Aktarma',
    anyOf: [Permissions.MembersRecordsImport],
  },
  {
    key: '/fiyatlar',
    icon: <LineChartOutlined />,
    label: 'Fiyatlar',
    anyOf: [Permissions.PricesCurrentView],
  },
  {
    key: '/firmalar',
    icon: <BankOutlined />,
    label: 'Firmalar',
    anyOf: [Permissions.ContractsPricesManage],
  },
  {
    key: '/sut-girisi',
    icon: <EditOutlined />,
    label: 'Süt Girişi',
    anyOf: [Permissions.MilkRecordsCreate, Permissions.MilkRecordsEditAny],
  },
  {
    key: '/sut-kayitlari',
    icon: <TableOutlined />,
    label: 'Süt Kayıtları',
    anyOf: [Permissions.MilkRecordsViewAll],
  },
  {
    key: '/roller',
    icon: <SafetyCertificateOutlined />,
    label: 'Roller ve İzinler',
    anyOf: [Permissions.UsersRolesManage],
  },
  {
    key: '/kullanicilar',
    icon: <UserOutlined />,
    label: 'Kullanıcılar',
    anyOf: [Permissions.UsersRolesManage],
  },
  {
    key: '/rol-onerileri',
    icon: <AuditOutlined />,
    label: 'Rol Önerileri',
    anyOf: [
      Permissions.UsersRolesApproveFinancial,
      Permissions.UsersRolesManage,
    ],
  },
  {
    key: '/telefon-degistir',
    icon: <PhoneOutlined />,
    label: 'Telefon Değiştir',
    anyOf: [Permissions.MembersPhoneChange],
  },
];

export default function AppLayout() {
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const { user } = useAuth();
  const { has, hasAny } = usePermissions();
  const signOut = useSignOut();

  // Yönetim Kurulu bekleyen öneriyi menüden fark etsin diye sayı rozeti (yalnızca onay yetkisi olana sorulur)
  const canApprove = has(Permissions.UsersRolesApproveFinancial);
  const pendingProposals = useListRoleProposals(
    { status: 'Pending', page: 1, pageSize: 1 },
    { query: { enabled: canApprove, staleTime: 60_000 } },
  );
  const pendingCount =
    canApprove && pendingProposals.data?.status === 200
      ? pendingProposals.data.data.totalCount
      : 0;

  // İzinler yüklenene kadar yalnızca izin gerektirmeyen öğeler görünür (yanlışlıkla gösterip sonra gizlemeyiz)
  const menuItems = navItems
    .filter((item) => item.anyOf.length === 0 || hasAny(...item.anyOf))
    .map(({ key, icon, label }) => ({
      key,
      icon,
      label: (
        <Link to={key}>
          {label}
          {key === '/rol-onerileri' && pendingCount > 0 && (
            <Badge
              count={pendingCount}
              size="small"
              style={{ marginLeft: 8 }}
              title={`${pendingCount} öneri onay bekliyor`}
            />
          )}
        </Link>
      ),
    }));

  // Ana sayfa ("/") Sistem Durumu'nu gösterir. İç içe adresler olabileceğinden
  // en uzun eşleşen menü anahtarı seçilir.
  const selectedKey =
    pathname === '/'
      ? '/sistem-durumu'
      : (navItems
          .map((i) => i.key)
          .filter((k) => pathname === k || pathname.startsWith(`${k}/`))
          .sort((a, b) => b.length - a.length)[0] ?? pathname);

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <Sider breakpoint="lg" collapsedWidth={0}>
        <div style={{ color: '#fff', padding: 16, fontWeight: 600 }}>
          KoopApp
        </div>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={[selectedKey]}
          items={menuItems}
        />
      </Sider>
      <Layout>
        <Header
          style={{
            background: '#fff',
            padding: '0 24px',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
          }}
        >
          <Typography.Title level={4} style={{ margin: 0 }}>
            KoopApp — Kooperatif Paneli
          </Typography.Title>
          <Space>
            <Typography.Text>{user?.fullName}</Typography.Text>
            <Button
              icon={<LogoutOutlined />}
              onClick={async () => {
                await signOut();
                navigate('/giris', { replace: true });
              }}
            >
              Çıkış
            </Button>
          </Space>
        </Header>
        <Content style={{ margin: 24 }}>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  );
}
