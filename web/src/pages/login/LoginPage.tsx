import { Alert, Button, Form, Input, Space } from 'antd';
import { useState } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import { login } from '../../api/generated/koopapp';
import { zodRule } from '../../auth/zodRule';
import PinInput from '../../auth/PinInput';
import { loginPinSchema, nationalIdSchema } from '../../auth/schemas';
import { setSession } from '../../auth/session';
import { useAuth } from '../../auth/useAuth';
import FullPageSpin from '../../auth/FullPageSpin';
import { useSessionRestore } from '../../auth/useSessionRestore';
import {
  ACCOUNT_LOCKED_MESSAGE,
  classifyLoginError,
  type LoginFailure,
} from './authErrors';
import LoginLayout from './LoginLayout';
import { returnPath, type LoginLocationState } from './returnPath';

type FormValues = { nationalId: string; pin: string };

export default function LoginPage() {
  const { status } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const state = location.state as LoginLocationState | null;
  const [failure, setFailure] = useState<LoginFailure | null>(null);
  const [submitting, setSubmitting] = useState(false);
  // Giriş sayfası da sayfa yenilemede oturumu geri yükler (zaten girişliyse panele geçer)
  useSessionRestore();

  if (status === 'loading') return <FullPageSpin />;
  if (status === 'authenticated') {
    return <Navigate to={returnPath(state)} replace />;
  }

  const onFinish = async ({ nationalId, pin }: FormValues) => {
    setFailure(null);
    setSubmitting(true);
    try {
      const res = await login({ nationalId: nationalId.trim(), password: pin });
      if (res.status === 200) {
        setSession(res.data);
        navigate(returnPath(state), { replace: true });
      }
    } catch (error) {
      setFailure(classifyLoginError(error));
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <LoginLayout title="Giriş">
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        {state?.expired && !failure && (
          <Alert
            type="warning"
            showIcon
            title="Oturumunuz sona erdi. Lütfen tekrar giriş yapın."
          />
        )}
        {failure && <FailureAlert failure={failure} />}

        <Form<FormValues>
          layout="vertical"
          onFinish={onFinish}
          requiredMark={false}
        >
          <Form.Item
            label="TC kimlik numarası"
            name="nationalId"
            rules={[zodRule(nationalIdSchema)]}
          >
            <Input
              inputMode="numeric"
              maxLength={11}
              autoComplete="username"
              autoFocus
            />
          </Form.Item>
          <Form.Item
            label="PIN (6 haneli)"
            name="pin"
            rules={[zodRule(loginPinSchema)]}
          >
            <PinInput autoComplete="current-password" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block loading={submitting}>
            Giriş yap
          </Button>
        </Form>

        <Space size="large" wrap>
          <Link to="/giris/ilk-giris">İlk giriş (hesabımı etkinleştir)</Link>
          <Link to="/giris/pin-unuttum">PIN'imi unuttum</Link>
        </Space>
      </Space>
    </LoginLayout>
  );
}

function FailureAlert({ failure }: { failure: LoginFailure }) {
  switch (failure.kind) {
    case 'invalid':
      // PIN unutulmuş/geçersiz olabilir; sebep ayırt edilmediği için çıkış yolu hep görünür
      return (
        <Alert
          type="error"
          showIcon
          title={failure.message}
          action={
            <Link to="/giris/pin-unuttum">
              <Button size="small" type="primary">
                PIN'imi unuttum
              </Button>
            </Link>
          }
        />
      );
    case 'locked':
      return (
        <Alert
          type="error"
          showIcon
          title={ACCOUNT_LOCKED_MESSAGE}
          action={<Link to="/giris/pin-unuttum">PIN'imi unuttum</Link>}
        />
      );
    case 'other':
      return <Alert type="error" showIcon title={failure.message} />;
  }
}
