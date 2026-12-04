import { SearchOutlined } from '@ant-design/icons';
import {
  Alert,
  Button,
  Card,
  Form,
  Input,
  Result,
  Space,
  Steps,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  usePhoneChangeLookup,
  useStartPhoneChange,
  useVerifyPhoneChange,
} from '../../api/generated/koopapp';
import type {
  PhoneChangeCompleted,
  PhoneChangeLookupItem,
  PhoneChangeStarted,
} from '../../api/generated/model';
import PinInput from '../../auth/PinInput';
import { phoneSchema } from '../../auth/schemas';
import { zodRule } from '../../auth/zodRule';
import dayjs, { TURKEY_TZ } from '../../dayjs';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import { ApiError } from '../../api/http';
import {
  userErrorCode,
  userErrorMessage,
  UserErrorCodes,
} from '../users/userErrors';

const RESEND_SECONDS = 60;

export default function PhoneChangePage() {
  // Üyeler listesindeki kısayol ?ara=... ile gelir; aramayı hazır doldurur.
  const [params] = useSearchParams();
  const [searchText, setSearchText] = useState(params.get('ara') ?? '');
  const search = useDebouncedValue(searchText.trim());

  const [person, setPerson] = useState<PhoneChangeLookupItem | null>(null);
  const [step, setStep] = useState(0);
  const [newPhone, setNewPhone] = useState('');
  const [started, setStarted] = useState<PhoneChangeStarted | null>(null);
  const [completed, setCompleted] = useState<PhoneChangeCompleted | null>(null);
  const [code, setCode] = useState('');
  const [codeKey, setCodeKey] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [cooldown, setCooldown] = useState(0);

  const lookup = usePhoneChangeLookup(
    { search },
    { query: { enabled: search.length > 0 && step === 0 && person === null } },
  );
  const found = lookup.data?.status === 200 ? lookup.data.data : [];

  const start = useStartPhoneChange();
  const verify = useVerifyPhoneChange();

  useEffect(() => {
    if (cooldown <= 0) return;
    const timer = setTimeout(() => setCooldown((c) => c - 1), 1000);
    return () => clearTimeout(timer);
  }, [cooldown]);

  const reset = () => {
    setPerson(null);
    setStep(0);
    setNewPhone('');
    setStarted(null);
    setCompleted(null);
    setCode('');
    setCodeKey((k) => k + 1);
    setError(null);
    setCooldown(0);
    setSearchText('');
  };

  const sendCode = async (phone: string): Promise<boolean> => {
    if (!person) return false;
    setError(null);
    try {
      const res = await start.mutateAsync({
        id: person.userId,
        data: { newPhoneNumber: phone },
      });
      if (res.status === 200) setStarted(res.data);
      setCooldown(RESEND_SECONDS);
      return true;
    } catch (e) {
      if (e instanceof ApiError && e.status === 429) {
        setCooldown(e.retryAfterSeconds ?? RESEND_SECONDS);
      }
      setError(
        userErrorMessage(e, 'Kod gönderilemedi. Lütfen tekrar deneyin.'),
      );
      return false;
    }
  };

  const onStart = async ({ phone }: { phone: string }) => {
    const value = phone.trim();
    setNewPhone(value);
    if (await sendCode(value)) {
      setCode('');
      setCodeKey((k) => k + 1);
      setStep(1);
    }
  };

  const onResend = async () => {
    if (await sendCode(newPhone)) {
      setCode('');
      setCodeKey((k) => k + 1);
    }
  };

  const onVerify = async () => {
    if (!person) return;
    setError(null);
    try {
      const res = await verify.mutateAsync({
        id: person.userId,
        data: { newPhoneNumber: newPhone, code },
      });
      if (res.status === 200) setCompleted(res.data);
      setStep(2);
    } catch (e) {
      setError(
        userErrorMessage(e, 'Doğrulama yapılamadı. Lütfen tekrar deneyin.'),
      );
      if (userErrorCode(e) === UserErrorCodes.InvalidCode) {
        setCode('');
        setCodeKey((k) => k + 1);
      }
    }
  };

  const columns: ColumnsType<PhoneChangeLookupItem> = [
    { title: 'Ad soyad', dataIndex: 'fullName' },
    { title: 'TC kimlik no', dataIndex: 'nationalIdMasked' },
    { title: 'Üye kodu', dataIndex: 'memberCode' },
    {
      title: 'Durum',
      key: 'status',
      render: (_: unknown, p) => (
        <>
          {!p.isActive && <Tag>Pasif</Tag>}
          {!p.accountActivated && <Tag color="gold">Aktive edilmemiş</Tag>}
        </>
      ),
    },
    {
      title: '',
      key: 'select',
      render: (_: unknown, p) => (
        <Button
          type="primary"
          size="small"
          aria-label={`${p.fullName} için telefonu değiştir`}
          onClick={() => {
            setPerson(p);
            setError(null);
          }}
        >
          Seç
        </Button>
      ),
    },
  ];

  const holdHours = started?.passwordResetHoldHours;

  return (
    <Card title="Telefon numarası değiştir">
      <Steps
        current={step}
        size="small"
        style={{ marginBottom: 24 }}
        items={[
          { title: 'Kişi ve yeni numara' },
          { title: 'SMS kodu' },
          { title: 'Tamamlandı' },
        ]}
      />

      {error && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 16 }}
          title={error}
        />
      )}

      {step === 0 && person === null && (
        <>
          <Typography.Paragraph>
            Telefonu değişecek kişiyi ad, üye kodu ya da tam TC kimlik
            numarasıyla arayın.
          </Typography.Paragraph>
          <Input
            allowClear
            prefix={<SearchOutlined />}
            placeholder="Ad, üye kodu ya da tam TC ile ara"
            aria-label="Kişi ara"
            style={{ maxWidth: 360, marginBottom: 16 }}
            value={searchText}
            onChange={(e) => setSearchText(e.target.value)}
          />
          {lookup.isError && (
            <Alert
              type="error"
              showIcon
              style={{ marginBottom: 16 }}
              title="Arama yapılamadı"
              description="Sunucuya ulaşılamadı ya da bu işlem için yetkiniz yok."
            />
          )}
          {search.length > 0 && (
            <Table<PhoneChangeLookupItem>
              rowKey="userId"
              columns={columns}
              dataSource={found}
              loading={lookup.isFetching}
              pagination={false}
              locale={{ emptyText: 'Kişi bulunamadı' }}
              onRow={(p) => ({
                // Pasif kişiler soluk gösterilir
                style: p.isActive ? undefined : { opacity: 0.55 },
              })}
            />
          )}
        </>
      )}

      {step === 0 && person !== null && (
        <Form
          layout="vertical"
          requiredMark={false}
          onFinish={onStart}
          style={{ maxWidth: 420 }}
        >
          <Typography.Paragraph>
            Kişi: <strong>{person.fullName}</strong>
            {person.nationalIdMasked && ` (${person.nationalIdMasked})`}
            {!person.isActive && <Tag style={{ marginLeft: 8 }}>Pasif</Tag>}
          </Typography.Paragraph>
          {person.accountActivated && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              title="Bu kişinin hesabı kullanımda"
              description="Numara değişince eski telefona bilgilendirme SMS'i gider. Değişiklikten sonra belirli bir süre yeni telefonla 'PIN'imi unuttum' kullanılamaz; mevcut PIN çalışmaya devam eder."
            />
          )}
          <Form.Item
            label="Yeni cep telefonu"
            name="phone"
            extra="Doğrulama kodu bu yeni numaraya gönderilir. Kodu kişiden isteyin."
            rules={[zodRule(phoneSchema)]}
          >
            <Input inputMode="tel" autoComplete="off" />
          </Form.Item>
          <Space>
            <Button onClick={reset}>Başka kişi seç</Button>
            <Button type="primary" htmlType="submit" loading={start.isPending}>
              Kod gönder
            </Button>
          </Space>
        </Form>
      )}

      {step === 1 && person && (
        <div style={{ maxWidth: 420 }}>
          <Typography.Paragraph>
            <strong>{newPhone}</strong> numarasına SMS ile 6 haneli kod
            gönderildi. Kodu kişiden alıp aşağıya girin.
          </Typography.Paragraph>
          {started?.accountActivated && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              title="Dikkat: hesap kullanımda"
              description={
                holdHours && holdHours > 0
                  ? `Kod doğrulanınca eski telefona "numaranız değiştirildi" SMS'i gider. Ayrıca ${holdHours} saat boyunca bu kişi "PIN'imi unuttum"u kullanamaz. Mevcut PIN çalışmaya devam eder.`
                  : `Kod doğrulanınca eski telefona "numaranız değiştirildi" SMS'i gider. Mevcut PIN çalışmaya devam eder.`
              }
            />
          )}
          <PinInput
            key={codeKey}
            masked={false}
            autoComplete="one-time-code"
            autoFocus
            onChange={setCode}
          />
          <Space style={{ marginTop: 16 }} wrap>
            <Button
              type="primary"
              disabled={code.length !== 6}
              loading={verify.isPending}
              onClick={onVerify}
            >
              Doğrula ve değiştir
            </Button>
            <Button
              disabled={cooldown > 0}
              loading={start.isPending}
              onClick={onResend}
            >
              {cooldown > 0
                ? `Kodu tekrar gönder (${cooldown})`
                : 'Kodu tekrar gönder'}
            </Button>
            <Button
              onClick={() => {
                setStep(0);
                setError(null);
              }}
            >
              Numarayı değiştir
            </Button>
          </Space>
        </div>
      )}

      {step === 2 && person && (
        <Result
          status="success"
          title="Telefon numarası değiştirildi"
          subTitle={
            <>
              <div>{person.fullName} için yeni numara kaydedildi.</div>
              {completed?.oldPhoneNotified && (
                <div>Eski telefona bilgilendirme SMS'i gönderildi.</div>
              )}
              {completed?.passwordResetHoldUntilUtc && (
                <div>
                  {`${dayjs(completed.passwordResetHoldUntilUtc).tz(TURKEY_TZ).format('DD.MM.YYYY HH:mm')} tarihine kadar "PIN'imi unuttum" kullanılamaz.`}
                </div>
              )}
            </>
          }
          extra={
            <Button type="primary" onClick={reset}>
              Başka bir kişi için değiştir
            </Button>
          }
        />
      )}
    </Card>
  );
}
