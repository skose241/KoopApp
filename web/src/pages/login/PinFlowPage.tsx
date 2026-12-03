import { Alert, Button, Form, Input, Space, Steps, Typography } from 'antd';
import type { Rule } from 'antd/es/form';
import { useCallback, useEffect, useState } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import {
  setPassword,
  startActivation,
  startPasswordReset,
  verifyActivation,
  verifyPasswordReset,
} from '../../api/generated/koopapp';
import PinInput from '../../auth/PinInput';
import {
  identitySchema,
  newPinSchema,
  otpCodeSchema,
} from '../../auth/schemas';
import { setSession } from '../../auth/session';
import { useAuth } from '../../auth/useAuth';
import { zodRule } from '../../auth/zodRule';
import { ApiError } from '../../api/http';
import { apiErrorMessage, ErrorCodes, retryAfterSeconds } from './authErrors';
import LoginLayout from './LoginLayout';
import { returnPath, type LoginLocationState } from './returnPath';

// İlk giriş (aktivasyon) ve "PIN'imi unuttum" AYNI üç adımlı akıştır; yalnızca uç noktalar ve metinler değişir.
// (Backend'de yollar bilerek ayrı: OTP amacı yola bağlı. password/set ikisi için ortaktır.)
export type PinFlowMode = 'activation' | 'reset';

const config = {
  activation: {
    title: 'İlk giriş: hesabınızı etkinleştirin',
    start: startActivation,
    verify: verifyActivation,
  },
  reset: {
    title: "PIN'imi unuttum",
    start: startPasswordReset,
    verify: verifyPasswordReset,
  },
} as const;

const RESEND_SECONDS = 60;

type Identity = { nationalId: string; phoneNumber: string };

