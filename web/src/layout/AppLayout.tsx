import { CloudServerOutlined } from '@ant-design/icons';
import { Layout, Menu, Typography } from 'antd';
import { Link, Outlet, useLocation } from 'react-router-dom';

const { Header, Sider, Content } = Layout;

// Menü öğeleri tek listede; yeni sayfa eklerken buraya satır eklenir.
const menuItems = [
  {
    key: '/sistem-durumu',
    icon: <CloudServerOutlined />,
    label: <Link to="/sistem-durumu">Sistem Durumu</Link>,
  },
];

export default function AppLayout() {
  const { pathname } = useLocation();
  // Ana sayfa ("/") da Sistem Durumu'nu gösterdiği için menüde onu seçili say
  const selectedKey = pathname === '/' ? '/sistem-durumu' : pathname;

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
        <Header style={{ background: '#fff', padding: '0 24px' }}>
          <Typography.Title level={4} style={{ margin: 0, lineHeight: '64px' }}>
            KoopApp — Kooperatif Paneli
          </Typography.Title>
        </Header>
        <Content style={{ margin: 24 }}>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  );
}
