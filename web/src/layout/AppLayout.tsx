import {
  CloudServerOutlined,
  LogoutOutlined,
  SafetyCertificateOutlined,
  TeamOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { Button, Layout, Menu, Space, Typography } from 'antd';
import type { ReactNode } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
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
    key: '/uyeler/ice-aktar',
    icon: <UploadOutlined />,
    label: 'Üye İçe Aktarma',
    anyOf: [Permissions.MembersRecordsImport],
  },
  {
    key: '/roller',
    icon: <SafetyCertificateOutlined />,
    label: 'Roller ve İzinler',
    anyOf: [Permissions.UsersRolesManage],
  },
];

export default function AppLayout() {
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const { user } = useAuth();
  const { hasAny } = usePermissions();
  const signOut = useSignOut();

  // İzinler yüklenene kadar yalnızca izin gerektirmeyen öğeler görünür (yanlışlıkla gösterip sonra gizlemeyiz)
  const menuItems = navItems
    .filter((item) => item.anyOf.length === 0 || hasAny(...item.anyOf))
    .map(({ key, icon, label }) => ({
      key,
      icon,
      label: <Link to={key}>{label}</Link>,
    }));

  // Ana sayfa ("/") Sistem Durumu'nu gösterir. "/uyeler" ile "/uyeler/ice-aktar" iç içe olduğundan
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