export default function PinFlowPage({ mode }: { mode: PinFlowMode }) {
  const { status } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const state = location.state as LoginLocationState | null;

  const [step, setStep] = useState(0);
  const [identity, setIdentity] = useState<Identity>({
    nationalId: '',
    phoneNumber: '',
  });
  const [code, setCode] = useState('');
  const [codeKey, setCodeKey] = useState(0); // kutuları sıfırlamak için
  const [setupToken, setSetupToken] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [cooldown, setCooldown] = useState(0);

  const api = config[mode];

  // 60 sn "Kodu tekrar gönder" geri sayımı (backend de 60 sn bekletir)
  useEffect(() => {
    if (cooldown <= 0) return;
    const timer = setTimeout(() => setCooldown((c) => c - 1), 1000);
    return () => clearTimeout(timer);
  }, [cooldown]);

  const requestCode = useCallback(
    async (value: Identity): Promise<boolean> => {
      setError(null);
      setBusy(true);
      try {
        await api.start(value);
        setCooldown(RESEND_SECONDS);
        return true;
      } catch (e) {
        // Yalnızca 60 sn bekleme (otp_cooldown) geri sayımı başlatır; saatlik sınır/IP sınırı farklı mesajdır
        if (e instanceof ApiError && e.code === ErrorCodes.OtpCooldown) {
          setCooldown(retryAfterSeconds(e) ?? RESEND_SECONDS);
        }
        setError(
          apiErrorMessage(
            e,
            'Kod gönderilemedi. Lütfen biraz sonra tekrar deneyin.',
          ),
        );
        return false;
      } finally {
        setBusy(false);
      }
    },
    [api],
  );

  if (status === 'authenticated') {
    return <Navigate to={returnPath(state)} replace />;
  }

  const onIdentity = async (values: Identity) => {
    const value = {
      nationalId: values.nationalId.trim(),
      phoneNumber: values.phoneNumber.trim(),
    };
    setIdentity(value);
    if (await requestCode(value)) {
      setCode('');
      setStep(1);
    }
  };

  const onResend = async () => {
    if (await requestCode(identity)) {
      setCode('');
      setCodeKey((k) => k + 1);
    }
  };

  const onVerify = async () => {
    setError(null);
    setBusy(true);
    try {
      const res = await api.verify({ ...identity, code });
      if (res.status === 200) {
        setSetupToken(res.data.passwordSetupToken);
        setStep(2);
      }
    } catch (e) {
      setError(
        apiErrorMessage(e, 'Doğrulama kodu hatalı ya da süresi dolmuş.'),
      );
    } finally {
      setBusy(false);
    }
  };

  const onSetPin = async ({ pin }: { pin: string }) => {
    setError(null);
    setBusy(true);
    try {
      const res = await setPassword({
        passwordSetupToken: setupToken,
        newPassword: pin,
      });
      if (res.status === 200) {
        // Başarılı: PIN belirlendi ve oturum açıldı; panele geç
        setSession(res.data);
        navigate(returnPath(state), { replace: true });
      }
    } catch (e) {
      setError(apiErrorMessage(e, 'PIN belirlenemedi. Lütfen tekrar deneyin.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <LoginLayout title={api.title}>
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Steps
          size="small"
          current={step}
          items={[
            { title: 'Bilgiler' },
            { title: 'SMS kodu' },
            { title: 'Yeni PIN' },
          ]}
        />
        {error && <Alert type="error" showIcon title={error} />}

        {step === 0 && (
          <Form<Identity>
            layout="vertical"
            onFinish={onIdentity}
            requiredMark={false}
          >
            <Form.Item
              label="TC kimlik numarası"
              name="nationalId"
              rules={[zodRule(identitySchema.shape.nationalId)]}
            >
              <Input inputMode="numeric" maxLength={11} autoFocus />
            </Form.Item>
            <Form.Item
              label="Cep telefonu"
              name="phoneNumber"
              extra="Kooperatifte kayıtlı cep telefonu numaranız."
              rules={[zodRule(identitySchema.shape.phoneNumber)]}
            >
              <Input
                inputMode="tel"
                placeholder="05xx xxx xx xx"
                autoComplete="tel"
              />
            </Form.Item>
            <Button type="primary" htmlType="submit" block loading={busy}>
              SMS kodu gönder
            </Button>
          </Form>
        )}

        {step === 1 && (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            {/* Her zaman aynı metin: hesabın var olup olmadığını ima etmez */}
            <Typography.Paragraph>
              Bilgiler doğruysa telefonunuza SMS gönderildi. Lütfen 6 haneli
              kodu girin.
            </Typography.Paragraph>
            <PinInput
              key={codeKey}
              masked={false}
              autoComplete="one-time-code"
              autoFocus
              onChange={setCode}
            />
            <Button
              type="primary"
              block
              loading={busy}
              disabled={!otpCodeSchema.safeParse(code).success}
              onClick={onVerify}
            >
              Doğrula
            </Button>
            <Button block disabled={cooldown > 0 || busy} onClick={onResend}>
              {cooldown > 0
                ? `Kodu tekrar gönder (${cooldown} sn)`
                : 'Kodu tekrar gönder'}
            </Button>
            <Button
              type="link"
              onClick={() => {
                setError(null);
                setStep(0);
              }}
            >
              Bilgileri düzelt
            </Button>
          </Space>
        )}

        {step === 2 && (
          <NewPinForm identity={identity} busy={busy} onFinish={onSetPin} />
        )}

        <Link to="/giris">Giriş ekranına dön</Link>
      </Space>
    </LoginLayout>
  );
}

function NewPinForm({
  identity,
  busy,
  onFinish,
}: {
  identity: Identity;
  busy: boolean;
  onFinish: (values: { pin: string }) => void;
}) {
  // Kural (kolay PIN, TC/telefon parçası, eşleşme) Zod şemasında; her alan kendi hatalarını gösterir.
  const schema = newPinSchema(identity);
  const fieldRule =
    (field: 'pin' | 'pinRepeat'): Rule =>
    ({ getFieldValue }) => ({
      validator: async () => {
        const result = schema.safeParse({
          pin: getFieldValue('pin') ?? '',
          pinRepeat: getFieldValue('pinRepeat') ?? '',
        });
        if (result.success) return;
        const messages = result.error.issues
          .filter((i) => i.path[0] === field)
          .map((i) => i.message);
        if (messages.length) throw new Error(messages.join(' '));
      },
    });

  return (
    <Form<{ pin: string; pinRepeat: string }>
      layout="vertical"
      onFinish={onFinish}
      requiredMark={false}
    >
      <Typography.Paragraph type="secondary">
        6 haneli yeni PIN'inizi belirleyin. Kolay tahmin edilen PIN'ler (111111,
        123456, doğum yılı gibi) kabul edilmez.
      </Typography.Paragraph>
      <Form.Item label="Yeni PIN" name="pin" rules={[fieldRule('pin')]}>
        <PinInput autoComplete="new-password" autoFocus />
      </Form.Item>
      <Form.Item
        label="Yeni PIN (tekrar)"
        name="pinRepeat"
        dependencies={['pin']}
        rules={[fieldRule('pinRepeat')]}
      >
        <PinInput autoComplete="new-password" />
      </Form.Item>
      <Button type="primary" htmlType="submit" block loading={busy}>
        PIN'i kaydet ve giriş yap
      </Button>
    </Form>
  );
}
